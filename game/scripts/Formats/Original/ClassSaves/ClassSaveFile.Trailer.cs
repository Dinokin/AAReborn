using AAReborn.Characters;
using AAReborn.Formats.Reborn;
using AAReborn.Formats.Reborn.Campus;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;

namespace AAReborn.Formats.Original.ClassSaves;

internal static partial class ClassSaveFile
{
    private const byte MorningBedroom = 0;
    private static ReadOnlySpan<byte> ResumeTag => "arSv"u8;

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
}