using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using AAReborn.Characters;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Reborn;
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
internal readonly record struct SaveExpectation(CampusPeriod? Period, CampusSnapshotStatus Status, bool HasModules);

internal readonly record struct NativeStatusLayout(int ActionsStart, int FixedStart, int HistoryStart, int HistoryTypeCount)
{
    private static readonly NativeStatusLayout LegacyInitial = new(8, 40, 1884, 75);
    private static readonly NativeStatusLayout CurrentInitial = new(8, 40, 1888, 81);

    internal static NativeStatusLayout Initial(int version) => version == ClassSaveFile.LegacyVersion ? LegacyInitial : CurrentInitial;
}

internal record NativeMemberSections(byte[] Mood, Dictionary<int, byte[]> Relationships, byte[] Status, Dictionary<int, byte[]> Opinions, byte[] Lovers);
internal sealed record NativeMemberState(Guid CharacterId, byte[] Mood, Dictionary<int, byte[]> Relationships, byte[] Status, NativeStatusLayout StatusLayout, Dictionary<int, byte[]> Opinions, byte[] Lovers) : NativeMemberSections(Mood, Relationships, Status, Opinions, Lovers);

internal static partial class ClassSaveFile
{
    internal const int LegacyVersion = 100;
    internal const int CurrentVersion = 101;
    internal const int Seats = 25;
    internal const int UniversityNameBytes = 64;
    private const int ClassNumberBytes = 16;
    internal const int ClubNameBytes = 24;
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
    private const int ShiftJisCodePage = 932;
    private const byte MorningBedroom = 0;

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

    private const int GuidBytes = 16;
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
    private static ReadOnlySpan<byte> ResumeTag => "arSv"u8;

    internal static ClassSave Read(ReadOnlyMemory<byte> bytes, string id, long savedAt) => ReadClass(bytes, id, savedAt, null);

    internal static ClassData ReadPlanningClass(byte[] bytes, BinaryReader identities) => ReadClass(bytes, "", 0, identities).SavedClass;

    private static ClassSave ReadClass(ReadOnlyMemory<byte> bytes, string id, long savedAt, BinaryReader? identities)
    {
        var reader = new SaveReader(bytes.Span);
        int version = reader.Int32();

        if (version is not (LegacyVersion or CurrentVersion))
            throw new InvalidDataException($"Unsupported class save version {version}.");

        string university = ReadText(reader.Take(UniversityNameBytes));
        int year = ReadNumber(reader.Take(ClassNumberBytes));
        int classNumber = ReadNumber(reader.Take(ClassNumberBytes));
        // The header split can be stale. Only the total determines how many records follow.
        int memberCount = reader.Count(Seats) + reader.Count(Seats);

        if (memberCount > Seats || university.Length == 0)
            throw new InvalidDataException("Invalid class header.");

        long hours = reader.UInt16();
        int minutes = reader.UInt16();
        int seconds = reader.UInt16();

        if (minutes >= MinutesPerHour || seconds >= SecondsPerMinute)
            throw new InvalidDataException("Invalid class playtime.");

        var clubs = new Club[ClubCount];

        for (var index = 0; index < clubs.Length; index++)
        {
            string name = ReadText(reader.Take(ClubNameBytes));
            int category = reader.Byte();

            if (category >= clubs.Length)
                throw new InvalidDataException("Invalid club category.");

            clubs[index] = new Club(name, category);
        }

        reader.Take(version == LegacyVersion ? LegacyFooterBytes : CurrentFooterBytes);
        byte[] header = reader.Slice(0);
        var roster = new Dictionary<int, RosterMember>();
        var members = new Dictionary<int, NativeMemberState>();

        for (var index = 0; index < memberCount; index++)
        {
            int gender = reader.Byte();
            int seat = reader.Seat();
            RosterCard.NativeCardLayout layout = RosterCard.ReadLayout(bytes[reader.Position..]);
            RosterMember member = RosterCard.ProjectMember(reader.Take(layout.PreviewBytes + layout.NativeBytes), "", layout);

            if (member.Gender != gender || !roster.TryAdd(seat, member))
                throw new InvalidDataException("Invalid or duplicate roster entry.");

            members.Add(seat, ReadMemberState(ref reader, version, member.CharacterId));
        }

        int removedStart = reader.Position;
        Dictionary<int, Range> removed = ReadRemovedRecords(ref reader);
        byte[] removedBytes = reader.Slice(removedStart);
        var freeSeats = new int[reader.Count(Seats)];

        for (var index = 0; index < freeSeats.Length; index++)
            freeSeats[index] = reader.Seat();

        int player = reader.Seat();
        Dictionary<int, RemovedClassMember> removedMembers = DecodeRemovedMembers(removed, removedBytes);
        ClassSaveTrailer? trailer = identities is null ? ReadTrailer(ref reader, bytes) : null;

        if (identities is not null)
        {
            if (roster.Count == 0)
                throw new InvalidDataException("The pending NPC planner has an empty frozen roster.");

            foreach ((int seat, RosterMember member) in roster)
            {
                roster[seat] = member with
                {
                    CharacterId = new Guid(identities.ReadBytes(GuidBytes))
                };
            }

            if (!roster.ContainsKey(player))
                player = roster.Keys.First();
        }

        if (trailer?.Resume is { Snapshot: { } campus } campusResume)
        {
            if (CampusRosterMatches(campus, roster, removedMembers, player))
            {
                foreach ((int seat, Guid identity) in campus.Session.CharacterIds)
                {
                    RosterMember member = roster[seat] with
                    {
                        CharacterId = identity
                    };

                    roster[seat] = member;

                    members[seat] = members[seat] with
                    {
                        CharacterId = member.CharacterId
                    };
                }

                foreach ((int seat, Guid identity) in campus.Session.RemovedCharacterIds)
                {
                    RemovedClassMember departed = removedMembers[seat];

                    removedMembers[seat] = departed with
                    {
                        Identity = departed.Identity with
                        {
                            CharacterId = identity
                        }
                    };
                }
            }
            else
            {
                trailer = InvalidCampusTrailer(campusResume);
            }
        }

        var native = new NativeClassState(header, members, removedBytes, freeSeats, player);

        var classDetails = new ClassData(university, year, classNumber, clubs)
        {
            Roster = roster,
            NativeState = identities is null ? native : null,
            RemovedMembers = removedMembers,
            CycleDay = header[^2] is >= 1 and <= MaximumCycleDay ? header[^2] : 1,
            Weekday = header[^1] <= (byte)DayOfWeek.Saturday ? (DayOfWeek)header[^1] : DayOfWeek.Sunday,
            SelectedPlayer = roster.TryGetValue(player, out RosterMember? selectedMember) ? new SelectedPlayerIdentity(player, selectedMember.CharacterId) : null
        };

        ClassProgress progress = NativeClassProgress.Read(classDetails, native);

        if (trailer?.Resume is { Snapshot: { } restored } validResume && (!restored.Social.MatchesHistory(progress) || !CampusAutonomyCheckpointFormat.MatchesPlanningHistory(restored.Autonomy, progress, restored.Social) || trailer.ModuleState?.ValidateWorld(classDetails) == false))
            trailer = InvalidCampusTrailer(validResume);

        long playtime = (hours * SecondsPerHour + minutes * SecondsPerMinute + seconds) * MillisecondsPerSecond;

        return new ClassSave(id, savedAt, playtime, classDetails with
        {
            Progress = progress
        })
        {
            Trailer = trailer
        };
    }

    private static ClassSaveTrailer? ReadTrailer(ref SaveReader reader, ReadOnlyMemory<byte> bytes)
    {
        if (reader.Remaining < ResumeTag.Length || !reader.Take(ResumeTag.Length).SequenceEqual(ResumeTag))
            return null;

        if (reader.Remaining == 0)
            return InvalidCampusTrailer(new ClassSaveResume(null));

        byte periodId = reader.Byte();
        var period = (CampusPeriod)periodId;
        var resume = new ClassSaveResume(periodId == MorningBedroom ? null : period);
        bool onCampus = CampusSchedule.IsFreeTime(period);

        if (!onCampus && periodId != MorningBedroom && period != CampusPeriod.Home)
            return InvalidCampusTrailer(resume);

        try
        {
            ReadOnlyMemory<byte> moduleBytes = ReadSection(ref reader, bytes);
            ReadOnlyMemory<byte> campusBytes = ReadSection(ref reader, bytes);

            if (reader.Remaining != 0 || onCampus == campusBytes.IsEmpty)
                return InvalidCampusTrailer(resume);

            AauModuleSave? modules = moduleBytes.IsEmpty ? null : AauModuleSave.Read(moduleBytes);

            if ((!moduleBytes.IsEmpty && modules is null) || onCampus != modules?.World is not null)
                return InvalidCampusTrailer(resume);

            if (!onCampus)
                return new ClassSaveTrailer(resume, modules);

            if (campusBytes.Span[0] != CampusSnapshotFormat.Version)
                return new ClassSaveTrailer(resume with
                {
                    SnapshotStatus = CampusSnapshotStatus.UnsupportedVersion
                }, null);

            CampusSnapshot? snapshot = CampusSnapshotFormat.Read(campusBytes, period);

            if (snapshot is null)
                return InvalidCampusTrailer(resume);

            return new ClassSaveTrailer(resume with
            {
                Snapshot = snapshot,
                SnapshotStatus = CampusSnapshotStatus.Complete
            }, modules);
        }
        catch (InvalidDataException)
        {
            return InvalidCampusTrailer(resume);
        }
    }

    private static ReadOnlyMemory<byte> ReadSection(ref SaveReader reader, ReadOnlyMemory<byte> bytes)
    {
        int length = reader.Int32();
        int start = reader.Position;
        reader.Take(length);

        return bytes.Slice(start, length);
    }

    private static ClassSaveTrailer InvalidCampusTrailer(ClassSaveResume resume) => new(resume with
    {
        Snapshot = null,
        SnapshotStatus = CampusSnapshotStatus.Invalid
    }, null);

    private static bool CampusRosterMatches(CampusSnapshot snapshot, IReadOnlyDictionary<int, RosterMember> roster, IReadOnlyDictionary<int, RemovedClassMember> removed, int player)
    {
        IReadOnlyDictionary<int, Guid> identity = snapshot.Session.CharacterIds;
        IReadOnlyDictionary<int, Guid> removedIdentity = snapshot.Session.RemovedCharacterIds;
        CampusWorldCheckpoint world = snapshot.World;
        CampusPlayerTravelCheckpoint travel = world.PlayerTravel;
        var occupiedSeats = roster.Keys.ToHashSet();

        try
        {
            CampusAutonomyCheckpointFormat.ValidateRoster(snapshot.Autonomy, occupiedSeats);
        }
        catch (InvalidDataException)
        {
            return false;
        }

        return roster.ContainsKey(player) &&
            identity.Count == roster.Count &&
            identity.Keys.All(roster.ContainsKey) &&
            identity.Values.All(static character => character != Guid.Empty) &&
            identity.Values.Distinct().Count() == roster.Count &&
            removedIdentity.Count == removed.Count &&
            removedIdentity.Keys.All(removed.ContainsKey) &&
            removedIdentity.Values.All(static character => character != Guid.Empty) &&
            world.RosterOrder.Length == roster.Count &&
            occupiedSeats.SetEquals(world.RosterOrder) &&
            world.SchoolDay.Students.Count == roster.Count &&
            world.SchoolDay.Students.Keys.All(roster.ContainsKey) &&
            world.Locations.Keys.All(roster.ContainsKey) &&
            world.Motions.Keys.All(roster.ContainsKey) &&
            world.RoomPoints.Keys.All(roster.ContainsKey) &&
            world.PendingArrivals.Keys.All(roster.ContainsKey) &&
            world.SundayReturnees.Keys.All(roster.ContainsKey) &&
            snapshot.Social.Actors.Count == roster.Count &&
            snapshot.Social.Actors.Keys.All(roster.ContainsKey) &&
            snapshot.Social.MostPopularSeats.All(roster.ContainsKey) &&
            snapshot.Social.ChangedRelationships.All(relationship => roster.ContainsKey(relationship.Owner) && roster.ContainsKey(relationship.Other)) &&
            (travel.PursuitSeat is not { } pursuit || roster.ContainsKey(pursuit)) &&
            (travel.QueuedPursuitSeat is not { } queued || roster.ContainsKey(queued));
    }

    private static NativeMemberState ReadMemberState(ref SaveReader reader, int version, Guid characterId)
    {
        int start = reader.Position;
        reader.SkipVector(sizeof(int));
        reader.SkipVector(sizeof(int));
        byte[] mood = reader.Slice(start);

        int relationshipCount = reader.Count(Seats);
        var relationships = new Dictionary<int, byte[]>(relationshipCount);

        for (var index = 0; index < relationshipCount; index++)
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
        NativeStatusLayout layout = ReadStatusLayout(ref reader, version);
        byte[] status = reader.Slice(start);

        int opinionCount = reader.Count(Seats);
        var opinions = new Dictionary<int, byte[]>(opinionCount);

        for (var index = 0; index < opinionCount; index++)
        {
            start = reader.Position;
            int target = reader.Seat();
            reader.Take(OpinionBytes - sizeof(int));

            if (!opinions.TryAdd(target, reader.Slice(start)))
                throw new InvalidDataException("Duplicate class opinion.");
        }

        if (reader.Count(Seats) != Seats)
            throw new InvalidDataException("Invalid class lover table.");

        return new NativeMemberState(characterId, mood, relationships, status, layout, opinions, reader.Take(Seats * LoverRecordBytes).ToArray());
    }

    private static NativeStatusLayout ReadStatusLayout(ref SaveReader reader, int version)
    {
        int start = reader.Position;
        reader.SkipVector(sizeof(int));
        reader.SkipVector(sizeof(int));
        int actionsStart = reader.Position - start;

        for (var direction = 0; direction < ActionVectorCount; direction++)
        {
            int targetCount = reader.Count();

            for (var index = 0; index < targetCount; index++)
            {
                reader.Take(sizeof(int));
                reader.SkipVector(ActionRecordBytes);
            }
        }

        for (var direction = 0; direction < ActionVectorCount; direction++)
            reader.SkipVector(AgreementRecordBytes);

        for (var vector = 0; vector < RoomRequestVectorCount; vector++)
            reader.SkipVector(RoomRequestRecordBytes);

        int fixedStart = reader.Position - start;
        reader.Take(StatusFixedBytes);
        // Version 100 stores the 75 history lists directly. Version 101 prefixes the list count.
        int historyCount = version == LegacyVersion ? LegacyHistoryTypeCount : reader.Count(MaximumHistoryTypeCount);
        int historyStart = reader.Position - start;

        for (var historyType = 0; historyType < historyCount; historyType++)
        {
            int entryCount = reader.Count();

            for (var index = 0; index < entryCount; index++)
            {
                reader.Take(HistoryRecordPrefixBytes);
                reader.Take(reader.UInt16());
            }
        }

        return new NativeStatusLayout(actionsStart, fixedStart, historyStart, historyCount);
    }

    internal static ClassSave Validate(ReadOnlyMemory<byte> bytes, SaveExpectation expected, string id)
    {
        ClassSave encoded = Read(bytes, id, 0);

        if (encoded.Resume?.SnapshotStatus != expected.Status || encoded.Resume.Period != expected.Period || (expected.HasModules && encoded.ModuleState is null))
            throw new InvalidDataException("The encoded save is missing class resume state.");

        return encoded;
    }

    internal static ReadOnlyMemory<byte> Write(ClassData classDetails, long playtimeMs, ClassSaveTrailer? trailer = null)
    {
        NativeClassState? native = classDetails.NativeState;
        byte[] header = HeaderForWrite(classDetails);
        int version = BinaryPrimitives.ReadInt32LittleEndian(header);
        UpdateHeader(header, classDetails, playtimeMs, version);

        var retained = new Dictionary<int, NativeMemberState>(classDetails.Roster.Count);

        if (native is not null)
            foreach ((int seat, NativeMemberState original) in native.Members)
            {
                if (classDetails.Roster.TryGetValue(seat, out RosterMember? current) && current.CharacterId == original.CharacterId)
                    retained.Add(seat, original);
            }

        bool rosterChanged = native is null || retained.Count != classDetails.Roster.Count || retained.Count != native.Members.Count;
        const int memberSectionCounts = 3;
        const int finalWords = 2;
        int memberOverhead = sizeof(byte) + (1 + memberSectionCounts) * sizeof(int);
        long capacity = (long)header.Length + (native?.Removed.Length ?? sizeof(int)) + (finalWords + (classDetails.Progress?.NewcomerSeats.Length ?? native?.FreeSeats.Length ?? 0)) * sizeof(int) + memberOverhead * classDetails.Roster.Count;

        foreach (RosterMember member in classDetails.Roster.Values)
            capacity += member.NativeCard?.Length ?? 0;

        foreach (NativeMemberState member in retained.Values)
        {
            capacity += member.Status.Length + member.Mood.Length + member.Lovers.Length;

            foreach (byte[] relationship in member.Relationships.Values)
                capacity += relationship.Length;

            capacity += member.Opinions.Count * OpinionBytes;
        }

        using var stream = new MemoryStream(checked((int)capacity));
        using var writer = new BinaryWriter(stream);
        writer.Write(header);

        foreach ((int seat, RosterMember member) in classDetails.Roster)
        {
            writer.Write((byte)member.Gender);
            writer.Write(seat);
            RosterCard.WriteNative(writer, member);

            NativeMemberState basis = rosterChanged ? CreateMemberBasis(seat, classDetails, retained, version) : retained[seat];
            NativeMemberSections state = classDetails.Progress is null ? basis : NativeClassProgress.Capture(seat, classDetails, basis, version);
            writer.Write(state.Mood);
            WriteRecords(writer, state.Relationships);
            writer.Write(state.Status);
            WriteRecords(writer, state.Opinions);
            writer.Write(Seats);
            writer.Write(state.Lovers);
        }

        WriteRemovedMembers(writer, classDetails);
        int[] freeSeats = classDetails.Progress?.NewcomerSeats ?? native?.FreeSeats ?? [];

        if (native is not null && rosterChanged && classDetails.Progress is null)
            freeSeats = freeSeats.Where(classDetails.Roster.ContainsKey).ToArray();

        writer.Write(freeSeats.Length);

        foreach (int seat in freeSeats)
            writer.Write(seat);

        writer.Write(!rosterChanged && classDetails.SelectedPlayer is null ? native!.PlayerSeat : classDetails.PlayerSeat);

        if (trailer is not null)
            WriteTrailer(writer, trailer);

        return stream.GetBuffer().AsMemory(0, (int)stream.Length);
    }

    private static void WriteTrailer(BinaryWriter writer, ClassSaveTrailer trailer)
    {
        ClassSaveResume resume = trailer.Resume;
        bool onCampus = resume.Period.HasValue && resume.Period != CampusPeriod.Home;

        if (onCampus != resume.Snapshot is not null || onCampus != trailer.ModuleState?.World is not null)
            throw new InvalidDataException("A campus save requires a full campus snapshot and module world state.");

        writer.Write(ResumeTag);
        writer.Write(resume.Period is { } period ? (byte)period : MorningBedroom);
        WriteSizedSection(writer, trailer.ModuleState, static (output, state) => state.Write(output));
        WriteSizedSection(writer, resume.Snapshot, CampusSnapshotFormat.Write);
    }

    private static void WriteSizedSection<T>(BinaryWriter writer, T? section, Action<BinaryWriter, T> write) where T : class
    {
        Stream stream = writer.BaseStream;
        long lengthPosition = stream.Position;
        writer.Write(0);

        if (section is null)
            return;

        write(writer, section);
        long end = stream.Position;
        stream.Position = lengthPosition;
        writer.Write(checked((int)(end - lengthPosition - sizeof(int))));
        stream.Position = end;
    }

    internal static bool HasInitialDay(NativeClassState native) => BinaryPrimitives.ReadInt32LittleEndian(native.Header) == CurrentVersion && native.Header[HeaderInitialFlagOffset] != 0;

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

        foreach (MemberProgress member in progress.Members.Values)
        {
            foreach ((int historyType, HistoryProgress[] entries) in member.Memory.History)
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

        for (var index = 0; index < classDetails.Clubs.Count; index++)
        {
            int offset = ClubsOffset + index * ClubRecordBytes;
            Club club = classDetails.Clubs[index];
            WriteText(header.AsSpan(offset, ClubNameBytes), club.Name);
            header[offset + ClubNameBytes] = (byte)club.Category;
        }

        header[HeaderInitialFlagOffset] = 1;

        return header;
    }

    private static void UpdateHeader(Span<byte> header, ClassData classDetails, long playtimeMs, int version)
    {
        if (version == CurrentVersion && classDetails.Progress is { } progress && header[HeaderInitialFlagOffset] != 0 != progress.InitialDay)
            header[HeaderInitialFlagOffset] = progress.InitialDay ? (byte)1 : (byte)0;

        int boys = classDetails.Roster.Values.Count(static member => member.Gender == 0);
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
        NativeMemberState? original = retained.GetValueOrDefault(seat);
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

        return new NativeMemberState(classDetails.Roster[seat].CharacterId, InitialMood(), relationships, InitialStatus(version), layout, opinions, lovers);
    }

    private static byte[] InitialMood()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(InitialMoodCount);

        for (var index = 0; index < InitialMoodCount; index++)
            writer.Write(index);

        writer.Write(InitialMoodAxes);

        for (var index = 0; index < InitialMoodAxes; index++)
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

        for (var axis = 0; axis < RelationshipAxisCount; axis++)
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

        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number is >= 1 and <= ClassData.MaximumClassNumber ? number : throw new InvalidDataException("Invalid class year or number.");
    }

    internal static InvalidClassHeaderName? ValidateHeaderNames(ClassData classDetails)
    {
        if (!FitsHeaderText(classDetails.University, UniversityNameBytes))
            return new InvalidClassHeaderName(ClassHeaderNameField.University, classDetails.University);

        foreach (Club club in classDetails.Clubs)
        {
            if (!FitsHeaderText(club.Name, ClubNameBytes))
                return new InvalidClassHeaderName(ClassHeaderNameField.Club, club.Name);
        }

        return null;
    }

    private static bool FitsHeaderText(string fieldText, int fieldBytes) => HeaderTextBytes(fieldText) < fieldBytes;

    internal static int? HeaderTextBytes(string fieldText)
    {
        try
        {
            return fieldText.Contains('\0') ? null : ShiftJis.GetByteCount(fieldText);
        }
        catch (EncoderFallbackException)
        {
            return null;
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
        public int Position { get; private set; }
        public int Remaining => _bytes.Length - Position;

        public ReadOnlySpan<byte> Take(int byteCount)
        {
            if (byteCount < 0 || byteCount > Remaining)
                throw new InvalidDataException("Truncated class save.");

            ReadOnlySpan<byte> field = _bytes.Slice(Position, byteCount);
            Position += byteCount;

            return field;
        }

        public byte[] Slice(int start) => _bytes[start..Position].ToArray();

        public byte Byte() => Take(1)[0];

        public int Int32() => BinaryPrimitives.ReadInt32LittleEndian(Take(sizeof(int)));

        public ushort UInt16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(sizeof(ushort)));

        public int Seat() => Count(Seats - 1);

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