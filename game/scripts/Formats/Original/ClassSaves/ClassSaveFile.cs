using System.Buffers.Binary;
using AAReborn.Characters;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Reborn.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Storage.Saves;

namespace AAReborn.Formats.Original.ClassSaves;

internal sealed record NativeClassState(byte[] Header, Dictionary<int, NativeMemberState> Members, byte[] Removed, int[] FreeSeats, int PlayerSeat);

internal static partial class ClassSaveFile
{
    internal const int LegacyVersion = 100;
    internal const int CurrentVersion = 101;
    internal const int Seats = 25;
    private const int GuidBytes = 16;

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