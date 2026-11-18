using System.Buffers.Binary;
using System.Globalization;
using System.Text;

internal sealed record NativeClassState(
    byte[] Header,
    Dictionary<int, NativeMemberState> Members,
    byte[] Removed,
    int[] FreeSeats,
    int PlayerSeat);

internal readonly record struct NativeStatusLayout(
    int ActionsStart,
    int ActionsEnd,
    int FixedStart,
    int HistoryStart,
    int HistoryTypeCount)
{
    private static readonly NativeStatusLayout LegacyInitial = new(
        8,
        16,
        40,
        1884,
        75);
    private static readonly NativeStatusLayout CurrentInitial = new(
        8,
        16,
        40,
        1888,
        81);

    internal static NativeStatusLayout Initial(int version)
    {
        return version == ClassSaveFile.LegacyVersion
            ? LegacyInitial : CurrentInitial;
    }
}

internal sealed record NativeMemberState(
    RosterMember Member,
    byte[] Mood,
    Dictionary<int, byte[]> Relationships,
    byte[] Status,
    NativeStatusLayout StatusLayout,
    Dictionary<int, byte[]> Opinions,
    byte[] Lovers);

internal static partial class ClassSaveFile
{
    internal const int LegacyVersion = 100;
    private const int CurrentVersion = 101;
    private const int Seats = ClassSaves.SeatCount;
    private const int OpinionBytes = 89;
    private const int UniversityNameBytes = 64;
    private const int ClassNumberBytes = 16;
    private const int ClubNameBytes = 24;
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
    private const int LoverRecordBytes = 5;
    private const int ShiftJisCodePage = 932;
    private const int ClubCount = 8;
    private const int LegacyFooterBytes = 2;
    private const int CurrentFooterBytes = 3;
    private const int MaximumCycleDay = 42;
    private const int RelationshipPrefixBytes = 16;
    private const int RelationshipFixedBytes = 32;
    private const int ActionVectorCount = 2;
    private const int ActionRecordBytes = 20;
    private const int StatusTripleBytes = 12;
    private const int StatusByteVectorCount = 4;
    private const int StatusByteRecordBytes = 21;
    private const int StatusFixedBytes = 12 * sizeof(int) + 3 * 32 + 0x6a4;
    private const int LegacyHistoryTypeCount = 75;
    private const int MaximumHistoryTypeCount = 256;
    private const int HistoryRecordPrefixBytes = 6;
    private const int ClubsOffset = 114;
    private const int ClubRecordBytes = 25;
    private const int HeaderInitialFlagOffset = 314;
    private const int InitialMoodCount = 9;
    private const int InitialMoodAxes = 3;
    private const int InitialMoodValue = 8;
    private const int MissingStatusCount = 5;
    private const int InitialRelationshipValueCount = 9;
    private const int InitialRelationshipAxisCount = 4;
    private const int InitialRelationshipValue = 2;
    private const int FirstInitialOpinionFlagOffset = 12;
    private const int SecondInitialOpinionFlagOffset = 13;
    private const int InitialOpinionLevel = 2;
    private const int MaximumClassNumber = 9;
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage,
        EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback)!;

    public static string Name(ClassData classDetails)
    {
        global::System.FormattableString classNameFormat = $"{classDetails.University} Year {classDetails.Year} Class {classDetails.ClassNumber}";

        return FormattableString.Invariant(classNameFormat);
    }

    public static ClassSave Read(ReadOnlySpan<byte> bytes, string id, long savedAt)
    {
        var reader = new SaveReader(bytes);
        int version = reader.Int32();
        if (version is not (LegacyVersion or CurrentVersion))
        {
            string unsupportedVersionMessage = $"Unsupported class save version {version}.";
            throw new InvalidDataException(unsupportedVersionMessage);
        }

        var universityBytes = reader.Take(UniversityNameBytes);
        string university = ReadText(universityBytes);
        var yearBytes = reader.Take(ClassNumberBytes);
        int year = ReadNumber(yearBytes);
        var numberBytes = reader.Take(ClassNumberBytes);
        int classNumber = ReadNumber(numberBytes);
        int boys = reader.Count(Seats);
        int girls = reader.Count(Seats);
        if (boys + girls > Seats || university.Length == 0)
        {
            throw new InvalidDataException("Invalid class header.");
        }

        long hours = reader.UInt16();
        int minutes = reader.UInt16();
        int seconds = reader.UInt16();
        if (minutes >= MinutesPerHour || seconds >= SecondsPerMinute)
        {
            throw new InvalidDataException("Invalid class playtime.");
        }

        long playtime = (hours * SecondsPerHour + minutes * SecondsPerMinute + seconds) * MillisecondsPerSecond;
        var clubs = new Club[ClubCount];
        for (int i = 0; i < clubs.Length; i++)
        {
            var clubBytes = reader.Take(ClubNameBytes);
            string club = ReadText(clubBytes);
            int category = reader.Byte();
            if (category >= clubs.Length)
            {
                throw new InvalidDataException("Invalid club category.");
            }

            clubs[i] = new(club, category);
        }
        int footerBytes = version == LegacyVersion ? LegacyFooterBytes : CurrentFooterBytes;
        reader.Take(footerBytes);
        byte[] header = bytes[..reader.Position].ToArray();

        var roster = new Dictionary<int, RosterMember>();
        var members = new Dictionary<int, NativeMemberState>();
        for (int i = 0; i < boys + girls; i++)
        {
            int gender = reader.Byte();
            int seat = reader.Seat();
            var cardBytes = bytes[reader.Position..];
            var card = RosterCard.ReadNative(cardBytes, "");
            var member = card.Member;
            reader.Take(card.ConsumedBytes);
            if (member.Gender != gender || !roster.TryAdd(seat, member))
            {
                throw new InvalidDataException("Invalid or duplicate roster entry.");
            }

            global::System.Collections.Generic.Dictionary<int, global::NativeMemberState> memberStateDestination = members;
            int memberSeat = seat;
            global::NativeMemberState nativeMemberState = ReadMemberState(ref reader, version, member);
            memberStateDestination.Add(memberSeat, nativeMemberState);
        }
        if (roster.Values.Count(
            member => member.Gender == 0) != boys)
        {
            throw new InvalidDataException("Invalid class gender counts.");
        }

        int removedStart = reader.Position;
        int removedCount = reader.Count(Seats);
        for (int i = 0; i < removedCount; i++)
        {
            reader.Take(RemovedFixedBytes);
            int portraitBytes = reader.Count(bytes.Length);
            reader.Take(portraitBytes);
        }
        byte[] removed = reader.Slice(removedStart);
        var freeSeats = new int[reader.Count(Seats)];
        for (int i = 0; i < freeSeats.Length; i++)
        {
            freeSeats[i] = reader.Seat();
        }

        int player = reader.Seat();
        if (reader.Position != bytes.Length)
        {
            throw new InvalidDataException("Unexpected bytes at the end of the class save.");
        }

        string saveId = id;
        long saveTimestamp = savedAt;
        long savedPlaytimeMs = playtime;
        global::ClassData classData = new(
            university,
            year,
            classNumber,
            clubs)
        {
            Roster = roster,
            NativeState = new(
                header,
                members,
                removed,
                freeSeats,
                player),
            CycleDay = header[^2] is >= 1 and <= MaximumCycleDay ? header[^2] : 1,
            Weekday = header[^1] <= (byte)DayOfWeek.Saturday ? (DayOfWeek)header[^1] : DayOfWeek.Sunday,
        };

        return new(
            saveId,
            saveTimestamp,
            savedPlaytimeMs,
            classData);
    }

    private static NativeMemberState ReadMemberState(ref SaveReader reader, int version, RosterMember member)
    {
        int blockStart = reader.Position;
        reader.SkipVector(sizeof(int));
        reader.SkipVector(sizeof(int));
        byte[] mood = reader.Slice(blockStart);
        int recordCount = reader.Count(Seats);
        var relationships = new Dictionary<int, byte[]>();
        for (int i = 0; i < recordCount; i++)
        {
            blockStart = reader.Position;
            int target = reader.Seat();
            reader.Take(RelationshipPrefixBytes);
            reader.SkipVector(sizeof(int));
            reader.Take(RelationshipFixedBytes);
            reader.SkipVector(sizeof(int));
            reader.Take(sizeof(int));
            byte[] relationship = reader.Slice(blockStart);
            if (!relationships.TryAdd(target, relationship))
            {
                throw new InvalidDataException("Duplicate class relationship.");
            }
        }

        blockStart = reader.Position;
        reader.SkipVector(sizeof(int));
        reader.SkipVector(sizeof(int));
        int actionsStart = reader.Position - blockStart;
        for (int i = 0; i < ActionVectorCount; i++)
        {
            int rows = reader.Count();
            for (int row = 0; row < rows; row++)
            {
                reader.Take(sizeof(int));
                reader.SkipVector(ActionRecordBytes);
            }
        }
        int actionsEnd = reader.Position - blockStart;
        for (int i = 0; i < ActionVectorCount; i++)
        {
            reader.SkipVector(StatusTripleBytes);
        }

        for (int i = 0; i < StatusByteVectorCount; i++)
        {
            reader.SkipVector(StatusByteRecordBytes);
        }

        int fixedStart = reader.Position - blockStart;
        reader.Take(StatusFixedBytes);
        // Version 100 stores the 75 history lists directly. Version 101 prefixes the list count.
        int historyTypeCount = version == LegacyVersion ? LegacyHistoryTypeCount : reader.Count(MaximumHistoryTypeCount);
        int historyOffset = reader.Position - blockStart;
        for (int i = 0; i < historyTypeCount; i++)
        {
            int rows = reader.Count();
            for (int row = 0; row < rows; row++)
            {
                reader.Take(HistoryRecordPrefixBytes);
                int payloadBytes = reader.UInt16();
                reader.Take(payloadBytes);
            }
        }
        byte[] status = reader.Slice(blockStart);
        var opinions = new Dictionary<int, byte[]>();
        recordCount = reader.Count(Seats);
        for (int i = 0; i < recordCount; i++)
        {
            blockStart = reader.Position;
            int target = reader.Seat();
            reader.Take(OpinionBytes - sizeof(int));
            byte[] opinion = reader.Slice(blockStart);
            if (!opinions.TryAdd(target, opinion))
            {
                throw new InvalidDataException("Duplicate class opinion.");
            }
        }
        if (reader.Count(Seats) != Seats)
        {
            throw new InvalidDataException("Invalid class lover table.");
        }

        global::RosterMember savedMember = member;
        byte[] moodBytes = mood;
        global::System.Collections.Generic.Dictionary<int, byte[]> relationshipRecords = relationships;
        byte[] statusBytes = status;
        global::NativeStatusLayout statusLayout = new(
            actionsStart,
            actionsEnd,
            fixedStart,
            historyOffset,
            historyTypeCount);
        global::System.Collections.Generic.Dictionary<int, byte[]> opinionRecords = opinions;
        const int loverTableBytes = Seats * LoverRecordBytes;
        byte[] loverTable = reader.Take(loverTableBytes).ToArray();

        return new(
            savedMember,
            moodBytes,
            relationshipRecords,
            statusBytes,
            statusLayout,
            opinionRecords,
            loverTable);
    }

    public static byte[] Write(ClassData classToSave, long playtimeMs, CampusSocialState? social = null)
    {
        var native = classToSave.NativeState;
        byte[] header = native is null ? CreateHeader(classToSave) : (byte[])native.Header.Clone();
        int version = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (version == CurrentVersion && social is not null)
        {
            header[HeaderInitialFlagOffset] = social.InitialDay ? (byte)1 : (byte)0;
        }

        int boys = classToSave.Roster.Values.Count(
            member => member.Gender == 0);
        var boyCountBytes = header.AsSpan(BoyCountOffset);
        BinaryPrimitives.WriteInt32LittleEndian(boyCountBytes, boys);
        var girlCountBytes = header.AsSpan(GirlCountOffset);
        int girls = classToSave.Roster.Count - boys;
        BinaryPrimitives.WriteInt32LittleEndian(girlCountBytes, girls);
        long seconds = Math.Clamp(playtimeMs, 0, MaximumPlaytimeMs) / MillisecondsPerSecond;
        var hourBytes = header.AsSpan(PlaytimeHoursOffset);
        ushort hours = (ushort)(seconds / SecondsPerHour);
        BinaryPrimitives.WriteUInt16LittleEndian(hourBytes, hours);
        var minuteBytes = header.AsSpan(PlaytimeMinutesOffset);
        ushort minutes = (ushort)(seconds / SecondsPerMinute % MinutesPerHour);
        BinaryPrimitives.WriteUInt16LittleEndian(minuteBytes, minutes);
        var secondBytes = header.AsSpan(PlaytimeSecondsOffset);
        ushort remainingSeconds = (ushort)(seconds % SecondsPerMinute);
        BinaryPrimitives.WriteUInt16LittleEndian(secondBytes, remainingSeconds);
        header[^2] = (byte)classToSave.CycleDay;
        header[^1] = (byte)classToSave.Weekday;

        using var saveStream = new MemoryStream();
        using var writer = new BinaryWriter(saveStream);
        writer.Write(header);
        var retained = new Dictionary<int, NativeMemberState>();
        if (native is not null)
        {
            foreach (var (seat, original) in native.Members)
            {
                if (classToSave.RetainsMember(seat, original))
                {
                    retained.Add(seat, original);
                }
            }
        }
        bool rosterChanged = native is null || retained.Count != classToSave.Roster.Count || retained.Count != native.Members.Count;
        foreach (var (seat, member) in classToSave.Roster)
        {
            global::System.IO.BinaryWriter genderWriter = writer;
            byte genderByte = (byte)member.Gender;
            genderWriter.Write(genderByte);
            writer.Write(seat);
            global::System.IO.BinaryWriter cardWriter = writer;
            global::RosterMember memberToSave = social?.WithUpdatedCard(seat, member) ?? member;
            RosterCard.WriteNative(cardWriter, memberToSave);
            retained.TryGetValue(seat, out var original);
            if (social?.WriteMood(writer, seat, original?.Mood) != true)
            {
                if (original is null)
                {
                    WriteInitialMood(writer);
                }
                else
                {
                    writer.Write(original.Mood);
                }
            }
            WriteRelationships(
                writer,
                seat,
                classToSave,
                original,
                retained,
                rosterChanged,
                social);
            if (social?.WriteStatus(
                writer,
                seat,
                original,
                version) != true)
            {
                global::System.IO.BinaryWriter statusWriter = writer;
                byte[] statusBytes = original?.Status ?? InitialStatus(version);
                statusWriter.Write(statusBytes);
            }

            WriteOpinions(
                writer,
                seat,
                classToSave,
                original,
                retained,
                rosterChanged,
                social);
            writer.Write(Seats);
            for (int target = 0; target < Seats; target++)
            {
                if (social?.WriteRomanceLover(writer, seat, target) == true)
                {
                    continue;
                }

                if (original is not null && (!rosterChanged || retained.ContainsKey(target)))
                {
                    int loverOffset = target * LoverRecordBytes;
                    var lover = original.Lovers.AsSpan(loverOffset, LoverRecordBytes);
                    writer.Write(lover);
                }
                else
                {
                    writer.Write((byte)0);
                    writer.Write(0);
                }
            }
        }
        if (native is null)
        {
            writer.Write(0);
        }
        else
        {
            writer.Write(native.Removed);
        }

        var freeSeats = social?.NewcomerSeats.ToArray() ?? native?.FreeSeats ?? [];
        if (native is not null && rosterChanged && social is null)
        {
            var removedSeats = native.Members.Keys.Except(classToSave.Roster.Keys).ToHashSet();
            freeSeats = freeSeats
                .Where(
                    seat => !removedSeats.Contains(seat))
                .ToArray();
        }

        writer.Write(freeSeats.Length);
        foreach (int seat in freeSeats)
        {
            writer.Write(seat);
        }

        writer.Write(classToSave.PlayerSeat);

        return saveStream.ToArray();
    }

    internal static bool HasInitialDay(NativeClassState? native)
    {
        if (native is null)
        {
            return true;
        }

        int version = BinaryPrimitives.ReadInt32LittleEndian(native.Header);

        return version == CurrentVersion && native.Header[HeaderInitialFlagOffset] != 0;
    }

    private static byte[] CreateHeader(ClassData classDetails)
    {
        var header = new byte[ClassHeaderBytes];
        BinaryPrimitives.WriteInt32LittleEndian(header, CurrentVersion);
        var universityBytes = header.AsSpan(sizeof(int), UniversityNameBytes);
        WriteText(universityBytes, classDetails.University);
        var yearBytes = header.AsSpan(sizeof(int) + UniversityNameBytes, ClassNumberBytes);
        string year = classDetails.Year.ToString(CultureInfo.InvariantCulture);
        WriteText(yearBytes, year);
        var numberBytes = header.AsSpan(sizeof(int) + UniversityNameBytes + ClassNumberBytes, ClassNumberBytes);
        string classNumberText = classDetails.ClassNumber.ToString(CultureInfo.InvariantCulture);
        WriteText(numberBytes, classNumberText);
        for (int i = 0; i < classDetails.Clubs.Count; i++)
        {
            int clubOffset = ClubsOffset + i * ClubRecordBytes;
            var clubBytes = header.AsSpan(clubOffset, ClubNameBytes);
            WriteText(clubBytes, classDetails.Clubs[i].Name);
            header[clubOffset + ClubNameBytes] = (byte)classDetails.Clubs[i].Category;
        }
        header[HeaderInitialFlagOffset] = 1;

        return header;
    }

    private static void WriteInitialMood(BinaryWriter writer)
    {
        writer.Write(InitialMoodCount);
        for (int i = 0; i < InitialMoodCount; i++)
        {
            writer.Write(i);
        }

        writer.Write(InitialMoodAxes);
        for (int i = 0; i < InitialMoodAxes; i++)
        {
            writer.Write(InitialMoodValue);
        }
    }

    internal static byte[] InitialStatus(int version)
    {
        var layout = NativeStatusLayout.Initial(version);
        var status = new byte[layout.HistoryStart + layout.HistoryTypeCount * sizeof(int)];
        int missingStatusOffset = layout.FixedStart + MissingStatusCount * sizeof(int);
        const int missingStatusBytes = MissingStatusCount * sizeof(int);
        status.AsSpan(missingStatusOffset, missingStatusBytes).Fill(byte.MaxValue);
        if (version == CurrentVersion)
        {
            int countOffset = layout.HistoryStart - sizeof(int);
            var countBytes = status.AsSpan(countOffset);
            BinaryPrimitives.WriteInt32LittleEndian(countBytes, layout.HistoryTypeCount);
        }

        return status;
    }

    private static void WriteRelationships(
        BinaryWriter writer,
        int seat,
        ClassData classDetails,
        NativeMemberState? original,
        Dictionary<int, NativeMemberState> retained,
        bool rosterChanged,
        CampusSocialState? social)
    {
        if (!rosterChanged && original is not null)
        {
            var added = classDetails.Roster.Keys.Where(
                target => target != seat && !original.Relationships.ContainsKey(target) &&
                social?.HasRelationshipChanges(seat, target) == true).ToArray();
            global::System.IO.BinaryWriter extendedRelationshipCountWriter = writer;
            int extendedRelationshipCount = original.Relationships.Count + added.Length;
            extendedRelationshipCountWriter.Write(extendedRelationshipCount);
            foreach (var (target, relationship) in original.Relationships)
            {
                if (social?.WriteRelationship(writer, seat, target) != true)
                {
                    writer.Write(relationship);
                }
            }

            foreach (int target in added)
            {
                social!.WriteRelationship(writer, seat, target);
            }

            return;
        }
        global::System.IO.BinaryWriter rebuiltRelationshipCountWriter = writer;
        int rebuiltRelationshipCount = classDetails.Roster.Count - 1;
        rebuiltRelationshipCountWriter.Write(rebuiltRelationshipCount);
        foreach (int target in classDetails.Roster.Keys)
        {
            if (target == seat)
            {
                continue;
            }

            if (social?.WriteRelationship(writer, seat, target) == true)
            {
                continue;
            }

            if (original is not null && retained.ContainsKey(target) && original.Relationships.TryGetValue(target, out var relationship))
            {
                writer.Write(relationship);
            }
            else
            {
                writer.Write(target);
                var emptyRelationshipValues = new byte[InitialRelationshipValueCount * sizeof(int)];
                writer.Write(emptyRelationshipValues);
                for (int axis = 0; axis < InitialRelationshipAxisCount; axis++)
                {
                    writer.Write(InitialRelationshipValue);
                }

                writer.Write(0);
                writer.Write(0);
            }
        }
    }

    private static void WriteOpinions(
        BinaryWriter writer,
        int seat,
        ClassData classDetails,
        NativeMemberState? original,
        Dictionary<int, NativeMemberState> retained,
        bool rosterChanged,
        CampusSocialState? social)
    {
        if (!rosterChanged && original is not null)
        {
            var added = classDetails.Roster.Keys.Where(
                target => target != seat && !original.Opinions.ContainsKey(target))
                .Select(
                    target => social?.UpdatedOpinion(seat, target))
                .OfType<byte[]>()
                .ToArray();
            global::System.IO.BinaryWriter extendedOpinionCountWriter = writer;
            int extendedOpinionCount = original.Opinions.Count + added.Length;
            extendedOpinionCountWriter.Write(extendedOpinionCount);
            foreach (var (target, opinion) in original.Opinions)
            {
                global::System.IO.BinaryWriter opinionRecordWriter = writer;
                byte[] opinionBytes = social?.UpdatedOpinion(seat, target) ?? opinion;
                opinionRecordWriter.Write(opinionBytes);
            }

            foreach (var opinion in added)
            {
                writer.Write(opinion);
            }

            return;
        }
        global::System.IO.BinaryWriter rebuiltOpinionCountWriter = writer;
        int rebuiltOpinionCount = classDetails.Roster.Count - 1;
        rebuiltOpinionCountWriter.Write(rebuiltOpinionCount);
        foreach (int target in classDetails.Roster.Keys)
        {
            if (target == seat)
            {
                continue;
            }

            if (social?.UpdatedOpinion(seat, target) is { } updated)
            {
                writer.Write(updated);
            }
            else if (original is not null && retained.ContainsKey(target) && original.Opinions.TryGetValue(target, out var opinion))
            {
                writer.Write(opinion);
            }
            else
            {
                global::System.IO.BinaryWriter initialOpinionWriter = writer;
                byte[] initialOpinionBytes = InitialOpinion(target);
                initialOpinionWriter.Write(initialOpinionBytes);
            }
        }
    }

    internal static byte[] InitialOpinion(int target)
    {
        var opinionBytes = new byte[OpinionBytes];
        BinaryPrimitives.WriteInt32LittleEndian(opinionBytes, target);
        opinionBytes[FirstInitialOpinionFlagOffset] = 1;
        opinionBytes[SecondInitialOpinionFlagOffset] = 1;
        opinionBytes[OpinionBytes - sizeof(int)] = InitialOpinionLevel;

        return opinionBytes;
    }

    private static string ReadText(ReadOnlySpan<byte> bytes)
    {
        int nullTerminatorIndex = bytes.IndexOf((byte)0);

        var encoding = ShiftJis;
        var textBytes = nullTerminatorIndex < 0 ? bytes : bytes[..nullTerminatorIndex];

        return encoding.GetString(textBytes);
    }

    private static int ReadNumber(ReadOnlySpan<byte> bytes)
    {
        string text = ReadText(bytes);

        return int.TryParse(
            text,
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out int yearOrClassNumber) && yearOrClassNumber is >= 1 and <= MaximumClassNumber
            ? yearOrClassNumber : throw new InvalidDataException("Invalid class year or number.");
    }

    private static void WriteText(Span<byte> bytes, string fieldText)
    {
        int encodedByteCount = ShiftJis.GetByteCount(fieldText);
        if (encodedByteCount >= bytes.Length)
        {
            throw new InvalidDataException("Class name or club name exceeds the original save format limit.");
        }

        var encoding = ShiftJis;
        var characters = fieldText.AsSpan();
        encoding.GetBytes(characters, bytes);
    }

    private ref struct SaveReader
    {
        private const int MaximumVectorElements = 65536;
        private readonly ReadOnlySpan<byte> _bytes;

        public SaveReader(ReadOnlySpan<byte> bytes)
        {
            _bytes = bytes;
        }

        public int Position
        {
            get; private set;
        }

        public ReadOnlySpan<byte> Take(int byteCount)
        {
            if (byteCount < 0 || byteCount > _bytes.Length - Position)
            {
                throw new InvalidDataException("Truncated class save.");
            }

            var takenBytes = _bytes.Slice(Position, byteCount);
            Position += byteCount;

            return takenBytes;
        }

        public byte[] Slice(int startOffset)
        {
            return _bytes[startOffset..Position].ToArray();
        }

        public byte Byte()
        {
            return Take(1)[0];
        }

        public int Int32()
        {
            var bytes = Take(sizeof(int));

            return BinaryPrimitives.ReadInt32LittleEndian(bytes);
        }

        public ushort UInt16()
        {
            var bytes = Take(sizeof(ushort));

            return BinaryPrimitives.ReadUInt16LittleEndian(bytes);
        }

        public int Seat()
        {
            const int maximumSeat = Seats - 1;

            return Count(maximumSeat);
        }

        public int Count(int maximum = MaximumVectorElements)
        {
            int count = Int32();

            return count >= 0 && count <= maximum ? count : throw new InvalidDataException("Invalid class save count.");
        }

        public void SkipVector(int elementSizeBytes)
        {
            int byteCount = Count() * elementSizeBytes;
            Take(byteCount);
        }
    }
}
