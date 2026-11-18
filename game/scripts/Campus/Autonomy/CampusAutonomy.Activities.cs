internal sealed partial class CampusAutonomy
{
    private const int NoActivitySeat = -1;
    private const int StalkFromAfarAction = 107;
    private const int ThreeCharacterEncounterAction = (int)CampusAction.ThreeCharacterEncounter;
    private const int PublicActivityRoomLimit = 40;
    private readonly Dictionary<int, CampusAiActivity> _manualAiActivities = [];
    private readonly HashSet<int> _greetingStartled = [];
    private sealed record ManualGreetingContact(Routine? Routine, bool RetainDeparture);
    private readonly Dictionary<int, ManualGreetingContact> _manualGreetingRoutines = [];

    internal CampusGreetingContext CaptureGreetingContext(int speaker, int listener)
    {
        var view = ReadPublicPerception(speaker);
        var activity = ReadAiActivity(speaker);
        bool wasFollowing = activity.ActionId == (int)CampusAction.FollowMe;
        var perceived = _aggregatePerceivedSeats.GetValueOrDefault(speaker, []);

        return new(
            activity.RoomId ?? NoRoutineRoom,
            view.OtherRoomSeats,
            perceived,
            wasFollowing,
            activity.Startled,
            activity.ObservationPoseActive,
            activity.IdlePosePhase);
    }

    internal CampusGreetingContext BeginManualGreetingContact(int partner)
    {
        ProduceGreetingStartled(partner);
        var greetingContext = CaptureGreetingContext(partner, _class.PlayerSeat);
        var routine = _routines.GetValueOrDefault(partner);
        bool retainDeparture = ReadAiActivity(partner).PreserveActivity || routine is { FollowingPlayer: true } && _doorFollower == partner;
        _manualGreetingRoutines[partner] = new(routine, retainDeparture);
        ClearIdleGreetingPose(partner);

        return greetingContext;
    }

    private void ProduceGreetingStartled(int actorSeat)
    {
        var perceived = _aggregatePerceivedSeats.GetValueOrDefault(actorSeat, []);
        if (perceived.Length == 0)
        {
            _greetingStartled.Add(actorSeat);
        }
    }

    internal void ConsumeGreetingStartled(int actorSeat)
    {
        _greetingStartled.Remove(actorSeat);
    }

    internal void CompleteManualGreeting(int actorSeat)
    {
        if (!_manualGreetingRoutines.Remove(actorSeat, out var contact))
        {
            return;
        }

        var currentRoutine = _routines.GetValueOrDefault(actorSeat);
        if (currentRoutine != contact.Routine || contact.RetainDeparture || IsEncounterParticipant(actorSeat))
        {
            return;
        }

        ClearIdleGreetingPose(actorSeat);
        if (currentRoutine is not null)
        {
            FinishRoutine(currentRoutine, ordinaryManualClose: true);
        }
        else
        {
            _actors.SetMotion(actorSeat, false);
            _ready[actorSeat] = _clock + IdleDelay(actorSeat, suppressTurn: true);
        }
    }

    internal CampusAiActivity ReadAiActivity(int actorSeat)
    {
        var activity = ReadControllerActivity(actorSeat);
        var roles = _encounterRoleFlags.GetValueOrDefault(actorSeat);
        var continuation = _encounterContinuations.GetValueOrDefault(actorSeat);
        bool gatheringHeld = _gatherings.Any(
            gathering => gathering.EncounterGroup is null && gathering.Includes(actorSeat));
        int? activityRoom = actorSeat == _class.PlayerSeat ? _playerLocation().Room : _actors.TryGetLocation(actorSeat, out var location) ? location.Room : null;
        var date = _promisedDateActivity;
        bool dateParticipant = date is not null && (actorSeat == _class.PlayerSeat || actorSeat == date.Companion);
        bool dateDeparture = dateParticipant && !date!.Returning;
        int? datePartner = dateParticipant ? actorSeat == _class.PlayerSeat ? date!.Companion : _class.PlayerSeat : activity.PartnerSeat;

        return activity with
        {
            AiState = dateDeparture ? (int)CampusAiState.Idle : activity.AiState,
            ActionId = dateParticipant ? PromisedDateAction : activity.ActionId,
            PartnerSeat = datePartner,
            ControllerTargetSeat = dateParticipant ? datePartner : activity.ControllerTargetSeat,
            CanBeContacted = dateParticipant ? false : activity.CanBeContacted,
            ForcedEncounterAggressor = activity.ForcedEncounterAggressor || roles.Aggressor,
            ForcedEncounterRecipient = activity.ForcedEncounterRecipient || roles.Reluctant,
            PreserveActivity = activity.PreserveActivity || gatheringHeld || dateDeparture,
            InteractionLocked = activity.InteractionLocked || _encounterReactionActors.Contains(actorSeat),
            HasEncounterContinuation = continuation is not null,
            ContinuationWinnerSeat = continuation?.WinnerSeat ?? NoActivitySeat,
            ContinuationOtherSeat = continuation?.OtherSeat ?? NoActivitySeat,
            RoomId = activityRoom,
            IsLunchWithdrawn = _lunchWithdrawn.Contains(actorSeat),
            ObservationPoseActive = _routines.TryGetValue(actorSeat, out var observationRoutine) &&
                _publicFightObservations.TryGetValue(observationRoutine, out var observation) && observation.PoseActive,
            IdlePosePhase = _idleGreetingPoses.TryGetValue(actorSeat, out var idlePose) ? idlePose.Phase : IdleGreetingPhase.None,
            Startled = _greetingStartled.Contains(actorSeat),
            IsReturningFromPromisedDate = dateParticipant && date!.Returning,
            PromisedDateOutcome = dateParticipant ? date!.ActivityOutcomeTier : NoActivitySeat,
        };
    }

    private CampusAiActivity ReadControllerActivity(int actorSeat)
    {
        if (IsThreeCharacterParticipant(actorSeat) && _threeCharacterEncounter is { } three)
        {
            int threePartner = actorSeat == three.RecipientSeat ? three.InitiatorSeat : three.RecipientSeat;

            int? threePartnerSeat = threePartner;
            int? threeControllerTargetSeat = threePartner;
            int? threeEncounterMotion = _actors.NativeGesture(actorSeat);

            return new(
                AiState: (int)CampusAiState.Executing,
                ActionId: ThreeCharacterEncounterAction,
                PartnerSeat: threePartnerSeat,
                ControllerTargetSeat: threeControllerTargetSeat,
                GestureId: threeEncounterMotion,
                IsEncounterActive: true,
                CanBeContacted: false);
        }

        if (_activeEncounterInterruption is { } task &&
            (actorSeat == task.ObserverSeat || actorSeat == task.TargetSeat || actorSeat == task.OtherSeat))
        {
            int interruptionPartner = actorSeat == task.TargetSeat ? task.ObserverSeat : task.TargetSeat;

            int interruptionAction = task.ActionId;
            int? interruptionPartnerSeat = interruptionPartner;
            int? interruptionControllerTargetSeat = interruptionPartner;
            int? interruptionMotion = _actors.NativeGesture(actorSeat);

            return new(
                AiState: (int)CampusAiState.Executing,
                ActionId: interruptionAction,
                PartnerSeat: interruptionPartnerSeat,
                ControllerTargetSeat: interruptionControllerTargetSeat,
                GestureId: interruptionMotion,
                CanBeContacted: false);
        }

        if (_observedEncounter is { } encounter && _encounterParticipants.Contains(actorSeat))
        {
            int encounterPartner = actorSeat == encounter.InitiatorSeat ? encounter.RecipientSeat : encounter.InitiatorSeat;

            int observedEncounterAction = encounter.ActionId;
            int? observedEncounterPartnerSeat = encounterPartner;
            int? observedEncounterTargetSeat = encounterPartner;
            int? observedEncounterMotion = _actors.NativeGesture(actorSeat);
            bool forcedEncounterAggressor = encounter.ActionId == (int)CampusAction.ForceEncounter && actorSeat == encounter.InitiatorSeat;
            bool forcedEncounterRecipient = encounter.ActionId == (int)CampusAction.ForceEncounter && actorSeat == encounter.RecipientSeat;
            bool hasGroupEncounterPairContext = encounter.GroupActionId == EncounterGroupAction;

            return new(
                AiState: (int)CampusAiState.Executing,
                ActionId: observedEncounterAction,
                PartnerSeat: observedEncounterPartnerSeat,
                ControllerTargetSeat: observedEncounterTargetSeat,
                GestureId: observedEncounterMotion,
                ForcedEncounterAggressor: forcedEncounterAggressor,
                ForcedEncounterRecipient: forcedEncounterRecipient,
                IsEncounterActive: true,
                CanBeContacted: false,
                HasGroupEncounterPairContext: hasGroupEncounterPairContext);
        }

        foreach (var encounterState in _npcEncounters.Values)
        {
            var request = encounterState.Session.Request;
            if (actorSeat != request.InitiatorSeat && actorSeat != request.RecipientSeat)
            {
                continue;
            }

            int npcPartner = actorSeat == request.InitiatorSeat ? request.RecipientSeat : request.InitiatorSeat;

            int npcEncounterAction = request.ActionId;
            int? npcEncounterPartnerSeat = npcPartner;
            int? npcEncounterTargetSeat = npcPartner;
            int? npcEncounterMotion = _actors.NativeGesture(actorSeat);
            bool forcedEncounterAggressor = request.ActionId == (int)CampusAction.ForceEncounter && actorSeat == request.InitiatorSeat;
            bool forcedEncounterRecipient = request.ActionId == (int)CampusAction.ForceEncounter && actorSeat == request.RecipientSeat;
            bool hasGroupEncounterPairContext = request.GroupActionId == EncounterGroupAction;
            bool activeEncounter = !encounterState.Ending;

            return new(
                AiState: (int)CampusAiState.Executing,
                ActionId: npcEncounterAction,
                PartnerSeat: npcEncounterPartnerSeat,
                ControllerTargetSeat: npcEncounterTargetSeat,
                GestureId: npcEncounterMotion,
                ForcedEncounterAggressor: forcedEncounterAggressor,
                ForcedEncounterRecipient: forcedEncounterRecipient,
                IsEncounterActive: activeEncounter,
                CanBeContacted: false,
                HasGroupEncounterPairContext: hasGroupEncounterPairContext);
        }

        if (ReadEncounterGatheringActivity(actorSeat) is { } groupActivity)
        {
            return groupActivity;
        }

        if (_manualAiActivities.TryGetValue(actorSeat, out var manual))
        {
            return manual;
        }

        if (!_class.Roster.ContainsKey(actorSeat) || !TryTargetLocation(actorSeat, out var location))
        {
            return CampusAiActivity.Initial;
        }

        if (IsPublicContactIdlePending(actorSeat))
        {
            return new(AiState: (int)CampusAiState.Idle, ActionId: (int)CampusAction.None, CanBeContacted: false);
        }

        if (ContactForSeat(actorSeat) is { } contact)
        {
            bool receiver = actorSeat == contact.Recipient;
            int contactPartner = receiver ? contact.Initiator.Seat : contact.Recipient;

            int contactAiState = contact.ControllerStarting ? (int)CampusAiState.Executing : receiver ? contact.RecipientInitialized ? (int)CampusAiState.ContactRecipient : contact.RecipientPreviousAiState : (int)CampusAiState.ContactInitiator;
            int contactAction = receiver && !contact.ControllerStarting ? contact.RecipientPreviousActionId : contact.Initiator.Plan.Action;
            int? contactPartnerSeat = contactPartner;
            int? contactControllerTargetSeat = contactPartner;
            int? contactMotion = _actors.NativeGesture(actorSeat);

            return new(
                AiState: contactAiState,
                ActionId: contactAction,
                PartnerSeat: contactPartnerSeat,
                ControllerTargetSeat: contactControllerTargetSeat,
                GestureId: contactMotion,
                CanBeContacted: false);
        }
        //439510 clears the operation;5775D0 enters idle0 with byte1F set.
        //The retained recovery routine is a remake timer owner, not native talk7.
        if (IsPublicSlapRecovering(actorSeat))
        {
            int? slapRecoveryMotion = _actors.NativeGesture(actorSeat);

            return new(
                AiState: (int)CampusAiState.Idle,
                ActionId: (int)CampusAction.None,
                GestureId: slapRecoveryMotion,
                CanBeContacted: false);
        }

        if (_routines.TryGetValue(actorSeat, out var observation) && observation.ObservingFight)
        {
            int? observationPartnerSeat = observation.Plan.TargetSeat;
            int? observationControllerTargetSeat = observation.Plan.TargetSeat;
            int? observationMotion = _actors.NativeGesture(actorSeat);
            CampusObservationMode observationMode = EncounterObservationMode(actorSeat);

            return new(
                AiState: (int)CampusAiState.TargetTracking,
                ActionId: (int)CampusAction.None,
                PartnerSeat: observationPartnerSeat,
                ControllerTargetSeat: observationControllerTargetSeat,
                GestureId: observationMotion,
                CanBeContacted: false,
                InteractionLocked: true,
                ObservationMode: observationMode);
        }

        if (ActiveConversation(actorSeat) is { } conversation && conversation.Plan.TargetSeat is { } partner)
        {
            // Triple role3 keeps the original selected-partner pointer.
            int linked = actorSeat == partner ? conversation.Seat : partner;

            int conversationAction = conversation.Plan.Action;
            int? conversationPartnerSeat = linked;
            int? conversationControllerTargetSeat = linked;
            int? conversationMotion = _actors.NativeGesture(actorSeat);

            return new(
                AiState: (int)CampusAiState.Executing,
                ActionId: conversationAction,
                PartnerSeat: conversationPartnerSeat,
                ControllerTargetSeat: conversationControllerTargetSeat,
                GestureId: conversationMotion,
                CanBeContacted: false);
        }
        if (_routines.TryGetValue(actorSeat, out var routine))
        {
            if (routine.AutomaticPartingDeparture)
            {
                int? partingDepartureMotion = _actors.NativeGesture(actorSeat);

                return new(
                    AiState: (int)CampusAiState.RoomTravel,
                    ActionId: (int)CampusAction.None,
                    GestureId: partingDepartureMotion,
                    CanBeContacted: false,
                    PreserveActivity: true);
            }
            if (IsOrdinaryLink(routine) && routine.OrdinaryLink is { } link)
            {
                int linkedAiState = link.ActualTask;
                int linkedAction = routine.Plan.Action;
                int? linkedControllerTargetSeat = link.ControllerTarget;
                int? stalkFromAfarTargetSeat = routine.Plan.Action == StalkFromAfarAction ? routine.Plan.TargetSeat : null;
                int? linkedMotion = _actors.NativeGesture(actorSeat);
                bool? linkedContactEligibility = location.Room is >= 0 and < PublicActivityRoomLimit &&
                        !_manualInteractionSeats.Contains(actorSeat) && !_encounterParticipants.Contains(actorSeat);

                return new(
                    AiState: linkedAiState,
                    ActionId: linkedAction,
                    ControllerTargetSeat: linkedControllerTargetSeat,
                    StalkFromAfarTargetSeat: stalkFromAfarTargetSeat,
                    GestureId: linkedMotion,
                    CanBeContacted: linkedContactEligibility);
            }
            // 439510/56FF40 keep Follow Me in state4 across its room legs.
            int projectedAiState = routine.FollowingPlayer ? (int)CampusAiState.TargetTracking : UsesPublicContactPursuit(routine) &&
                routine.Stage is RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Approach or RoutineStage.PendingRoute ? (int)CampusAiState.ContactPursuit : routine.Stage switch
                {
                    RoutineStage.Local => (int)CampusAiState.LocalRoute,
                    RoutineStage.Door or RoutineStage.RoomEntry => (int)CampusAiState.RoomTravel,
                    RoutineStage.Approach => (int)CampusAiState.TargetTracking,
                    RoutineStage.Acting => (int)CampusAiState.Executing,
                    RoutineStage.Gathering or RoutineStage.PlayerPrompt or RoutineStage.Following or RoutineStage.Departing or RoutineStage.PendingRoute or
                        RoutineStage.ContactWaiting or RoutineStage.LinkedFacing => (int)CampusAiState.Unknown,
                    _ => (int)CampusAiState.Unknown,
                };
            //56E590/573E20 use physical mover1 and desired9999 for solo
            //wandering, independently of task1/2. Both pass4E1DC0's gates.
            bool contactableWander = routine.Plan is { Action: (int)CampusAction.None, TargetSeat: null, AboutSeat: null } &&
                routine.Stage is RoutineStage.Local or RoutineStage.Door or RoutineStage.RoomEntry && routine.Gathering is null &&
                !routine.TravelOnly && !routine.FollowingPlayer && !routine.ObservingFight &&
                location.Room is >= 0 and < PublicActivityRoomLimit && !_encounterParticipants.Contains(actorSeat) &&
                !_manualInteractionSeats.Contains(actorSeat);

            int routineAiState = projectedAiState;
            int routineAction = routine.Plan.Action;
            int? routinePartnerSeat = routine.Plan.TargetSeat;
            int? routineControllerTargetSeat = routine.Plan.TargetSeat;
            int? routineMotion = _actors.NativeGesture(actorSeat);
            bool? routineContactEligibility = routine.PublicReactionEscape ? false : contactableWander ? true : null;

            return new(
                AiState: routineAiState,
                ActionId: routineAction,
                PartnerSeat: routinePartnerSeat,
                ControllerTargetSeat: routineControllerTargetSeat,
                GestureId: routineMotion,
                InteractionLocked: routine.PublicReactionEscape,
                CanBeContacted: routineContactEligibility);
        }
        // 561160 initializes68 to-1. Its coupled scene-specific writers are not
        // inferred from a conversation partner, outfit or generic reservation.
        bool eligibleIdle = location.Room is >= 0 and < PublicActivityRoomLimit &&
            !IsPublicSlapRecovering(actorSeat) && !_encounterParticipants.Contains(actorSeat) &&
            !_manualInteractionSeats.Contains(actorSeat);

        int? idleMotion = _actors.NativeGesture(actorSeat);

        return new(
            AiState: (int)CampusAiState.Idle,
            ActionId: (int)CampusAction.None,
            GestureId: idleMotion,
            CanBeContacted: eligibleIdle);
    }

    internal void SetManualFightContext(
        int initiatorSeat,
        int recipientSeat,
        int? initiatorMotion,
        int? recipientMotion)
    {
        _manualAiActivities.Clear();
        _manualAiActivities[initiatorSeat] = new(
            AiState: (int)CampusAiState.Executing,
            ActionId: (int)CampusAction.Fight,
            PartnerSeat: recipientSeat,
            ControllerTargetSeat: recipientSeat,
            GestureId: initiatorMotion,
            CanBeContacted: false);
        _manualAiActivities[recipientSeat] = new(
            AiState: (int)CampusAiState.Executing,
            ActionId: (int)CampusAction.Fight,
            PartnerSeat: initiatorSeat,
            ControllerTargetSeat: initiatorSeat,
            GestureId: recipientMotion,
            CanBeContacted: false);
    }

    internal void SetManualConversationContext(
        int player,
        int partner,
        int action,
        int? otherSeat)
    {
        _manualAiActivities.Clear();
        _manualAiActivities[player] = new(
            AiState: (int)CampusAiState.Executing,
            ActionId: action,
            PartnerSeat: partner,
            ControllerTargetSeat: partner,
            CanBeContacted: false);
        _manualAiActivities[partner] = new(
            AiState: (int)CampusAiState.Executing,
            ActionId: action,
            PartnerSeat: player,
            ControllerTargetSeat: player,
            CanBeContacted: false);
        if (otherSeat is { } thirdSeat)
        {
            _manualAiActivities[thirdSeat] = new(
                AiState: (int)CampusAiState.Executing,
                ActionId: action,
                PartnerSeat: partner,
                ControllerTargetSeat: partner,
                CanBeContacted: false);
        }
    }

    internal void SetManualDismissalContext(int player)
    {
        _manualAiActivities.Clear();
        _manualAiActivities[player] = new(
            AiState: (int)CampusAiState.RoomTravel,
            ActionId: (int)CampusAction.None,
            PreserveActivity: true,
            CanBeContacted: false);
    }

    internal void ClearManualAiContext()
    {
        _manualAiActivities.Clear();
    }

    internal void DetachAiActivitySource()
    {
        FinalizePendingEncounters();
        ManualPlayerMotion = null;
        if (ReferenceEquals(_social.AiActivitySource?.Target, this))
        {
            _social.AiActivitySource = null;
        }
    }
}
