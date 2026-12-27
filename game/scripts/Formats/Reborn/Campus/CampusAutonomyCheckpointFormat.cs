using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Activities;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using Godot;
using static AAReborn.Formats.Reborn.Campus.CampusSnapshotFormat;

namespace AAReborn.Formats.Reborn.Campus;

internal static class CampusAutonomyCheckpointFormat
{
    private const int MaximumRoutines = ClassData.SeatCount * 3;
    private const int MaximumReactionEntries = ClassData.SeatCount * ClassData.SeatCount;

    internal static void Write(BinaryWriter writer, CampusAutonomyCheckpoint checkpoint)
    {
        writer.Write(checkpoint.Clock);
        WriteNullable(writer, checkpoint.Period, WriteCampusPeriod);
        writer.Write(checkpoint.MovementScale);
        writer.Write(checkpoint.AutoPlayerActive);
        writer.Write(checkpoint.SpecialAttackPending);
        WriteNullable(writer, checkpoint.WithdrawalPeriod, WriteCampusPeriod);
        WriteNullable(writer, checkpoint.DoorFollower, WriteInt);
        WriteOptional(writer, checkpoint.DoorTrip, WriteDoorTrip);
        WriteOptional(writer, checkpoint.PromisedDate, WritePromisedDate);
        WriteList(writer, checkpoint.Gatherings, WriteGathering);
        WriteList(writer, checkpoint.Routines, WriteRoutine);
        WriteList(writer, checkpoint.PublicContacts, WritePublicContact);
        WriteList(writer, checkpoint.EncounterApproaches, WriteGroupApproach);
        WriteMap(writer, checkpoint.Ready, WriteDouble);
        WriteMap(writer, checkpoint.IdleSecondaryMilliseconds, WriteInt);
        WriteMap(writer, checkpoint.IdleGreetingPoses, WriteIdleGreetingPose);
        WriteMap(writer, checkpoint.SkipClassPoses, WritePose);
        WriteSeats(writer, checkpoint.LunchWithdrawn);
        WriteSeats(writer, checkpoint.ManualInteractionSeats);
        WriteMap(writer, checkpoint.CommandDeferrals, WriteByte);
        WriteMap(writer, checkpoint.SpecialDoorPartners, WriteInt);
        WriteSeats(writer, checkpoint.GreetingStartled);
        WriteSeats(writer, checkpoint.PublicContactIdle);
        WriteMap(writer, checkpoint.EncounterRoleFlags, WriteEncounterRoles);
        WriteMap(writer, checkpoint.EncounterContinuations, WriteEncounterContinuation);
        WriteSeats(writer, checkpoint.EncounterReactionActors);
        WriteMap(writer, checkpoint.EncounterObservationTime, WriteDouble);
        WriteMap(writer, checkpoint.EncounterParticipantElapsed, WriteDouble);
        WriteMap(writer, checkpoint.PerceivedSeats, WriteSeats);
        WriteSeats(writer, checkpoint.PlanningOrder);
        WriteOptional(writer, checkpoint.Planning, CampusPlanningCheckpointFormat.Write);
        WriteMap(writer, checkpoint.PlannerRetries, WriteByte);
        WriteList(writer, checkpoint.Reactions.Cooldowns, WriteReactionCooldown);
        WriteList(writer, checkpoint.Reactions.Memories, WriteReactionMemory);
    }

    internal static CampusAutonomyCheckpoint Read(BinaryReader reader)
    {
        var checkpoint = new CampusAutonomyCheckpoint
        {
            Clock = ReadTime(reader),
            Period = ReadNullable(reader, ReadEnum<CampusPeriod>),
            MovementScale = ReadFloat(reader),
            AutoPlayerActive = reader.ReadBoolean(),
            SpecialAttackPending = reader.ReadBoolean(),
            WithdrawalPeriod = ReadNullable(reader, ReadEnum<CampusPeriod>),
            DoorFollower = ReadNullable(reader, ReadSeat),
            DoorTrip = ReadOptional(reader, ReadDoorTrip),
            PromisedDate = ReadOptional(reader, ReadPromisedDate),
            Gatherings = ReadList(reader, ReadGathering, ClassData.SeatCount),
            Routines = ReadList(reader, ReadRoutine, MaximumRoutines),
            PublicContacts = ReadList(reader, ReadPublicContact, ClassData.SeatCount),
            EncounterApproaches = ReadList(reader, ReadGroupApproach, ClassData.SeatCount),
            Ready = ReadMap(reader, ReadTime),
            IdleSecondaryMilliseconds = ReadMap(reader, ReadInt),
            IdleGreetingPoses = ReadMap(reader, ReadIdleGreetingPose),
            SkipClassPoses = ReadMap(reader, ReadPose),
            LunchWithdrawn = ReadSeats(reader),
            ManualInteractionSeats = ReadSeats(reader),
            CommandDeferrals = ReadMap(reader, static input => input.ReadByte()),
            SpecialDoorPartners = ReadMap(reader, ReadSeat),
            GreetingStartled = ReadSeats(reader),
            PublicContactIdle = ReadSeats(reader),
            EncounterRoleFlags = ReadMap(reader, ReadEncounterRoles),
            EncounterContinuations = ReadMap(reader, ReadEncounterContinuation),
            EncounterReactionActors = ReadSeats(reader),
            EncounterObservationTime = ReadMap(reader, ReadTime),
            EncounterParticipantElapsed = ReadMap(reader, ReadTime),
            PerceivedSeats = ReadMap(reader, ReadSeats),
            PlanningOrder = ReadSeats(reader),
            Planning = ReadOptional(reader, CampusPlanningCheckpointFormat.Read),
            PlannerRetries = ReadMap(reader, static input => input.ReadByte()),
            Reactions = new NpcReactionCheckpoint(ReadList(reader, ReadReactionCooldown, MaximumReactionEntries), ReadList(reader, ReadReactionMemory, MaximumReactionEntries))
        };

        ValidateReferences(checkpoint);

        return checkpoint;
    }

    internal static void ValidateRoster(CampusAutonomyCheckpoint checkpoint, IReadOnlySet<int> seats)
    {
        foreach (CampusRoutineCheckpoint routine in checkpoint.Routines)
        {
            if (!seats.Contains(routine.Seat) || (routine.Plan.TargetSeat is { } target && !seats.Contains(target)) || (routine.Plan.AboutSeat is { } subject && !seats.Contains(subject)))
                throw new InvalidDataException("An autonomy routine references an actor outside the class roster.");
        }

        foreach (CampusGatheringCheckpoint gathering in checkpoint.Gatherings)
        {
            if (!seats.Contains(gathering.Initiator) || !gathering.Invitees.All(seats.Contains))
                throw new InvalidDataException("An autonomy gathering references an actor outside the class roster.");

            if (gathering.Group is { } group)
                ValidateGroup(group);

            if (gathering.EncounterGroup is { } encounter)
            {
                if (encounter.UpdatedTask is { } updated)
                    ValidateGroup(updated);

                foreach (CampusEncounterRequest request in encounter.Encounters)
                    ValidateRequest(request);
            }
        }

        foreach (CampusGroupApproachCheckpoint approach in checkpoint.EncounterApproaches)
            ValidateRequest(approach.Request);

        foreach (CampusPublicContactCheckpoint contact in checkpoint.PublicContacts)
        {
            if (!seats.Contains(contact.Recipient))
                throw new InvalidDataException("An autonomy contact references an actor outside the class roster.");
        }

        if (!checkpoint.PlanningOrder.All(seats.Contains))
            throw new InvalidDataException("The NPC planning order references an actor outside the class roster.");

        void ValidateGroup(CampusGroupTask group)
        {
            if (!seats.Contains(group.Initiator) || !group.Participants.All(seats.Contains))
                throw new InvalidDataException("An autonomy group task references an actor outside the class roster.");

            foreach (CampusEncounterRequest request in group.Encounters)
                ValidateRequest(request);
        }

        void ValidateRequest(CampusEncounterRequest request)
        {
            if (!seats.Contains(request.InitiatorSeat) || !seats.Contains(request.RecipientSeat))
                throw new InvalidDataException("An autonomy encounter request references an actor outside the class roster.");
        }
    }

    internal static bool MatchesPlanningHistory(CampusAutonomyCheckpoint checkpoint, ClassProgress liveProgress, CampusSocialCheckpoint liveSocial) => checkpoint.Planning is not { } planning || planning.World.MatchesStatusLinks(planning.Input.Actor.Seat, liveProgress, liveSocial);

    private static void WritePlan(BinaryWriter writer, NpcPlan plan)
    {
        writer.Write(plan.Action);
        WriteNullable(writer, plan.TargetSeat, WriteInt);
        writer.Write(plan.Room);
        WriteNullable(writer, plan.AboutSeat, WriteInt);
        WriteNullable(writer, plan.OrdinaryGroup, WriteInt);
        WriteNullable(writer, plan.OrderRoom, WriteInt);
        WriteNullable(writer, plan.DisplacedCommand, WriteCommand);
    }

    private static NpcPlan ReadPlan(BinaryReader reader) => new(reader.ReadInt32(), ReadNullable(reader, ReadInt), reader.ReadInt32(), ReadNullable(reader, ReadInt))
    {
        OrdinaryGroup = ReadNullable(reader, ReadInt),
        OrderRoom = ReadNullable(reader, ReadInt),
        DisplacedCommand = ReadNullable(reader, ReadCommand)
    };

    private static void WriteCommand(BinaryWriter writer, CampusDeferredCommand command)
    {
        writer.Write(command.Action);
        WriteNullable(writer, command.AboutSeat, WriteInt);
        writer.Write(command.Group);
    }

    private static CampusDeferredCommand ReadCommand(BinaryReader reader) => new(reader.ReadInt32(), ReadNullable(reader, ReadInt), reader.ReadInt32());

    private static void WriteGroup(BinaryWriter writer, CampusGroupTask group)
    {
        writer.Write(group.ActionId);
        writer.Write(group.Initiator);
        writer.Write(group.DestinationRoom);
        WriteList(writer, group.Participants, WriteInt);
        writer.Write(group.Deadline);
        WriteNullable(writer, group.SubjectSeat, WriteInt);
        WriteList(writer, group.Encounters, WriteEncounter);
        writer.Write(group.PlayerResponded);
    }

    private static CampusGroupTask ReadGroup(BinaryReader reader)
    {
        int action = reader.ReadInt32();
        int initiator = ReadSeat(reader);
        int destination = ReadRoom(reader);
        int[] participants = ReadList(reader, ReadSeat, ClassData.SeatCount);
        double deadline = reader.ReadDouble();

        if (!double.IsFinite(deadline) || deadline < 0)
            throw new InvalidDataException("Invalid saved group deadline.");

        return new CampusGroupTask(action, initiator, destination, participants, deadline)
        {
            SubjectSeat = ReadNullable(reader, ReadSeat),
            Encounters = ReadList(reader, ReadEncounter, ClassData.SeatCount),
            PlayerResponded = reader.ReadBoolean()
        };
    }

    private static void WriteRoutine(BinaryWriter writer, CampusRoutineCheckpoint routine)
    {
        writer.Write(routine.Seat);
        WritePlan(writer, routine.Plan);
        writer.Write(routine.Running);
        writer.Write(routine.Active);
        WriteNullable(writer, routine.GatheringIndex, WriteInt);
        WriteOptional(writer, routine.OrdinaryLink, WriteOrdinaryLink);
        WriteOptional(writer, routine.GroupProposalTurn, WriteTurn);
        writer.Write(routine.AnimationRate);
        writer.Write(routine.MotionAdvanced);
        writer.Write(routine.MotionPending);
        writer.Write(routine.SummonsEndsMovement);
        WriteNullable(writer, routine.ContactTarget, WriteInt);
        WriteList(writer, routine.Points, WriteVector);
        writer.Write(routine.MotionActionId);
        writer.Write((int)routine.Stage);
        writer.Write(routine.NextRoom);
        WriteOptional(writer, routine.ExitFrame, static (output, frame) => output.Write(frame));
        writer.Write(routine.Until);
        writer.Write(routine.LocalDeadline);
        writer.Write(routine.ApproachFollowMilliseconds);
        writer.Write(routine.ApproachWaitMilliseconds);
        writer.Write(routine.PublicPursuitInitialized);
        writer.Write(routine.PublicPursuitLimitMilliseconds);
        writer.Write(routine.PublicPursuitElapsedMilliseconds);
        writer.Write(routine.ObservingFight);
        writer.Write(routine.PublicReactionEscape);
        writer.Write(routine.RoomReaction);
        writer.Write(routine.Accepted);
        WriteOptional(writer, routine.EncounterOutcome, WriteOutcome);
        writer.Write(routine.TravelOnly);
        writer.Write(routine.AutomaticPartingDeparture);
        writer.Write(routine.FollowingPlayer);
        writer.Write(routine.LastFollowerRoom);
        writer.Write(routine.FollowElapsed);
        WriteOptional(writer, routine.FightObservation, WriteFightObservation);
        WriteNullable(writer, routine.RecoveryUntil, WriteDouble);
    }

    private static CampusRoutineCheckpoint ReadRoutine(BinaryReader reader)
    {
        return new CampusRoutineCheckpoint(ReadSeat(reader), ReadPlan(reader), reader.ReadBoolean())
        {
            Active = reader.ReadBoolean(),
            GatheringIndex = ReadNullable(reader, ReadInt),
            OrdinaryLink = ReadOptional(reader, ReadOrdinaryLink),
            GroupProposalTurn = ReadOptional(reader, ReadTurn),
            AnimationRate = ReadFloat(reader),
            MotionAdvanced = reader.ReadBoolean(),
            MotionPending = reader.ReadBoolean(),
            SummonsEndsMovement = reader.ReadBoolean(),
            ContactTarget = ReadNullable(reader, ReadSeat),
            Points = ReadList(reader, ReadVector),
            MotionActionId = reader.ReadInt32(),
            Stage = ReadEnum<CampusAutonomy.RoutineStage>(reader),
            NextRoom = reader.ReadInt32(),
            ExitFrame = ReadOptional(reader, static input => input.ReadString()),
            Until = ReadTime(reader),
            LocalDeadline = ReadTime(reader),
            ApproachFollowMilliseconds = reader.ReadInt32(),
            ApproachWaitMilliseconds = reader.ReadInt32(),
            PublicPursuitInitialized = reader.ReadBoolean(),
            PublicPursuitLimitMilliseconds = reader.ReadInt32(),
            PublicPursuitElapsedMilliseconds = ReadTime(reader),
            ObservingFight = reader.ReadBoolean(),
            PublicReactionEscape = reader.ReadBoolean(),
            RoomReaction = reader.ReadBoolean(),
            Accepted = reader.ReadBoolean(),
            EncounterOutcome = ReadOptional(reader, ReadOutcome),
            TravelOnly = reader.ReadBoolean(),
            AutomaticPartingDeparture = reader.ReadBoolean(),
            FollowingPlayer = reader.ReadBoolean(),
            LastFollowerRoom = reader.ReadInt32(),
            FollowElapsed = ReadTime(reader),
            FightObservation = ReadOptional(reader, ReadFightObservation),
            RecoveryUntil = ReadNullable(reader, ReadTime)
        };
    }

    private static void WriteGathering(BinaryWriter writer, CampusGatheringCheckpoint gathering)
    {
        writer.Write(gathering.ActionId);
        writer.Write(gathering.Initiator);
        writer.Write(gathering.DestinationRoom);
        WriteSeats(writer, gathering.Invitees);
        WriteOptional(writer, gathering.Group, WriteGroup);
        writer.Write(gathering.Failed);
        writer.Write(gathering.ManualPlayerFollowsInitiator);
        writer.Write(gathering.ManualSpecialDoorTrip);
        WriteNullable(writer, gathering.DeferredFollowCommand, WriteCommand);
        writer.Write(gathering.FollowRoomWalkStarted);
        writer.Write(gathering.WaitingForChoice);
        WriteNullable(writer, gathering.PlayerChoice, WriteInt);
        writer.Write(gathering.GroupSpeechUntil);
        writer.Write(gathering.GroupReplyStarted);
        writer.Write(gathering.WaitingToGather);
        writer.Write(gathering.GroupTravelComplete);
        writer.Write(gathering.WaitingForPlayerGroupProposal);
        WriteNullable(writer, gathering.PlayerGroupCallUntil, WriteDouble);
        WriteNullable(writer, gathering.GroupReplySeat, WriteInt);
        WriteNullable(writer, gathering.PlayerGroupTravelDeadline, WriteDouble);
        writer.Write(gathering.VisitUntil);
        WriteOptional(writer, gathering.VisitReturnPoses, WriteVisitPoses);
        WriteOptional(writer, gathering.EncounterGroup, WriteEncounterGathering);
        WriteOptional(writer, gathering.Outing, WriteOuting);
        WriteNullable(writer, gathering.GatherPhase, static (output, phase) => output.Write((int)phase));
    }

    private static CampusGatheringCheckpoint ReadGathering(BinaryReader reader) => new(reader.ReadInt32(), ReadSeat(reader), reader.ReadInt32(), ReadSeats(reader))
    {
        Group = ReadOptional(reader, ReadGroup),
        Failed = reader.ReadBoolean(),
        ManualPlayerFollowsInitiator = reader.ReadBoolean(),
        ManualSpecialDoorTrip = reader.ReadBoolean(),
        DeferredFollowCommand = ReadNullable(reader, ReadCommand),
        FollowRoomWalkStarted = reader.ReadBoolean(),
        WaitingForChoice = reader.ReadBoolean(),
        PlayerChoice = ReadNullable(reader, ReadInt),
        GroupSpeechUntil = ReadTime(reader),
        GroupReplyStarted = reader.ReadBoolean(),
        WaitingToGather = reader.ReadBoolean(),
        GroupTravelComplete = reader.ReadBoolean(),
        WaitingForPlayerGroupProposal = reader.ReadBoolean(),
        PlayerGroupCallUntil = ReadNullable(reader, ReadTime),
        GroupReplySeat = ReadNullable(reader, ReadSeat),
        PlayerGroupTravelDeadline = ReadNullable(reader, ReadTime),
        VisitUntil = ReadTime(reader),
        VisitReturnPoses = ReadOptional(reader, ReadVisitPoses),
        EncounterGroup = ReadOptional(reader, ReadEncounterGathering),
        Outing = ReadOptional(reader, ReadOuting),
        GatherPhase = ReadNullable(reader, ReadEnum<CampusAutonomy.NpcGatherPhase>)
    };

    private static void WriteOuting(BinaryWriter writer, CampusOutingCheckpoint outing)
    {
        writer.Write(outing.StartedAt);
        WriteSeats(writer, outing.StationLegs);
        writer.Write((int)outing.Phase);
        writer.Write(outing.ReadinessLatched);
        writer.Write(outing.HomeDeparted);
        writer.Write(outing.Until);
    }

    private static CampusOutingCheckpoint ReadOuting(BinaryReader reader) => new(ReadTime(reader), ReadSeats(reader), ReadEnum<CampusAutonomy.NpcOutingPhase>(reader))
    {
        ReadinessLatched = reader.ReadBoolean(),
        HomeDeparted = reader.ReadBoolean(),
        Until = ReadTime(reader)
    };

    private static void WriteEncounterGathering(BinaryWriter writer, CampusEncounterGatheringCheckpoint encounter)
    {
        writer.Write((int)encounter.Route);
        writer.Write((int)encounter.Phase);
        WriteList(writer, encounter.Encounters, WriteEncounter);
        WriteOptional(writer, encounter.UpdatedTask, WriteGroup);
        WriteNullable(writer, encounter.ReplySeat, WriteInt);
        WriteOptional(writer, encounter.LeaderTurn, WriteTurn);
        writer.Write(encounter.FacingUntil);
        writer.Write(encounter.Holding);
    }

    private static CampusEncounterGatheringCheckpoint ReadEncounterGathering(BinaryReader reader) => new(ReadEnum<CampusAutonomy.EncounterGroupRoute>(reader), ReadEnum<CampusAutonomy.EncounterGroupPhase>(reader), ReadList(reader, ReadEncounter, ClassData.SeatCount))
    {
        UpdatedTask = ReadOptional(reader, ReadGroup),
        ReplySeat = ReadNullable(reader, ReadSeat),
        LeaderTurn = ReadOptional(reader, ReadTurn),
        FacingUntil = ReadTime(reader),
        Holding = reader.ReadBoolean()
    };

    private static void WritePublicContact(BinaryWriter writer, CampusPublicContactCheckpoint contact)
    {
        writer.Write(contact.InitiatorRoutine);
        writer.Write(contact.Recipient);
        writer.Write(contact.RecipientPreviousActionId);
        writer.Write(contact.RecipientPreviousAiState);
        WriteNullable(writer, contact.PendingMover, WriteInt);
        writer.Write(contact.RecipientInitialized);
        writer.Write(contact.WaitMilliseconds);
        writer.Write(contact.TurnProgress);
        writer.Write(contact.TurnRate);
        WriteQuaternion(writer, contact.TurnFrom);
        WriteQuaternion(writer, contact.TurnTo);
    }

    private static CampusPublicContactCheckpoint ReadPublicContact(BinaryReader reader) => new(reader.ReadInt32(), ReadSeat(reader), reader.ReadInt32(), reader.ReadInt32())
    {
        PendingMover = ReadNullable(reader, ReadInt),
        RecipientInitialized = reader.ReadBoolean(),
        WaitMilliseconds = ReadTime(reader),
        TurnProgress = ReadFloat(reader),
        TurnRate = ReadFloat(reader),
        TurnFrom = ReadQuaternion(reader),
        TurnTo = ReadQuaternion(reader)
    };

    private static void WriteGroupApproach(BinaryWriter writer, CampusGroupApproachCheckpoint approach)
    {
        WriteEncounter(writer, approach.Request);
        writer.Write(approach.InitiatorRoutine);
        WriteNullable(writer, approach.RecipientRoutine, WriteInt);
        writer.Write(approach.PlayerMovementStarted);
    }

    private static CampusGroupApproachCheckpoint ReadGroupApproach(BinaryReader reader) => new(ReadEncounter(reader), reader.ReadInt32(), ReadNullable(reader, ReadInt), reader.ReadBoolean());

    private static void WriteOrdinaryLink(BinaryWriter writer, CampusAutonomy.OrdinaryLinkState link)
    {
        writer.Write(link.Task);
        writer.Write(link.ActualTask);
        writer.Write(link.Destination);
        WriteNullable(writer, link.ControllerTarget, WriteInt);
        writer.Write(link.Initialized);
        writer.Write(link.PendingInitialization);
        writer.Write(link.FacingMilliseconds);
        WriteOptional(writer, link.Turn, WriteTurn);
        WriteNullable(writer, link.EntryWaypoint, WriteVector);
    }

    private static CampusAutonomy.OrdinaryLinkState ReadOrdinaryLink(BinaryReader reader) => new()
    {
        Task = (int)ReadEnum<CampusAutonomy.OrdinaryLinkTask>(reader),
        ActualTask = (int)ReadEnum<CampusAutonomy.OrdinaryLinkTask>(reader),
        Destination = reader.ReadInt32(),
        ControllerTarget = ReadNullable(reader, ReadSeat),
        Initialized = reader.ReadBoolean(),
        PendingInitialization = reader.ReadBoolean(),
        FacingMilliseconds = ReadTime(reader),
        Turn = ReadOptional(reader, ReadTurn),
        EntryWaypoint = ReadNullable(reader, ReadVector)
    };

    private static void WriteTurn(BinaryWriter writer, CampusAutonomy.LookOnlyTurn turn)
    {
        WriteQuaternion(writer, turn.From);
        WriteQuaternion(writer, turn.To);
        writer.Write(turn.Rate);
        writer.Write(turn.Progress);
    }

    private static CampusAutonomy.LookOnlyTurn ReadTurn(BinaryReader reader) => new(ReadQuaternion(reader), ReadQuaternion(reader), ReadFloat(reader))
    {
        Progress = ReadFloat(reader)
    };

    private static void WriteFightObservation(BinaryWriter writer, CampusAutonomy.PublicFightObservation observation)
    {
        writer.Write(observation.LastClock);
        writer.Write(observation.ReactsToEncounter);
        writer.Write(observation.MovementLimitMs);
        writer.Write(observation.MovementElapsedMs);
        writer.Write(observation.WaitingElapsedMs);
        writer.Write(observation.Initialized);
        writer.Write(observation.MovementExpired);
        writer.Write(observation.ReactInitially);
        writer.Write(observation.PoseActive);
    }

    private static CampusAutonomy.PublicFightObservation ReadFightObservation(BinaryReader reader) => new(ReadTime(reader), reader.ReadBoolean())
    {
        MovementLimitMs = reader.ReadInt32(),
        MovementElapsedMs = ReadTime(reader),
        WaitingElapsedMs = ReadTime(reader),
        Initialized = reader.ReadBoolean(),
        MovementExpired = reader.ReadBoolean(),
        ReactInitially = reader.ReadBoolean(),
        PoseActive = reader.ReadBoolean()
    };

    private static void WriteIdleGreetingPose(BinaryWriter writer, CampusAutonomy.IdleGreetingPose pose)
    {
        writer.Write(pose.LastSuccessfulPoseRoom);
        writer.Write((int)pose.Phase);
        writer.Write(pose.Started);
        writer.Write(pose.Until);
        writer.Write(pose.ReactionMilliseconds);
    }

    private static CampusAutonomy.IdleGreetingPose ReadIdleGreetingPose(BinaryReader reader) => new()
    {
        LastSuccessfulPoseRoom = reader.ReadInt32(),
        Phase = ReadIdlePosePhase(reader),
        Started = ReadTime(reader),
        Until = ReadTime(reader),
        ReactionMilliseconds = ReadTime(reader)
    };

    private static void WriteDoorTrip(BinaryWriter writer, SpecialDoorTrip trip)
    {
        writer.Write(trip.Destination);
        writer.Write(trip.Follower);
        WriteOutcome(writer, trip.Outcome);
    }

    private static SpecialDoorTrip ReadDoorTrip(BinaryReader reader) => new(ReadRoom(reader), ReadSeat(reader), ReadOutcome(reader));

    private static void WritePromisedDate(BinaryWriter writer, CampusAutonomy.PromisedDateActivity date)
    {
        writer.Write(date.Companion);
        writer.Write(date.ActivityOutcomeTier);
        writer.Write(date.Returning);
    }

    private static CampusAutonomy.PromisedDateActivity ReadPromisedDate(BinaryReader reader) => new(ReadSeat(reader))
    {
        ActivityOutcomeTier = reader.ReadInt32(),
        Returning = reader.ReadBoolean()
    };

    private static void WriteEncounterRoles(BinaryWriter writer, CampusAutonomy.EncounterRoleFlags roles)
    {
        writer.Write(roles.Aggressor);
        writer.Write(roles.Reluctant);
    }

    private static CampusAutonomy.EncounterRoleFlags ReadEncounterRoles(BinaryReader reader) => new(reader.ReadBoolean(), reader.ReadBoolean());

    private static void WriteEncounterContinuation(BinaryWriter writer, CampusAutonomy.EncounterContinuation continuation)
    {
        writer.Write(continuation.WinnerSeat);
        writer.Write(continuation.OtherSeat);
    }

    private static CampusAutonomy.EncounterContinuation ReadEncounterContinuation(BinaryReader reader) => new(ReadSeat(reader), ReadSeat(reader));

    private static void WriteReactionCooldown(BinaryWriter writer, NpcReactionCooldown cooldown)
    {
        writer.Write(cooldown.Actor);
        writer.Write((int)cooldown.Category);
        writer.Write(cooldown.ElapsedMilliseconds);
    }

    private static NpcReactionCooldown ReadReactionCooldown(BinaryReader reader) => new(ReadSeat(reader), ReadEnum<NpcReactionCategory>(reader), ReadTime(reader));

    private static void WriteReactionMemory(BinaryWriter writer, NpcReactionMemory memory)
    {
        writer.Write(memory.Actor);
        writer.Write(memory.TargetSeat);
        writer.Write((int)memory.Category);
        WriteNullable(writer, memory.Partner, WriteInt);
    }

    private static NpcReactionMemory ReadReactionMemory(BinaryReader reader) => new(ReadSeat(reader), ReadSeat(reader), ReadEnum<NpcReactionCategory>(reader), ReadNullable(reader, ReadInt));

    private static void WriteVisitPoses(BinaryWriter writer, CampusAutonomy.TemporaryVisitPose[] poses)
    {
        WriteList(writer, poses, WriteVisitPose);
    }

    private static CampusAutonomy.TemporaryVisitPose[] ReadVisitPoses(BinaryReader reader) => ReadList(reader, ReadVisitPose, ClassData.SeatCount);

    private static void WriteVisitPose(BinaryWriter writer, CampusAutonomy.TemporaryVisitPose visit)
    {
        writer.Write(visit.Seat);
        WritePose(writer, visit.Pose);
    }

    private static CampusAutonomy.TemporaryVisitPose ReadVisitPose(BinaryReader reader) => new(ReadSeat(reader), ReadPose(reader));

    private static void WriteSeats(BinaryWriter writer, int[] seats)
    {
        WriteList(writer, seats, WriteInt);
    }

    private static int[] ReadSeats(BinaryReader reader) => ReadList(reader, ReadSeat, ClassData.SeatCount);

    private static void WriteQuaternion(BinaryWriter writer, Quaternion rotation)
    {
        writer.Write(rotation.X);
        writer.Write(rotation.Y);
        writer.Write(rotation.Z);
        writer.Write(rotation.W);
    }

    private static Quaternion ReadQuaternion(BinaryReader reader) => new(ReadFloat(reader), ReadFloat(reader), ReadFloat(reader), ReadFloat(reader));

    private static void WriteCampusPeriod(BinaryWriter writer, CampusPeriod period)
    {
        writer.Write((int)period);
    }

    private static void WriteDouble(BinaryWriter writer, double number)
    {
        writer.Write(number);
    }

    private static void WriteByte(BinaryWriter writer, byte number)
    {
        writer.Write(number);
    }

    private static double ReadTime(BinaryReader reader)
    {
        double elapsed = reader.ReadDouble();

        return double.IsFinite(elapsed) && elapsed >= 0 ? elapsed : throw new InvalidDataException("Invalid autonomy checkpoint time.");
    }

    private static float ReadFloat(BinaryReader reader)
    {
        float number = reader.ReadSingle();

        return float.IsFinite(number) ? number : throw new InvalidDataException("Invalid autonomy checkpoint scalar.");
    }

    private static void ValidateReferences(CampusAutonomyCheckpoint checkpoint)
    {
        if (checkpoint.PlanningOrder.Distinct().Count() != checkpoint.PlanningOrder.Length || (checkpoint.Planning is { } planning && (checkpoint.PlanningOrder.Length == 0 || checkpoint.PlanningOrder[0] != planning.Input.Actor.Seat)))
            throw new InvalidDataException("The pending NPC plan does not match its scheduling order.");

        int gatheringCount = checkpoint.Gatherings.Length;
        var activeSeats = new HashSet<int>();

        foreach (CampusRoutineCheckpoint routine in checkpoint.Routines)
        {
            if (routine.GatheringIndex is { } group && (uint)group >= gatheringCount)
                throw new InvalidDataException("An autonomy routine references a missing gathering.");

            if (routine.Active && !activeSeats.Add(routine.Seat))
                throw new InvalidDataException("More than one active autonomy routine for an actor.");
        }

        int routineCount = checkpoint.Routines.Length;
        var contactInitiators = new HashSet<int>();

        foreach (CampusPublicContactCheckpoint contact in checkpoint.PublicContacts)
        {
            if ((uint)contact.InitiatorRoutine >= routineCount || (contact.PendingMover is { } mover && (uint)mover >= routineCount) || !contactInitiators.Add(contact.InitiatorRoutine))
                throw new InvalidDataException("An autonomy contact references an invalid routine.");
        }

        var approachInitiators = new HashSet<int>();

        foreach (CampusGroupApproachCheckpoint approach in checkpoint.EncounterApproaches)
        {
            if ((uint)approach.InitiatorRoutine >= routineCount || (approach.RecipientRoutine is { } recipient && (uint)recipient >= routineCount))
                throw new InvalidDataException("An autonomy approach references a missing routine.");

            if (!approachInitiators.Add(checkpoint.Routines[approach.InitiatorRoutine].Seat))
                throw new InvalidDataException("More than one autonomy approach for an actor.");
        }

        foreach (CampusGatheringCheckpoint gathering in checkpoint.Gatherings)
        {
            if (gathering is { Group: null, EncounterGroup: not null })
                throw new InvalidDataException("An encounter gathering has no group task.");
        }
    }
}