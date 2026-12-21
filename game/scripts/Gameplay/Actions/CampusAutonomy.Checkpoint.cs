using AAReborn.Gameplay.Class.Social;
using Godot;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    internal bool CanCaptureCheckpoint => _encounterParticipants.Count == 0 && _npcEncounters.Count == 0 && _observedEncounter is null && _activeEncounterInterruption is null && _threeCharacterEncounter is null && _renderedEncounterPose is null && _manualInterventions.Count == 0 && _manualGreetingRoutines.Count == 0 && !_routines.Values.Any(BlocksRoutineCheckpoint) && !_publicContacts.Values.Any(BlocksContactCheckpoint) && !_gatherings.Any(BlocksGatheringCheckpoint);

    private bool BlocksRoutineCheckpoint(Routine routine) => routine.ModuleCancellation.HasValue || IsPairedControllerRoutine(routine) || (routine.Stage == RoutineStage.PlayerPrompt && !IsDeferredPlayerPrompt(routine)) || routine.ActiveModuleConversation is not null || routine.PendingVoice is not null || routine.Speech.Count != 0 || routine.TouchPoses.HasValue || routine.RefusalGesture;

    private bool IsDeferredPlayerPrompt(Routine routine) => IsEncounterGroupApproach(routine) || (routine.Plan.Action == PromisedDateAction && _promisedDateActivity is { Returning: true, Companion: var companion } && routine.Seat == companion);

    private bool BlocksContactCheckpoint(PublicContact contact) => contact.ControllerStarting || (contact.PendingMover is { } pending && BlocksRoutineCheckpoint(pending));

    private bool BlocksGatheringCheckpoint(Gathering gathering) => gathering.PresentingResult || gathering is { WaitingForChoice: true, PlayerChoice: null } || gathering.StartVoice is not null || gathering.PendingVoice is not null || Clock < gathering.GroupDialogueUntil || gathering.EncounterGroup is { Phase: EncounterGroupPhase.AwaitAnswer };

    internal CampusAutonomyCheckpoint CaptureCheckpoint()
    {
        var gatheringIndices = new Dictionary<Gathering, int>(ReferenceEqualityComparer.Instance);

        for (var index = 0; index < _gatherings.Count; index++)
            gatheringIndices.Add(_gatherings[index], index);

        // A public contact can still move its recipient's detached controller.
        var routines = new List<Routine>(_routines.Values);
        var routineIndices = new Dictionary<Routine, int>(ReferenceEqualityComparer.Instance);

        for (var index = 0; index < routines.Count; index++)
            routineIndices.Add(routines[index], index);

        CampusPublicContactCheckpoint[] contacts = _publicContacts.Values.Select(CaptureContact).ToArray();
        CampusGroupApproachCheckpoint[] approaches = _groupEncounterApproaches.Values.Select(CaptureApproach).ToArray();
        var idleGreetingPoses = new Dictionary<int, IdleGreetingPose>(_idleGreetingPoses.Count);

        foreach ((int seat, IdleGreetingPose pose) in _idleGreetingPoses)
        {
            idleGreetingPoses.Add(seat, pose with
            {
            });
        }

        return new CampusAutonomyCheckpoint
        {
            Clock = Clock,
            Period = _period == default ? null : _period,
            MovementScale = _movementScale,
            AutoPlayerActive = AutoPlayerActive,
            SpecialAttackPending = _specialAttackPending,
            WithdrawalPeriod = _withdrawalPeriod,
            DoorFollower = _doorFollower,
            DoorTrip = DoorTrip,
            PromisedDate = _promisedDateActivity is { } date
                ? date with
                {
                }
                : null,
            Gatherings = _gatherings.Select(CaptureGathering).ToArray(),
            Routines = routines.Select(CaptureRoutine).ToArray(),
            PublicContacts = contacts,
            EncounterApproaches = approaches,
            Ready = new Dictionary<int, double>(_ready),
            IdleSecondaryMilliseconds = new Dictionary<int, int>(_idleSecondaryMilliseconds),
            IdleGreetingPoses = idleGreetingPoses,
            SkipClassPoses = new Dictionary<int, Transform3D>(_skipClassPoses),
            LunchWithdrawn = _lunchWithdrawn.ToArray(),
            ManualInteractionSeats = _manualInteractionSeats.ToArray(),
            CommandDeferrals = new Dictionary<int, byte>(_commandDeferrals),
            SpecialDoorPartners = new Dictionary<int, int>(_specialDoorPartners),
            GreetingStartled = _greetingStartled.ToArray(),
            PublicContactIdle = _publicContactIdle.ToArray(),
            EncounterRoleFlags = new Dictionary<int, EncounterRoleFlags>(_encounterRoleFlags),
            EncounterContinuations = new Dictionary<int, EncounterContinuation>(_encounterContinuations),
            EncounterReactionActors = _encounterReactionActors.ToArray(),
            EncounterObservationTime = new Dictionary<int, double>(_encounterObservationTime),
            EncounterParticipantElapsed = new Dictionary<int, double>(_encounterParticipantElapsed),
            PerceivedSeats = new Dictionary<int, int[]>(_aggregatePerceivedSeats),
            PlanningOrder = _planningOrder.ToArray(),
            Planning = _planning?.Capture(_social),
            PlannerRetries = _planner.CaptureRetries(),
            Reactions = _publicReactions.CaptureCheckpoint()
        };

        int IndexOfRoutine(Routine routine)
        {
            if (routineIndices.TryGetValue(routine, out int index))
                return index;

            index = routines.Count;
            routines.Add(routine);
            routineIndices.Add(routine, index);

            return index;
        }

        CampusPublicContactCheckpoint CaptureContact(PublicContact contact) => new(IndexOfRoutine(contact.Initiator), contact.Recipient, contact.RecipientPreviousActionId, contact.RecipientPreviousAiState)
        {
            PendingMover = contact.PendingMover is { } pending ? IndexOfRoutine(pending) : null,
            RecipientInitialized = contact.RecipientInitialized,
            WaitMilliseconds = contact.WaitMilliseconds,
            TurnProgress = contact.TurnProgress,
            TurnRate = contact.TurnRate,
            TurnFrom = contact.TurnFrom,
            TurnTo = contact.TurnTo
        };

        CampusGroupApproachCheckpoint CaptureApproach(GroupEncounterApproach approach) => new(approach.Request, IndexOfRoutine(approach.Initiator), approach.Recipient is { } recipient ? IndexOfRoutine(recipient) : null, approach.PlayerMovementStarted);

        CampusRoutineCheckpoint CaptureRoutine(Routine routine)
        {
            (Routine Routine, double Until) recovery = _publicSlapRecovery.GetValueOrDefault(routine.Seat);

            return new CampusRoutineCheckpoint(routine.Seat, routine.Plan, routine.Running)
            {
                Active = _routines.GetValueOrDefault(routine.Seat) == routine,
                GatheringIndex = routine.Gathering is { } gathering && gatheringIndices.TryGetValue(gathering, out int index) ? index : null,
                OrdinaryLink = CopyOrdinaryLink(routine.OrdinaryLink),
                GroupProposalTurn = CopyTurn(routine.GroupProposalTurn),
                AnimationRate = routine.AnimationRate,
                MotionAdvanced = routine.MotionAdvanced,
                MotionPending = routine.MotionPending,
                SummonsEndsMovement = routine.SummonsEndsMovement,
                ContactTarget = routine.ContactTarget,
                Points = routine.Points.ToArray(),
                MotionActionId = routine.MotionActionId,
                Stage = routine.Stage,
                NextRoom = routine.NextRoom,
                ExitFrame = routine.ExitFrame,
                Until = routine.Until,
                LocalDeadline = routine.LocalDeadline,
                ApproachFollowMilliseconds = routine.ApproachFollowMilliseconds,
                ApproachWaitMilliseconds = routine.ApproachWaitMilliseconds,
                PublicPursuitInitialized = routine.PublicPursuitInitialized,
                PublicPursuitLimitMilliseconds = routine.PublicPursuitLimitMilliseconds,
                PublicPursuitElapsedMilliseconds = routine.PublicPursuitElapsedMilliseconds,
                ObservingFight = routine.ObservingFight,
                PublicReactionEscape = routine.PublicReactionEscape,
                RoomReaction = routine.RoomReaction,
                Accepted = routine.Accepted,
                EncounterOutcome = routine.EncounterOutcome,
                TravelOnly = routine.TravelOnly,
                AutomaticPartingDeparture = routine.AutomaticPartingDeparture,
                FollowingPlayer = routine.FollowingPlayer,
                LastFollowerRoom = routine.LastFollowerRoom,
                FollowElapsed = routine.FollowElapsed,
                FightObservation = _publicFightObservations.TryGetValue(routine, out PublicFightObservation? observation)
                    ? observation with
                    {
                    }
                    : null,
                RecoveryUntil = recovery.Routine == routine ? recovery.Until : null
            };
        }
    }

    private CampusGatheringCheckpoint CaptureGathering(Gathering gathering)
    {
        NpcOutingState? outing = _npcOutings.GetValueOrDefault(gathering);
        EncounterGroupState? encounterGroup = gathering.EncounterGroup;

        return new CampusGatheringCheckpoint(gathering.ActionId, gathering.Initiator, gathering.DestinationRoom, gathering.Invitees.ToArray())
        {
            Group = gathering.Group,
            Failed = gathering.Failed,
            ManualPlayerFollowsInitiator = gathering.ManualPlayerFollowsInitiator,
            ManualSpecialDoorTrip = gathering.ManualSpecialDoorTrip,
            DeferredFollowCommand = gathering.DeferredFollowCommand,
            FollowRoomWalkStarted = gathering.FollowRoomWalkStarted,
            WaitingForChoice = gathering.WaitingForChoice,
            PlayerChoice = gathering.PlayerChoice,
            GroupSpeechUntil = gathering.GroupSpeechUntil,
            GroupReplyStarted = gathering.GroupReplyStarted,
            WaitingToGather = gathering.WaitingToGather,
            GroupTravelComplete = gathering.GroupTravelComplete,
            WaitingForPlayerGroupProposal = gathering.WaitingForPlayerGroupProposal,
            PlayerGroupCallUntil = gathering.PlayerGroupCallUntil,
            GroupReplySeat = gathering.GroupReplySeat,
            PlayerGroupTravelDeadline = gathering.PlayerGroupTravelDeadline,
            VisitUntil = gathering.VisitUntil,
            VisitReturnPoses = gathering.VisitReturnPoses?.ToArray(),
            EncounterGroup = encounterGroup is null
                ? null
                : new CampusEncounterGatheringCheckpoint(encounterGroup.Route, encounterGroup.Phase, encounterGroup.Encounters.ToArray())
                {
                    UpdatedTask = ReferenceEquals(encounterGroup.Task, gathering.Group) ? null : encounterGroup.Task,
                    ReplySeat = encounterGroup.ReplySeat,
                    LeaderTurn = CopyTurn(encounterGroup.LeaderTurn),
                    FacingUntil = encounterGroup.FacingUntil,
                    Holding = encounterGroup.Holding
                },
            Outing = outing is null
                ? null
                : new CampusOutingCheckpoint(outing.StartedAt, outing.StationLegs.ToArray(), outing.Phase)
                {
                    ReadinessLatched = outing.ReadinessLatched,
                    HomeDeparted = outing.HomeDeparted,
                    Until = outing.Until
                },
            GatherPhase = _npcGathers.TryGetValue(gathering, out NpcGatherPhase phase) ? phase : null
        };
    }

    internal void RestoreCheckpoint(CampusAutonomyCheckpoint checkpoint)
    {
        Clock = checkpoint.Clock;
        _period = checkpoint.Period.GetValueOrDefault();
        _movementScale = checkpoint.MovementScale;
        AutoPlayerActive = checkpoint.AutoPlayerActive;
        _specialAttackPending = checkpoint.SpecialAttackPending;
        _withdrawalPeriod = checkpoint.WithdrawalPeriod;
        _doorFollower = checkpoint.DoorFollower;
        DoorTrip = checkpoint.DoorTrip;

        _promisedDateActivity = checkpoint.PromisedDate is { } date
            ? date with
            {
            }
            : null;

        if (_promisedDateActivity is { Returning: true } returning)
            SetManualConversationContext(_class.PlayerSeat, returning.Companion, PromisedDateAction, null);

        _gatherings.Clear();
        _npcOutings.Clear();
        _npcGathers.Clear();

        foreach (CampusGatheringCheckpoint gathering in checkpoint.Gatherings)
            _gatherings.Add(RestoreGathering(gathering));

        _routines.Clear();
        _publicSlapRecovery.Clear();
        _publicFightObservations.Clear();
        Routine[] routines = checkpoint.Routines.Select(RestoreRoutine).ToArray();

        _contactsChanged = true;
        _publicContacts.Clear();

        foreach (CampusPublicContactCheckpoint contact in checkpoint.PublicContacts)
        {
            Routine initiator = routines[contact.InitiatorRoutine];
            var previous = new CampusAiActivity(contact.RecipientPreviousAiState, contact.RecipientPreviousActionId);

            _publicContacts.Add(initiator, new PublicContact(initiator, contact.Recipient, previous)
            {
                PendingMover = contact.PendingMover is { } pending ? routines[pending] : null,
                RecipientInitialized = contact.RecipientInitialized,
                WaitMilliseconds = contact.WaitMilliseconds,
                TurnProgress = contact.TurnProgress,
                TurnRate = contact.TurnRate,
                TurnFrom = contact.TurnFrom,
                TurnTo = contact.TurnTo
            });
        }

        _groupEncounterApproaches.Clear();

        foreach (CampusGroupApproachCheckpoint approach in checkpoint.EncounterApproaches)
        {
            Routine initiator = routines[approach.InitiatorRoutine];

            _groupEncounterApproaches.Add(initiator.Seat, new GroupEncounterApproach(approach.Request, initiator, approach.RecipientRoutine is { } recipient ? routines[recipient] : null)
            {
                PlayerMovementStarted = approach.PlayerMovementStarted
            });
        }

        ReplaceMap(_ready, checkpoint.Ready);
        ReplaceMap(_idleSecondaryMilliseconds, checkpoint.IdleSecondaryMilliseconds);
        _idleGreetingPoses.Clear();

        foreach ((int seat, IdleGreetingPose pose) in checkpoint.IdleGreetingPoses)
        {
            _idleGreetingPoses.Add(seat, pose with
            {
            });
        }

        ReplaceMap(_skipClassPoses, checkpoint.SkipClassPoses);
        ReplaceSet(_lunchWithdrawn, checkpoint.LunchWithdrawn);
        ReplaceSet(_manualInteractionSeats, checkpoint.ManualInteractionSeats);
        ReplaceMap(_commandDeferrals, checkpoint.CommandDeferrals);
        ReplaceMap(_specialDoorPartners, checkpoint.SpecialDoorPartners);
        ReplaceSet(_greetingStartled, checkpoint.GreetingStartled);
        ReplaceSet(_publicContactIdle, checkpoint.PublicContactIdle);
        ReplaceMap(_encounterRoleFlags, checkpoint.EncounterRoleFlags);
        ReplaceMap(_encounterContinuations, checkpoint.EncounterContinuations);
        ReplaceSet(_encounterReactionActors, checkpoint.EncounterReactionActors);
        ReplaceMap(_encounterObservationTime, checkpoint.EncounterObservationTime);
        ReplaceMap(_encounterParticipantElapsed, checkpoint.EncounterParticipantElapsed);
        ReplaceMap(_aggregatePerceivedSeats, checkpoint.PerceivedSeats);
        ClearPlanning();
        _planningOrder.AddRange(checkpoint.PlanningOrder);
        _planner.RestoreRetries(checkpoint.PlannerRetries);

        if (checkpoint.Planning is { } planning)
            _planning = _planner.RestorePlanning(planning, _social, true);

        _publicReactions.RestoreCheckpoint(checkpoint.Reactions);
    }

    private Gathering RestoreGathering(CampusGatheringCheckpoint checkpoint)
    {
        var gathering = new Gathering(checkpoint.ActionId, checkpoint.Initiator, checkpoint.DestinationRoom, checkpoint.Invitees, checkpoint.Group)
        {
            Failed = checkpoint.Failed,
            ManualPlayerFollowsInitiator = checkpoint.ManualPlayerFollowsInitiator,
            ManualSpecialDoorTrip = checkpoint.ManualSpecialDoorTrip,
            DeferredFollowCommand = checkpoint.DeferredFollowCommand,
            FollowRoomWalkStarted = checkpoint.FollowRoomWalkStarted,
            WaitingForChoice = checkpoint.WaitingForChoice,
            PlayerChoice = checkpoint.PlayerChoice,
            GroupSpeechUntil = checkpoint.GroupSpeechUntil,
            GroupReplyStarted = checkpoint.GroupReplyStarted,
            WaitingToGather = checkpoint.WaitingToGather,
            GroupTravelComplete = checkpoint.GroupTravelComplete,
            WaitingForPlayerGroupProposal = checkpoint.WaitingForPlayerGroupProposal,
            PlayerGroupCallUntil = checkpoint.PlayerGroupCallUntil,
            GroupReplySeat = checkpoint.GroupReplySeat,
            PlayerGroupTravelDeadline = checkpoint.PlayerGroupTravelDeadline,
            VisitUntil = checkpoint.VisitUntil,
            VisitReturnPoses = checkpoint.VisitReturnPoses?.ToArray()
        };

        if (checkpoint.EncounterGroup is { } encounter)
            gathering.EncounterGroup = new EncounterGroupState(encounter.UpdatedTask ?? checkpoint.Group!, encounter.Route)
            {
                Phase = encounter.Phase,
                Encounters = encounter.Encounters,
                ReplySeat = encounter.ReplySeat,
                LeaderTurn = CopyTurn(encounter.LeaderTurn),
                FacingUntil = encounter.FacingUntil,
                Holding = encounter.Holding
            };

        if (checkpoint.Outing is { } outing)
        {
            var phase = new NpcOutingState(outing.StartedAt)
            {
                Phase = outing.Phase,
                ReadinessLatched = outing.ReadinessLatched,
                HomeDeparted = outing.HomeDeparted,
                Until = outing.Until
            };

            phase.StationLegs.UnionWith(outing.StationLegs);
            _npcOutings.Add(gathering, phase);
        }

        if (checkpoint.GatherPhase is { } gatherPhase)
            _npcGathers.Add(gathering, gatherPhase);

        return gathering;
    }

    private Routine RestoreRoutine(CampusRoutineCheckpoint checkpoint)
    {
        var routine = new Routine(checkpoint.Seat, checkpoint.Plan, checkpoint.Running)
        {
            Gathering = checkpoint.GatheringIndex is { } index ? _gatherings[index] : null,
            OrdinaryLink = CopyOrdinaryLink(checkpoint.OrdinaryLink),
            GroupProposalTurn = CopyTurn(checkpoint.GroupProposalTurn),
            AnimationRate = checkpoint.AnimationRate,
            MotionAdvanced = checkpoint.MotionAdvanced,
            MotionPending = checkpoint.MotionPending,
            SummonsEndsMovement = checkpoint.SummonsEndsMovement,
            ContactTarget = checkpoint.ContactTarget,
            MotionActionId = checkpoint.MotionActionId,
            Stage = checkpoint.Stage,
            NextRoom = checkpoint.NextRoom,
            ExitFrame = checkpoint.ExitFrame,
            Until = checkpoint.Until,
            LocalDeadline = checkpoint.LocalDeadline,
            ApproachFollowMilliseconds = checkpoint.ApproachFollowMilliseconds,
            ApproachWaitMilliseconds = checkpoint.ApproachWaitMilliseconds,
            PublicPursuitInitialized = checkpoint.PublicPursuitInitialized,
            PublicPursuitLimitMilliseconds = checkpoint.PublicPursuitLimitMilliseconds,
            PublicPursuitElapsedMilliseconds = checkpoint.PublicPursuitElapsedMilliseconds,
            ObservingFight = checkpoint.ObservingFight,
            PublicReactionEscape = checkpoint.PublicReactionEscape,
            RoomReaction = checkpoint.RoomReaction,
            Accepted = checkpoint.Accepted,
            EncounterOutcome = checkpoint.EncounterOutcome,
            TravelOnly = checkpoint.TravelOnly,
            AutomaticPartingDeparture = checkpoint.AutomaticPartingDeparture,
            FollowingPlayer = checkpoint.FollowingPlayer,
            LastFollowerRoom = checkpoint.LastFollowerRoom,
            FollowElapsed = checkpoint.FollowElapsed
        };

        foreach (Vector3 point in checkpoint.Points)
            routine.EnqueueWaypoint(point);

        if (checkpoint.Active)
            _routines.Add(routine.Seat, routine);

        if (checkpoint.FightObservation is { } observation)
            _publicFightObservations.Add(routine, observation with
            {
            });

        if (checkpoint.RecoveryUntil is { } recoveryUntil)
            _publicSlapRecovery.Add(routine.Seat, (routine, recoveryUntil));

        return routine;
    }

    private static OrdinaryLinkState? CopyOrdinaryLink(OrdinaryLinkState? link) => link is null
        ? null
        : link with
        {
            Turn = CopyTurn(link.Turn)
        };

    private static LookOnlyTurn? CopyTurn(LookOnlyTurn? turn) => turn is null
        ? null
        : turn with
        {
        };

    private static void ReplaceMap<T>(Dictionary<int, T> destination, IReadOnlyDictionary<int, T> source)
    {
        destination.Clear();

        foreach ((int key, T entry) in source)
            destination.Add(key, entry);
    }

    private static void ReplaceSet(HashSet<int> destination, int[] source)
    {
        destination.Clear();
        destination.UnionWith(source);
    }
}