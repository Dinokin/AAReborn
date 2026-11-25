using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using AAReborn.Characters;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Storage.Saves;

namespace AAReborn.Formats.Original.ClassSaves;

internal enum ClassHeaderNameField
{
    University,
    Club
}

internal sealed record InvalidClassHeaderName(ClassHeaderNameField Field, string Name);

internal sealed record NativeClassState(byte[] Header, Dictionary<int, NativeMemberState> Members, byte[] Removed, int[] FreeSeats, int PlayerSeat);
internal sealed record EncodedClassSave(byte[] Bytes, NativeClassState NativeState);

internal readonly record struct NativeStatusLayout(int ActionsStart, int ActionsEnd, int FixedStart, int HistoryStart, int HistoryTypeCount)
{
    private static readonly NativeStatusLayout LegacyInitial = new(8, 16, 40, 1884, 75);
    private static readonly NativeStatusLayout CurrentInitial = new(8, 16, 40, 1888, 81);

    internal static NativeStatusLayout Initial(int version)
    {
        return version == ClassSaveFile.LegacyVersion ? LegacyInitial : CurrentInitial;
    }
}

internal sealed record NativeMemberState(RosterMember Member, byte[] Mood, Dictionary<int, byte[]> Relationships, byte[] Status, NativeStatusLayout StatusLayout, Dictionary<int, byte[]> Opinions, byte[] Lovers);

internal static partial class ClassSaveFile
{
    internal const int LegacyVersion = 100;
    internal const int CurrentVersion = 101;
    internal const int Seats = 25;
    private const int UniversityNameBytes = 64;
    private const int ClassNumberBytes = 16;
    private const int ClubNameBytes = 24;
    private const int ClubCount = 8;
    private const int ClassHeaderBytes = 317;
    private const int BoyCountOffset = 100;
    private const int GirlCountOffset = 104;
    private const int PlaytimeHoursOffset = 108;
    private const int PlaytimeMinutesOffset = 110;
    private const int PlaytimeSecondsOffset = 112;
    private const int MinutesPerHour = 60;
    private const int SecondsPerMinute = 60;
    private const int SecondsPerHour = MinutesPerHour * SecondsPerMinute;
    private const int MillisecondsPerSecond = 1000;
    private const long MaximumPlaytimeMs = 0xd65cb580L;
    private const int ClubsOffset = 114;
    private const int ClubRecordBytes = 25;
    private const int HeaderInitialFlagOffset = 314;
    private const int LegacyFooterBytes = 2;
    private const int CurrentFooterBytes = 3;
    private const int MaximumCycleDay = 42;
    private const int MaximumClassNumber = 9;
    private const int ShiftJisCodePage = 932;
    private enum ResumeVersion : byte
    {
        ResumeOnly = 1,
        CardStyles = 2
    }

    private sealed record SaveTrailer(ClassSaveResume Resume, Dictionary<int, RosterMember> Roster);
    private const byte MorningBedroom = 0;
    private static ReadOnlySpan<byte> ResumeTag => "arSv"u8;

    private const int RelationshipPrefixBytes = 16;
    private const int RelationshipFixedBytes = 32;
    private const int RelationshipAxisCount = 4;
    private const int RelationshipLevelsOffset = sizeof(int) + RelationshipPrefixBytes + sizeof(int) + RelationshipFixedBytes / 2;
    private const int InitialRelationshipLevel = 2;
    internal const int OpinionBytes = 89;
    private const int FirstInitialOpinionFlagOffset = 12;
    private const int SecondInitialOpinionFlagOffset = 13;
    private const int InitialOpinionLevel = 2;
    private const int LoverRecordBytes = 5;
    private const int InitialMoodCount = 9;
    private const int InitialMoodAxes = 3;
    private const int InitialMoodValue = 8;

    private const int ActionVectorCount = 2;
    private const int ActionRecordBytes = 20;
    private const int AgreementRecordBytes = 12;
    private const int RoomRequestVectorCount = 4;
    private const int RoomRequestRecordBytes = 21;
    private const int StatusFixedBytes = 12 * sizeof(int) + 3 * 32 + 0x6a4;
    private const int LegacyHistoryTypeCount = 75;
    private const int MaximumHistoryTypeCount = 256;
    private const int HistoryRecordPrefixBytes = 6;
    private const int MissingStatusCount = 5;

    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback)!;

    internal static ClassSave Read(ReadOnlySpan<byte> bytes, string id, long savedAt)
    {
        var reader = new SaveReader(bytes);
        int version = reader.Int32();
        if (version is not (LegacyVersion or CurrentVersion))
            throw new InvalidDataException($"Unsupported class save version {version}.");

        string university = ReadText(reader.Take(UniversityNameBytes));
        int year = ReadNumber(reader.Take(ClassNumberBytes));
        int classNumber = ReadNumber(reader.Take(ClassNumberBytes));
        int boys = reader.Count(Seats);
        int girls = reader.Count(Seats);
        if (boys + girls > Seats || university.Length == 0)
            throw new InvalidDataException("Invalid class header.");

        long hours = reader.UInt16();
        int minutes = reader.UInt16();
        int seconds = reader.UInt16();
        if (minutes >= MinutesPerHour || seconds >= SecondsPerMinute)
            throw new InvalidDataException("Invalid class playtime.");

        var clubs = new Club[ClubCount];
        for (int index = 0; index < clubs.Length; index++)
        {
            string name = ReadText(reader.Take(ClubNameBytes));
            int category = reader.Byte();
            if (category >= clubs.Length)
                throw new InvalidDataException("Invalid club category.");

            clubs[index] = new(name, category);
        }

        reader.Take(version == LegacyVersion ? LegacyFooterBytes : CurrentFooterBytes);
        byte[] header = reader.Slice(0);
        var roster = new Dictionary<int, RosterMember>();
        var members = new Dictionary<int, NativeMemberState>();
        for (int index = 0; index < boys + girls; index++)
        {
            int gender = reader.Byte();
            int seat = reader.Seat();
            var card = RosterCard.ReadNative(bytes[reader.Position..], "");
            reader.Take(card.ConsumedBytes);
            if (card.Member.Gender != gender || !roster.TryAdd(seat, card.Member))
                throw new InvalidDataException("Invalid or duplicate roster entry.");

            members.Add(seat, ReadMemberState(ref reader, version, card.Member));
        }

        if (roster.Values.Count(member => member.Gender == 0) != boys)
            throw new InvalidDataException("Invalid class gender counts.");

        int removedStart = reader.Position;
        var removed = ReadRemovedRecords(ref reader);
        byte[] removedBytes = reader.Slice(removedStart);
        var freeSeats = new int[reader.Count(Seats)];
        for (int index = 0; index < freeSeats.Length; index++)
            freeSeats[index] = reader.Seat();

        int player = reader.Seat();
        var trailer = ReadTrailer(ref reader, roster);

        var native = new NativeClassState(header, members, removedBytes, freeSeats, player);
        var classDetails = new ClassData(university, year, classNumber, clubs)
        {
            Roster = trailer?.Roster ?? roster,
            NativeState = native,
            RemovedMembers = DecodeRemovedMembers(removed),
            CycleDay = header[^2] is >= 1 and <= MaximumCycleDay ? header[^2] : 1,
            Weekday = header[^1] <= (byte)DayOfWeek.Saturday ? (DayOfWeek)header[^1] : DayOfWeek.Sunday,
            SelectedPlayer = roster.TryGetValue(player, out var selectedMember) ? new(player, selectedMember.CharacterId) : null
        };
        long playtime = (hours * SecondsPerHour + minutes * SecondsPerMinute + seconds) * MillisecondsPerSecond;

        return new(id, savedAt, playtime, classDetails with
        {
            Progress = NativeClassProgress.Read(classDetails, native)
        })
        {
            Resume = trailer?.Resume,
            Owner = trailer is null ? ClassSaveOwner.Original : ClassSaveOwner.AAReborn
        };
    }

    private static SaveTrailer? ReadTrailer(ref SaveReader reader, Dictionary<int, RosterMember> roster)
    {
        if (reader.Remaining == 0)
            return null;

        if (!reader.Take(ResumeTag.Length).SequenceEqual(ResumeTag))
            throw new InvalidDataException("Unsupported class save extension.");

        var version = (ResumeVersion)reader.Byte();
        byte periodId = reader.Byte();
        var period = (CampusPeriod)periodId;
        byte resultShown = reader.Byte();
        if (resultShown > 1 ||
            (periodId != MorningBedroom && !Enum.IsDefined(period)) ||
            (resultShown != 0 && (periodId == MorningBedroom || period == CampusPeriod.Home || CampusSchedule.IsFreeTime(period))))
        {
            throw new InvalidDataException("Invalid class save resume point.");
        }

        var styledRoster = version switch
        {
            ResumeVersion.ResumeOnly => roster,
            ResumeVersion.CardStyles => ReadCardStyles(ref reader, roster),
            _ => throw new InvalidDataException("Unsupported class save extension.")
        };
        if (reader.Remaining != 0)
            throw new InvalidDataException("Trailing data in class save extension.");

        return new(new(periodId == MorningBedroom ? null : period, resultShown != 0), styledRoster);
    }

    private static Dictionary<int, RosterMember> ReadCardStyles(ref SaveReader reader, Dictionary<int, RosterMember> roster)
    {
        int length = reader.Int32();
        if (length <= 0 || length != reader.Remaining)
            throw new InvalidDataException("Invalid embedded card style storage length.");

        try
        {
            using var json = JsonDocument.Parse(reader.Take(length).ToArray());

            if (json.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Expected a card style storage object.");

            return AauStorageFormat.ApplyStyles(json.RootElement, roster);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            throw new InvalidDataException("Invalid embedded card style storage.", error);
        }
    }

    private static NativeMemberState ReadMemberState(ref SaveReader reader, int version, RosterMember member)
    {
        int start = reader.Position;
        reader.SkipVector(sizeof(int));
        reader.SkipVector(sizeof(int));
        byte[] mood = reader.Slice(start);

        var relationships = new Dictionary<int, byte[]>();
        int relationshipCount = reader.Count(Seats);
        for (int index = 0; index < relationshipCount; index++)
        {
            start = reader.Position;
            int target = reader.Seat();
            reader.Take(RelationshipPrefixBytes);
            reader.SkipVector(sizeof(int));
            reader.Take(RelationshipFixedBytes);
            reader.SkipVector(sizeof(int));
            reader.Take(sizeof(int));
            if (!relationships.TryAdd(target, reader.Slice(start)))
                throw new InvalidDataException("Duplicate class relationship.");
        }

        start = reader.Position;
        var layout = ReadStatusLayout(ref reader, version);
        byte[] status = reader.Slice(start);

        var opinions = new Dictionary<int, byte[]>();
        int opinionCount = reader.Count(Seats);
        for (int index = 0; index < opinionCount; index++)
        {
            start = reader.Position;
            int target = reader.Seat();
            reader.Take(OpinionBytes - sizeof(int));
            if (!opinions.TryAdd(target, reader.Slice(start)))
                throw new InvalidDataException("Duplicate class opinion.");
        }

        if (reader.Count(Seats) != Seats)
            throw new InvalidDataException("Invalid class lover table.");

        return new(member, mood, relationships, status, layout, opinions, reader.Take(Seats * LoverRecordBytes).ToArray());
    }

    private static NativeStatusLayout ReadStatusLayout(ref SaveReader reader, int version)
    {
        int start = reader.Position;
        reader.SkipVector(sizeof(int));
        reader.SkipVector(sizeof(int));
        int actionsStart = reader.Position - start;
        for (int direction = 0; direction < ActionVectorCount; direction++)
        {
            int targetCount = reader.Count();
            for (int index = 0; index < targetCount; index++)
            {
                reader.Take(sizeof(int));
                reader.SkipVector(ActionRecordBytes);
            }
        }

        int actionsEnd = reader.Position - start;
        for (int direction = 0; direction < ActionVectorCount; direction++)
            reader.SkipVector(AgreementRecordBytes);

        for (int vector = 0; vector < RoomRequestVectorCount; vector++)
            reader.SkipVector(RoomRequestRecordBytes);

        int fixedStart = reader.Position - start;
        reader.Take(StatusFixedBytes);
        // Version 100 stores the 75 history lists directly. Version 101 prefixes the list count.
        int historyCount = version == LegacyVersion ? LegacyHistoryTypeCount : reader.Count(MaximumHistoryTypeCount);
        int historyStart = reader.Position - start;
        for (int historyType = 0; historyType < historyCount; historyType++)
        {
            int entryCount = reader.Count();
            for (int index = 0; index < entryCount; index++)
            {
                reader.Take(HistoryRecordPrefixBytes);
                reader.Take(reader.UInt16());
            }
        }

        return new(actionsStart, actionsEnd, fixedStart, historyStart, historyCount);
    }

    internal static EncodedClassSave Encode(ClassData classDetails, long playtimeMs, ClassSaveResume? resume)
    {
        byte[] bytes = Write(classDetails, playtimeMs, resume);
        var native = Read(bytes, "", 0).SavedClass.NativeState!;

        return new(bytes, native);
    }

    internal static byte[] Write(ClassData classDetails, long playtimeMs, ClassSaveResume? resume = null)
    {
        var native = classDetails.NativeState;
        byte[] header = HeaderForWrite(classDetails);
        int version = BinaryPrimitives.ReadInt32LittleEndian(header);
        UpdateHeader(header, classDetails, playtimeMs, version);

        var retained = new Dictionary<int, NativeMemberState>();
        if (native is not null)
        {
            foreach (var (seat, original) in native.Members)
            {
                if (classDetails.Roster.TryGetValue(seat, out var current) && current.CharacterId == original.Member.CharacterId)
                    retained.Add(seat, original);
            }
        }

        bool rosterChanged = native is null || retained.Count != classDetails.Roster.Count || retained.Count != native.Members.Count;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(header);
        foreach (var (seat, member) in classDetails.Roster)
        {
            writer.Write((byte)member.Gender);
            writer.Write(seat);
            RosterCard.WriteNative(writer, member);

            var basis = rosterChanged ? CreateMemberBasis(seat, classDetails, retained, version) : retained[seat];
            var state = classDetails.Progress is null ? basis : NativeClassProgress.Capture(seat, classDetails, basis, version);
            writer.Write(state.Mood);
            WriteRecords(writer, state.Relationships);
            writer.Write(state.Status);
            WriteRecords(writer, state.Opinions);
            writer.Write(Seats);
            writer.Write(state.Lovers);
        }

        WriteRemovedMembers(writer, classDetails);
        var freeSeats = classDetails.Progress?.NewcomerSeats ?? native?.FreeSeats ?? [];
        if (native is not null && rosterChanged && classDetails.Progress is null)
            freeSeats = freeSeats.Where(classDetails.Roster.ContainsKey).ToArray();

        writer.Write(freeSeats.Length);
        foreach (int seat in freeSeats)
            writer.Write(seat);

        writer.Write(!rosterChanged && classDetails.SelectedPlayer is null ? native!.PlayerSeat : classDetails.PlayerSeat);
        // DEVIATION: AAU remembers the period in its external settings; AAReborn stores it in a versioned trailer. Reason: the class file owns its resume point even when saved at night.
        resume ??= new(CampusPeriod.Home);
        byte[] cardStyles = AauStorageFormat.WriteStyles(classDetails.Roster);
        writer.Write(ResumeTag);
        writer.Write((byte)(cardStyles.Length == 0 ? ResumeVersion.ResumeOnly : ResumeVersion.CardStyles));
        writer.Write(resume.Period is { } period ? (byte)period : MorningBedroom);
        writer.Write(resume.ScheduledResultShown);
        if (cardStyles.Length != 0)
        {
            // DEVIATION: original saves AA2U card styles to a sidecar; AAReborn bundles them here. Reason: the class save is portable and replaces the slot as a single file.
            writer.Write(cardStyles.Length);
            writer.Write(cardStyles);
        }

        return stream.ToArray();
    }

    internal static bool HasInitialDay(NativeClassState native)
    {
        return BinaryPrimitives.ReadInt32LittleEndian(native.Header) == CurrentVersion && native.Header[HeaderInitialFlagOffset] != 0;
    }

    private static byte[] HeaderForWrite(ClassData classDetails)
    {
        if (classDetails.NativeState is not { } native)
            return CreateHeader(classDetails);

        // DEVIATION: original upgrades version 100 on save; now version 100 is retained while all history fits. Reason: preserve existing saves byte-for-byte when possible.
        if (BinaryPrimitives.ReadInt32LittleEndian(native.Header) != LegacyVersion || !RequiresCurrentHistory(classDetails.Progress))
            return (byte[])native.Header.Clone();

        var header = new byte[ClassHeaderBytes];
        native.Header.AsSpan(0, HeaderInitialFlagOffset).CopyTo(header);
        native.Header.AsSpan(HeaderInitialFlagOffset).CopyTo(header.AsSpan(HeaderInitialFlagOffset + sizeof(byte)));
        BinaryPrimitives.WriteInt32LittleEndian(header, CurrentVersion);

        return header;
    }

    private static bool RequiresCurrentHistory(ClassProgress? progress)
    {
        if (progress is null)
            return false;

        foreach (var member in progress.Members.Values)
        {
            foreach (var (historyType, entries) in member.Memory.History)
            {
                if (historyType >= LegacyHistoryTypeCount && entries.Length > 0)
                    return true;
            }
        }

        return false;
    }

    private static byte[] CreateHeader(ClassData classDetails)
    {
        var header = new byte[ClassHeaderBytes];
        BinaryPrimitives.WriteInt32LittleEndian(header, CurrentVersion);
        WriteText(header.AsSpan(sizeof(int), UniversityNameBytes), classDetails.University);
        WriteText(header.AsSpan(sizeof(int) + UniversityNameBytes, ClassNumberBytes), classDetails.Year.ToString(CultureInfo.InvariantCulture));
        WriteText(header.AsSpan(sizeof(int) + UniversityNameBytes + ClassNumberBytes, ClassNumberBytes), classDetails.ClassNumber.ToString(CultureInfo.InvariantCulture));
        for (int index = 0; index < classDetails.Clubs.Count; index++)
        {
            int offset = ClubsOffset + index * ClubRecordBytes;
            var club = classDetails.Clubs[index];
            WriteText(header.AsSpan(offset, ClubNameBytes), club.Name);
            header[offset + ClubNameBytes] = (byte)club.Category;
        }

        header[HeaderInitialFlagOffset] = 1;

        return header;
    }

    private static void UpdateHeader(Span<byte> header, ClassData classDetails, long playtimeMs, int version)
    {
        if (version == CurrentVersion && classDetails.Progress is { } progress && (header[HeaderInitialFlagOffset] != 0) != progress.InitialDay)
            header[HeaderInitialFlagOffset] = progress.InitialDay ? (byte)1 : (byte)0;

        int boys = classDetails.Roster.Values.Count(member => member.Gender == 0);
        BinaryPrimitives.WriteInt32LittleEndian(header[BoyCountOffset..], boys);
        BinaryPrimitives.WriteInt32LittleEndian(header[GirlCountOffset..], classDetails.Roster.Count - boys);
        long seconds = Math.Clamp(playtimeMs, 0, MaximumPlaytimeMs) / MillisecondsPerSecond;
        BinaryPrimitives.WriteUInt16LittleEndian(header[PlaytimeHoursOffset..], (ushort)(seconds / SecondsPerHour));
        BinaryPrimitives.WriteUInt16LittleEndian(header[PlaytimeMinutesOffset..], (ushort)(seconds / SecondsPerMinute % MinutesPerHour));
        BinaryPrimitives.WriteUInt16LittleEndian(header[PlaytimeSecondsOffset..], (ushort)(seconds % SecondsPerMinute));
        header[^2] = (byte)classDetails.CycleDay;
        header[^1] = (byte)classDetails.Weekday;
    }

    private static NativeMemberState CreateMemberBasis(int seat, ClassData classDetails, Dictionary<int, NativeMemberState> retained, int version)
    {
        var original = retained.GetValueOrDefault(seat);
        var relationships = new Dictionary<int, byte[]>();
        var opinions = new Dictionary<int, byte[]>();
        var lovers = new byte[Seats * LoverRecordBytes];
        foreach (int target in classDetails.Roster.Keys)
        {
            bool retainPair = original is not null && retained.ContainsKey(target);
            if (retainPair)
            {
                int loverOffset = target * LoverRecordBytes;
                original!.Lovers.AsSpan(loverOffset, LoverRecordBytes).CopyTo(lovers.AsSpan(loverOffset));
            }

            if (target == seat)
                continue;

            relationships.Add(target, (retainPair ? original!.Relationships.GetValueOrDefault(target) : null) ?? InitialRelationship(target));
            opinions.Add(target, (retainPair ? original!.Opinions.GetValueOrDefault(target) : null) ?? InitialOpinion(target));
        }

        if (original is not null)
            return original with
            {
                Relationships = relationships,
                Opinions = opinions,
                Lovers = lovers
            };

        var layout = NativeStatusLayout.Initial(version);

        return new(classDetails.Roster[seat], InitialMood(), relationships, InitialStatus(version), layout, opinions, lovers);
    }

    private static byte[] InitialMood()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(InitialMoodCount);
        for (int index = 0; index < InitialMoodCount; index++)
            writer.Write(index);

        writer.Write(InitialMoodAxes);
        for (int index = 0; index < InitialMoodAxes; index++)
            writer.Write(InitialMoodValue);

        return stream.ToArray();
    }

    internal static byte[] InitialStatus(int version)
    {
        var layout = NativeStatusLayout.Initial(version);
        var status = new byte[layout.HistoryStart + layout.HistoryTypeCount * sizeof(int)];
        const int missingStatusBytes = MissingStatusCount * sizeof(int);
        status.AsSpan(layout.FixedStart + missingStatusBytes, missingStatusBytes).Fill(byte.MaxValue);
        if (version == CurrentVersion)
            BinaryPrimitives.WriteInt32LittleEndian(status.AsSpan(layout.HistoryStart - sizeof(int)), layout.HistoryTypeCount);

        return status;
    }

    internal static byte[] InitialRelationship(int target)
    {
        var relationship = new byte[sizeof(int) + RelationshipPrefixBytes + sizeof(int) + RelationshipFixedBytes + 2 * sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(relationship, target);
        for (int axis = 0; axis < RelationshipAxisCount; axis++)
            BinaryPrimitives.WriteInt32LittleEndian(relationship.AsSpan(RelationshipLevelsOffset + axis * sizeof(int)), InitialRelationshipLevel);

        return relationship;
    }

    internal static byte[] InitialOpinion(int target)
    {
        var opinion = new byte[OpinionBytes];
        BinaryPrimitives.WriteInt32LittleEndian(opinion, target);
        opinion[FirstInitialOpinionFlagOffset] = 1;
        opinion[SecondInitialOpinionFlagOffset] = 1;
        opinion[OpinionBytes - sizeof(int)] = InitialOpinionLevel;

        return opinion;
    }

    private static void WriteRecords(BinaryWriter writer, Dictionary<int, byte[]> records)
    {
        writer.Write(records.Count);
        foreach (byte[] record in records.Values)
            writer.Write(record);
    }

    private static string ReadText(ReadOnlySpan<byte> bytes)
    {
        int end = bytes.IndexOf((byte)0);

        return ShiftJis.GetString(end < 0 ? bytes : bytes[..end]);
    }

    private static int ReadNumber(ReadOnlySpan<byte> bytes)
    {
        string text = ReadText(bytes);

        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number is >= 1 and <= MaximumClassNumber
            ? number : throw new InvalidDataException("Invalid class year or number.");
    }

    internal static InvalidClassHeaderName? ValidateHeaderNames(ClassData classDetails)
    {
        if (!FitsHeaderText(classDetails.University, UniversityNameBytes))
            return new(ClassHeaderNameField.University, classDetails.University);

        foreach (var club in classDetails.Clubs)
        {
            if (!FitsHeaderText(club.Name, ClubNameBytes))
                return new(ClassHeaderNameField.Club, club.Name);
        }

        return null;
    }

    private static bool FitsHeaderText(string fieldText, int fieldBytes)
    {
        try
        {
            return !fieldText.Contains('\0') && ShiftJis.GetByteCount(fieldText) < fieldBytes;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }

    private static void WriteText(Span<byte> bytes, string fieldText)
    {
        if (!FitsHeaderText(fieldText, bytes.Length))
            throw new InvalidDataException("Class or club name exceeds the native AA2 save limits.");

        ShiftJis.GetBytes(fieldText, bytes);
    }

    private ref struct SaveReader(ReadOnlySpan<byte> bytes)
    {
        private const int MaximumVectorElements = 65536;
        private readonly ReadOnlySpan<byte> _bytes = bytes;
        public int Position
        {
            get; private set;
        }
        public int Remaining => _bytes.Length - Position;

        public ReadOnlySpan<byte> Take(int byteCount)
        {
            if (byteCount < 0 || byteCount > Remaining)
                throw new InvalidDataException("Truncated class save.");

            var field = _bytes.Slice(Position, byteCount);
            Position += byteCount;

            return field;
        }

        public byte[] Slice(int start)
        {
            return _bytes[start..Position].ToArray();
        }

        public byte Byte()
        {
            return Take(1)[0];
        }

        public int Int32()
        {
            return BinaryPrimitives.ReadInt32LittleEndian(Take(sizeof(int)));
        }

        public ushort UInt16()
        {
            return BinaryPrimitives.ReadUInt16LittleEndian(Take(sizeof(ushort)));
        }

        public int Seat()
        {
            return Count(Seats - 1);
        }

        public int Count(int maximum = MaximumVectorElements)
        {
            int count = Int32();

            return count >= 0 && count <= maximum ? count : throw new InvalidDataException("Invalid class save count.");
        }

        public void SkipVector(int elementSizeBytes)
        {
            Take(Count() * elementSizeBytes);
        }
    }
}
