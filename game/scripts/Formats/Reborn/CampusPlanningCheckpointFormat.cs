using System.IO.Compression;
using AAReborn.Formats.Original.ClassSaves;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using static AAReborn.Formats.Reborn.CampusSnapshotFormat;

namespace AAReborn.Formats.Reborn;

internal static class CampusPlanningCheckpointFormat
{
    private const int MaximumClassBytes = 64 * 1024 * 1024;
    private const int MaximumWorkerSteps = 256 * 5;
    private const int MaximumDraws = 256 * 10;
    private const int MaximumActions = 256;
    private const int MaximumTopics = MaximumActions * ClassData.SeatCount;
    private const int HistoryKinds = 256;
    private const int RelationshipAxes = 4;
    private const int GuidBytes = 16;
    private const int MaximumRoll = 32767;

    internal static void Write(BinaryWriter writer, NpcPlanner.PlanningCheckpoint planning)
    {
        WriteCandidate(writer, planning.Input.Actor);
        writer.Write((int)planning.Input.Period);
        WriteList(writer, planning.Input.Candidates, WriteCandidate);
        WriteOptional(writer, planning.Input.Subjects, WriteCandidates);
        WriteWorld(writer, planning.World);
        writer.Write(planning.Preferences.AutoPlayer);
        writer.Write(NpcPlanner.PackPlanningFlags(planning.Preferences));
        writer.Write(planning.Progress.ScoreSteps);
        WriteList(writer, planning.Progress.Draws, WriteInt);
        WriteNullable(writer, planning.Progress.InitialRetry, static (output, retry) => output.Write(retry));
        WriteEligibility(writer, planning.Progress.Eligibility);
    }

    internal static NpcPlanner.PlanningCheckpoint Read(BinaryReader reader)
    {
        var input = new NpcPlanner.PlanningInputsCheckpoint(ReadCandidate(reader), ReadEnum<CampusPeriod>(reader), ReadCandidates(reader), ReadOptional(reader, ReadCandidates));
        var world = ReadWorld(reader);
        var preferences = NpcPlanner.UnpackPlanningFlags(reader.ReadBoolean(), reader.ReadUInt16());
        var progress = new NpcPlanner.PlanningProgress(ReadCount(reader, MaximumWorkerSteps), ReadList(reader, ReadRoll, MaximumDraws), ReadNullable(reader, ReadByte), ReadEligibility(reader));
        if (!world.Details.Roster.ContainsKey(input.Actor.Seat) || !input.Candidates.All(IsInRoster) || input.Subjects?.All(IsInRoster) == false)
            throw new InvalidDataException("The pending NPC plan references a missing frozen actor.");

        if (progress.ScoreSteps == 0 || progress.Draws.Length == 0)
            throw new InvalidDataException("Invalid pending NPC planning phase.");

        return new(input, world, preferences, progress);

        bool IsInRoster(NpcCandidate candidate)
        {
            return world.Details.Roster.ContainsKey(candidate.Seat);
        }
    }

    private static void WriteWorld(BinaryWriter writer, CampusPlanningSocialCheckpoint world)
    {
        WriteFrozenClass(writer, world.Details);
        WriteSocial(writer, world.Social);
        WriteOptional(writer, world.SchoolDay, CampusWorldCheckpointFormat.WriteSchoolDay);
        writer.Write(world.Preferences.AutoPlayer);
        WriteNullable(writer, world.Preferences.PregnancyChance, WriteInt);
        WriteMap(writer, world.Activities, WriteActivity);
        WriteMap(writer, world.ActorBaselines, WriteActorBaseline);
        WriteList(writer, world.StatusLinks.Events, WriteHistoryLink);
        WriteList(writer, world.StatusLinks.Meetings, WriteInt);
    }

    private static CampusPlanningSocialCheckpoint ReadWorld(BinaryReader reader)
    {
        var world = new CampusPlanningSocialCheckpoint(ReadFrozenClass(reader), ReadSocial(reader), ReadOptional(reader, CampusWorldCheckpointFormat.ReadSchoolDay), new(reader.ReadBoolean(), ReadNullable(reader, ReadInt)))
        {
            Activities = ReadMap(reader, ReadActivity),
            ActorBaselines = ReadMap(reader, ReadActorBaseline),
            StatusLinks = new(ReadList(reader, ReadHistoryLink), ReadList(reader, ReadSeat, ClassData.SeatCount))
        };

        if (world.Activities.Count != world.Details.Roster.Count || world.ActorBaselines.Count != world.Details.Roster.Count ||
            world.Activities.Keys.Any(MissingActor) || world.ActorBaselines.Keys.Any(MissingActor))
            throw new InvalidDataException("The pending NPC planner state does not match its frozen roster.");

        if (!world.Social.MatchesHistory(world.Details.Progress!))
            throw new InvalidDataException("A pending NPC history value references a missing event.");

        return world;

        bool MissingActor(int seat)
        {
            return !world.Details.Roster.ContainsKey(seat);
        }
    }

    private static void WriteFrozenClass(BinaryWriter writer, ClassData details)
    {
        byte[] native = ClassSaveFile.Write(details, 0);
        if (native.Length > MaximumClassBytes)
            throw new InvalidDataException("The pending NPC planner state is too large to save.");

        using var output = new MemoryStream();
        using (var compression = new BrotliStream(output, CompressionLevel.Fastest, leaveOpen: true))
            compression.Write(native);

        writer.Write(native.Length);
        writer.Write((int)output.Length);
        writer.Write(output.GetBuffer(), 0, (int)output.Length);
        foreach (var member in details.Roster.Values)
            writer.Write(member.CharacterId.ToByteArray());
    }

    private static ClassData ReadFrozenClass(BinaryReader reader)
    {
        int nativeBytes = ReadCount(reader, MaximumClassBytes);
        int packedBytes = ReadCount(reader, MaximumClassBytes);
        var native = new byte[nativeBytes];
        using var input = new MemoryStream(reader.ReadBytes(packedBytes), writable: false);
        using var compression = new BrotliStream(input, CompressionMode.Decompress);
        compression.ReadExactly(native);
        if (compression.ReadByte() != -1)
            throw new InvalidDataException("The pending NPC class length does not match the saved data.");

        var frozen = ClassSaveFile.ReadPlanningClass(native);
        if (frozen.Roster.Count == 0)
            throw new InvalidDataException("The pending NPC planner has an empty frozen roster.");

        var identities = new Dictionary<Guid, Guid>(frozen.Roster.Count);
        var roster = new Dictionary<int, AAReborn.Characters.RosterMember>(frozen.Roster.Count);
        foreach (var (seat, member) in frozen.Roster)
        {
            var identity = new Guid(reader.ReadBytes(GuidBytes));
            identities.Add(member.CharacterId, identity);
            roster.Add(seat, member with { CharacterId = identity });
        }

        var loaded = frozen.Progress!;
        var actors = new Dictionary<Guid, MemberProgress>(loaded.Members.Count);
        foreach (var (identity, member) in loaded.Members)
        {
            actors.Add(identities[identity], member with
            {
                Relationships = Remap(member.Relationships),
                Opinions = Remap(member.Opinions),
                Lovers = Remap(member.Lovers)
            });
        }

        return frozen with
        {
            Roster = roster,
            SelectedPlayer = new(frozen.PlayerSeat, roster[frozen.PlayerSeat].CharacterId),
            NativeState = null,
            Progress = new(loaded.InitialDay, loaded.NewcomerSeats, actors, roster.ToDictionary(entry => entry.Key, entry => entry.Value.CharacterId))
        };

        Dictionary<Guid, T> Remap<T>(Dictionary<Guid, T> source)
        {
            var mapped = new Dictionary<Guid, T>(source.Count);
            foreach (var (identity, payload) in source)
                mapped.Add(identities[identity], payload);

            return mapped;
        }
    }

    private static void WriteCandidate(BinaryWriter writer, NpcCandidate candidate)
    {
        writer.Write(candidate.Seat);
        writer.Write(candidate.Room);
        writer.Write(candidate.RequiresContactPursuit);
    }

    private static NpcCandidate ReadCandidate(BinaryReader reader)
    {
        return new(ReadSeat(reader), ReadRoom(reader)) { RequiresContactPursuit = reader.ReadBoolean() };
    }

    private static void WriteCandidates(BinaryWriter writer, NpcCandidate[] candidates)
    {
        WriteList(writer, candidates, WriteCandidate);
    }

    private static NpcCandidate[] ReadCandidates(BinaryReader reader)
    {
        return ReadList(reader, ReadCandidate, ClassData.SeatCount);
    }

    private static void WriteEligibility(BinaryWriter writer, NpcPlanner.Eligibility eligibility)
    {
        writer.Write(eligibility.ActorHasSkirt);
        WriteList(writer, eligibility.Actions, WriteInt);
        WriteMap(writer, eligibility.Targets, WriteMask);
        writer.Write(eligibility.Topics.Count);
        foreach (var (choice, mask) in eligibility.Topics)
        {
            writer.Write(choice.Action);
            writer.Write(choice.Recipient);
            writer.Write(mask);
        }
    }

    private static NpcPlanner.Eligibility ReadEligibility(BinaryReader reader)
    {
        var eligibility = new NpcPlanner.Eligibility(reader.ReadBoolean());
        eligibility.Actions.UnionWith(ReadList(reader, ReadInt, MaximumActions));
        foreach (var (action, targets) in ReadMap(reader, ReadMask, MaximumActions))
            eligibility.Targets.Add(action, targets);

        int topics = ReadCount(reader, MaximumTopics);
        for (int index = 0; index < topics; index++)
            eligibility.Topics.Add((reader.ReadInt32(), ReadSeat(reader)), ReadMask(reader));

        return eligibility;
    }

    internal static void WriteActorBaseline(BinaryWriter writer, CampusPlanningActorBaseline actor)
    {
        writer.Write(actor.HasSavedSocialState);
        WriteList(writer, actor.ClearedContacts, WriteInt);
        WriteList(writer, actor.ChangedOpinions, WriteInt);
        WriteMap(writer, actor.SavedRelationships, WriteRelationship);
        WriteList(writer, actor.LoadedOpinionSeats, WriteInt);
    }

    internal static CampusPlanningActorBaseline ReadActorBaseline(BinaryReader reader)
    {
        return new(reader.ReadBoolean(), ReadList(reader, ReadSeat, ClassData.SeatCount), ReadList(reader, ReadSeat, ClassData.SeatCount), ReadMap(reader, ReadRelationship))
        {
            LoadedOpinionSeats = ReadList(reader, ReadSeat, ClassData.SeatCount)
        };
    }

    private static void WriteRelationship(BinaryWriter writer, RelationProgress relationship)
    {
        WriteList(writer, relationship.PendingPoints, WriteInt);
        WriteList(writer, relationship.Tokens, WriteInt);
        WriteList(writer, relationship.Counts, WriteInt);
        WriteList(writer, relationship.Levels, WriteInt);
        WriteList(writer, relationship.TiedAxes, WriteInt);
        writer.Write(relationship.MaxCount);
    }

    private static RelationProgress ReadRelationship(BinaryReader reader)
    {
        return new(ReadList(reader, ReadInt, RelationshipAxes), ReadList(reader, ReadInt), ReadList(reader, ReadInt, RelationshipAxes), ReadList(reader, ReadInt, RelationshipAxes))
        {
            TiedAxes = ReadList(reader, ReadInt, RelationshipAxes),
            MaxCount = reader.ReadInt32()
        };
    }

    private static void WriteHistoryLink(BinaryWriter writer, CampusPlanningHistoryLink link)
    {
        writer.Write(link.Kind);
        writer.Write(link.FrozenIndex);
        writer.Write(link.LiveIndex);
    }

    private static CampusPlanningHistoryLink ReadHistoryLink(BinaryReader reader)
    {
        return new(ReadCount(reader, HistoryKinds - 1), ReadCount(reader), ReadCount(reader));
    }

    private static void WriteActivity(BinaryWriter writer, CampusAiActivity activity)
    {
        writer.Write(activity.AiState);
        writer.Write(activity.ActionId);
        WriteNullable(writer, activity.PartnerSeat, WriteInt);
        WriteNullable(writer, activity.ControllerTargetSeat, WriteInt);
        WriteNullable(writer, activity.GestureId, WriteInt);
        writer.Write(activity.LinkedPartnerSeat);
        writer.Write(activity.ForcedEncounterAggressor);
        writer.Write(activity.ForcedEncounterRecipient);
        writer.Write(activity.IsEncounterActive);
        WriteNullable(writer, activity.StalkFromAfarTargetSeat, WriteInt);
        WriteNullable(writer, activity.CanBeContacted, WriteBool);
        writer.Write(activity.PreserveActivity);
        writer.Write(activity.InteractionLocked);
        writer.Write(activity.HasGroupEncounterPairContext);
        writer.Write((int)activity.ObservationMode);
        writer.Write(activity.HasEncounterContinuation);
        writer.Write(activity.ContinuationWinnerSeat);
        writer.Write(activity.ContinuationOtherSeat);
        WriteNullable(writer, activity.RoomId, WriteInt);
        writer.Write(activity.IsLunchWithdrawn);
        writer.Write(activity.ObservationPoseActive);
        writer.Write((int)activity.IdlePosePhase);
        writer.Write(activity.Startled);
        writer.Write(activity.IsReturningFromPromisedDate);
        writer.Write(activity.PromisedDateOutcome);
    }

    private static CampusAiActivity ReadActivity(BinaryReader reader)
    {
        return new()
        {
            AiState = reader.ReadInt32(),
            ActionId = reader.ReadInt32(),
            PartnerSeat = ReadNullable(reader, ReadSeat),
            ControllerTargetSeat = ReadNullable(reader, ReadSeat),
            GestureId = ReadNullable(reader, ReadInt),
            LinkedPartnerSeat = reader.ReadInt32(),
            ForcedEncounterAggressor = reader.ReadBoolean(),
            ForcedEncounterRecipient = reader.ReadBoolean(),
            IsEncounterActive = reader.ReadBoolean(),
            StalkFromAfarTargetSeat = ReadNullable(reader, ReadSeat),
            CanBeContacted = ReadNullable(reader, ReadBool),
            PreserveActivity = reader.ReadBoolean(),
            InteractionLocked = reader.ReadBoolean(),
            HasGroupEncounterPairContext = reader.ReadBoolean(),
            ObservationMode = ReadEnum<CampusObservationMode>(reader),
            HasEncounterContinuation = reader.ReadBoolean(),
            ContinuationWinnerSeat = reader.ReadInt32(),
            ContinuationOtherSeat = reader.ReadInt32(),
            RoomId = ReadNullable(reader, ReadInt),
            IsLunchWithdrawn = reader.ReadBoolean(),
            ObservationPoseActive = reader.ReadBoolean(),
            IdlePosePhase = ReadEnum<IdleGreetingPhase>(reader),
            Startled = reader.ReadBoolean(),
            IsReturningFromPromisedDate = reader.ReadBoolean(),
            PromisedDateOutcome = reader.ReadInt32()
        };
    }

    private static int ReadRoll(BinaryReader reader)
    {
        return ReadCount(reader, MaximumRoll);
    }

    private static byte ReadByte(BinaryReader reader)
    {
        return reader.ReadByte();
    }

    private static void WriteBool(BinaryWriter writer, bool enabled)
    {
        writer.Write(enabled);
    }

    private static bool ReadBool(BinaryReader reader)
    {
        return reader.ReadBoolean();
    }

    private static void WriteMask(BinaryWriter writer, uint seats)
    {
        writer.Write(seats);
    }

    private static uint ReadMask(BinaryReader reader)
    {
        uint seats = reader.ReadUInt32();
        if ((seats >> ClassData.SeatCount) != 0)
            throw new InvalidDataException("The NPC plan has a seat outside the roster range.");

        return seats;
    }
}
