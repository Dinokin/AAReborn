internal sealed partial class CampusAutonomy
{
    private const int NoActivitySeat = -1;
    private const int NativeOperation107 = 107;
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
        bool following = activity.Action == (int)CampusAction.FollowMe;
        var perceived = _aggregatePerceivedSeats.GetValueOrDefault(speaker, []);

        return new(
            activity.Room ?? NoRoutineRoom,
            view.OtherRoomSeats,
            perceived,
            following,
            activity.Startled,
            activity.Flag20,
            activity.Activity6C);
    }

    internal CampusGreetingContext BeginManualGreetingContact(int partner)
    {
        ProduceGreetingStartled(partner);
        var context = CaptureGreetingContext(partner, _class.PlayerSeat);
        var routine = _routines.GetValueOrDefault(partner);
        bool retainDeparture = ReadAiActivity(partner).Flag14 || routine is { FollowingPlayer: true } && _doorFollower == partner;
        _manualGreetingRoutines[partner] = new(routine, retainDeparture);
        ClearIdleGreetingPose(partner);

        return context;
    }

    private void ProduceGreetingStartled(int seat)
    {
        var perceived = _aggregatePerceivedSeats.GetValueOrDefault(seat, []);
        if (perceived.Length == 0)
        {
            _greetingStartled.Add(seat);
        }
    }

    internal void ConsumeGreetingStartled(int seat)
    {
        _greetingStartled.Remove(seat);
    }

    internal void CompleteManualGreeting(int seat)
    {
        if (!_manualGreetingRoutines.Remove(seat, out var contact))
        {
            return;
        }

        var current = _routines.GetValueOrDefault(seat);
        if (current != contact.Routine || contact.RetainDeparture || IsEncounterParticipant(seat))
        {
            return;
        }

        ClearIdleGreetingPose(seat);
        if (current is not null)
        {
            FinishRoutine(current, ordinaryManualClose: true);
        }
        else
        {
            _actors.SetMotion(seat, false);
            _ready[seat] = _clock + IdleDelay(seat, suppressTurn: true);
        }
    }

    internal CampusAiActivity ReadAiActivity(int seat)
    {
        var activity = ReadControllerActivity(seat);
        var roles = _encounterRoleFlags.GetValueOrDefault(seat);
        var continuation = _encounterContinuations.GetValueOrDefault(seat);
        bool gatheringHeld = _gatherings.Any(
            gathering => gathering.EncounterGroup is null && gathering.Includes(seat));
        int? room = seat == _class.PlayerSeat ? _playerLocation().Room : _actors.TryGetLocation(seat, out var location) ? location.Room : null;
        var date = _promisedDateActivity;
        bool dateParticipant = date is not null && (seat == _class.PlayerSeat || seat == date.Companion);
        bool dateDeparture = dateParticipant && !date!.Returning;
        int? datePartner = dateParticipant ? seat == _class.PlayerSeat ? date!.Companion : _class.PlayerSeat : activity.PartnerSeat;

        return activity with
        {
            State = dateDeparture ? (int)CampusAiState.Idle : activity.State,
            Action = dateParticipant ? PromisedDateAction103 : activity.Action,
            PartnerSeat = datePartner,
            ControllerTargetSeat = dateParticipant ? datePartner : activity.ControllerTargetSeat,
            CanBeContacted = dateParticipant ? false : activity.CanBeContacted,
            Flag2D = activity.Flag2D || roles.Aggressor,
            Flag2E = activity.Flag2E || roles.Reluctant,
            Flag14 = activity.Flag14 || gatheringHeld || dateDeparture,
            Flag16 = activity.Flag16 || _encounterReactionActors.Contains(seat),
            Flag33 = continuation is not null,
            Activity34 = continuation?.WinnerSeat ?? NoActivitySeat,
            Activity35 = continuation?.OtherSeat ?? NoActivitySeat,
            Room = room,
            Flag31 = _lunchWithdrawn.Contains(seat),
            Flag20 = _routines.TryGetValue(seat, out var observationRoutine) &&
                _publicFightObservations.TryGetValue(observationRoutine, out var observation) && observation.PoseActive,
            Activity6C = _idleGreetingPoses.TryGetValue(seat, out var idlePose) ? (int)idlePose.Phase : NoActivitySeat,
            Startled = _greetingStartled.Contains(seat),
            Flag28 = dateParticipant && date!.Returning,
            Activity50 = dateParticipant ? date!.Outcome : NoActivitySeat,
        };
    }

    private CampusAiActivity ReadControllerActivity(int seat)
    {
        if (IsThreeCharacterParticipant(seat) && _threeCharacterEncounter is { } three)
        {
            int threePartner = seat == three.RecipientSeat ? three.InitiatorSeat : three.RecipientSeat;

            int? computedPartnerSeat = threePartner;
            int? computedControllerTargetSeat = threePartner;
            int? computedMotion = _actors.NativeGesture(seat);

            return new(
                State: (int)CampusAiState.Executing,
                Action: ThreeCharacterEncounterAction,
                PartnerSeat: computedPartnerSeat,
                ControllerTargetSeat: computedControllerTargetSeat,
                Motion: computedMotion,
                F79: true,
                CanBeContacted: false);
        }

        if (_activeEncounterInterruption is { } task &&
            (seat == task.ObserverSeat || seat == task.TargetSeat || seat == task.OtherSeat))
        {
            int interruptionPartner = seat == task.TargetSeat ? task.ObserverSeat : task.TargetSeat;

            int computedAction = task.Action;
            int? computedPartnerSeat2 = interruptionPartner;
            int? computedControllerTargetSeat2 = interruptionPartner;
            int? computedMotion2 = _actors.NativeGesture(seat);

            return new(
                State: (int)CampusAiState.Executing,
                Action: computedAction,
                PartnerSeat: computedPartnerSeat2,
                ControllerTargetSeat: computedControllerTargetSeat2,
                Motion: computedMotion2,
                CanBeContacted: false);
        }

        if (_observedEncounter is { } encounter && _encounterParticipants.Contains(seat))
        {
            int encounterPartner = seat == encounter.InitiatorSeat ? encounter.RecipientSeat : encounter.InitiatorSeat;

            int computedAction2 = encounter.Action;
            int? computedPartnerSeat3 = encounterPartner;
            int? computedControllerTargetSeat3 = encounterPartner;
            int? computedMotion3 = _actors.NativeGesture(seat);
            bool computedFlag2D = encounter.Action == (int)CampusAction.ForceEncounter && seat == encounter.InitiatorSeat;
            bool computedFlag2E = encounter.Action == (int)CampusAction.ForceEncounter && seat == encounter.RecipientSeat;
            bool computedFlag32 = encounter.GroupAction == EncounterGroupAction;

            return new(
                State: (int)CampusAiState.Executing,
                Action: computedAction2,
                PartnerSeat: computedPartnerSeat3,
                ControllerTargetSeat: computedControllerTargetSeat3,
                Motion: computedMotion3,
                Flag2D: computedFlag2D,
                Flag2E: computedFlag2E,
                F79: true,
                CanBeContacted: false,
                Flag32: computedFlag32);
        }

        foreach (var state in _npcEncounters.Values)
        {
            var request = state.Session.Request;
            if (seat != request.InitiatorSeat && seat != request.RecipientSeat)
            {
                continue;
            }

            int npcPartner = seat == request.InitiatorSeat ? request.RecipientSeat : request.InitiatorSeat;

            int computedAction3 = request.Action;
            int? computedPartnerSeat4 = npcPartner;
            int? computedControllerTargetSeat4 = npcPartner;
            int? computedMotion4 = _actors.NativeGesture(seat);
            bool computedFlag2D2 = request.Action == (int)CampusAction.ForceEncounter && seat == request.InitiatorSeat;
            bool computedFlag2E2 = request.Action == (int)CampusAction.ForceEncounter && seat == request.RecipientSeat;
            bool computedFlag322 = request.GroupAction == EncounterGroupAction;
            bool activeEncounter = !state.Ending;

            return new(
                State: (int)CampusAiState.Executing,
                Action: computedAction3,
                PartnerSeat: computedPartnerSeat4,
                ControllerTargetSeat: computedControllerTargetSeat4,
                Motion: computedMotion4,
                Flag2D: computedFlag2D2,
                Flag2E: computedFlag2E2,
                F79: activeEncounter,
                CanBeContacted: false,
                Flag32: computedFlag322);
        }

        if (ReadEncounterGatheringActivity(seat) is { } groupActivity)
        {
            return groupActivity;
        }

        if (_manualAiActivities.TryGetValue(seat, out var manual))
        {
            return manual;
        }

        if (!_class.Roster.ContainsKey(seat) || !TryTargetLocation(seat, out var location))
        {
            return CampusAiActivity.Initial;
        }

        if (IsPublicContactIdlePending(seat))
        {
            return new(State: (int)CampusAiState.Idle, Action: (int)CampusAction.None, CanBeContacted: false);
        }

        if (ContactForSeat(seat) is { } contact)
        {
            bool receiver = seat == contact.Recipient;
            int contactPartner = receiver ? contact.Initiator.Seat : contact.Recipient;

            int computedState = contact.ControllerStarting ? (int)CampusAiState.Executing : receiver ? contact.RecipientInitialized ? (int)CampusAiState.ContactRecipient : contact.PreviousState : (int)CampusAiState.ContactInitiator;
            int computedAction4 = receiver && !contact.ControllerStarting ? contact.PreviousAction : contact.Initiator.Plan.Action;
            int? computedPartnerSeat5 = contactPartner;
            int? computedControllerTargetSeat5 = contactPartner;
            int? computedMotion5 = _actors.NativeGesture(seat);

            return new(
                State: computedState,
                Action: computedAction4,
                PartnerSeat: computedPartnerSeat5,
                ControllerTargetSeat: computedControllerTargetSeat5,
                Motion: computedMotion5,
                CanBeContacted: false);
        }
        //439510 clears the operation;5775D0 enters idle0 with byte1F set.
        //The retained recovery routine is a remake timer owner, not native talk7.
        if (IsPublicSlapRecovering(seat))
        {
            int? computedMotion6 = _actors.NativeGesture(seat);

            return new(
                State: (int)CampusAiState.Idle,
                Action: (int)CampusAction.None,
                Motion: computedMotion6,
                CanBeContacted: false);
        }

        if (_routines.TryGetValue(seat, out var observation) && observation.ObservingFight)
        {
            int? computedPartnerSeat6 = observation.Plan.TargetSeat;
            int? computedControllerTargetSeat6 = observation.Plan.TargetSeat;
            int? computedMotion7 = _actors.NativeGesture(seat);
            int computedActivity64 = EncounterObservationMode(seat);

            return new(
                State: (int)CampusAiState.NativeTask4,
                Action: (int)CampusAction.None,
                PartnerSeat: computedPartnerSeat6,
                ControllerTargetSeat: computedControllerTargetSeat6,
                Motion: computedMotion7,
                CanBeContacted: false,
                Flag16: true,
                Activity64: computedActivity64);
        }

        if (ActiveConversation(seat) is { } conversation && conversation.Plan.TargetSeat is { } partner)
        {
            // Triple role3 keeps the original selected-partner pointer.
            int linked = seat == partner ? conversation.Seat : partner;

            int computedAction5 = conversation.Plan.Action;
            int? computedPartnerSeat7 = linked;
            int? computedControllerTargetSeat7 = linked;
            int? computedMotion8 = _actors.NativeGesture(seat);

            return new(
                State: (int)CampusAiState.Executing,
                Action: computedAction5,
                PartnerSeat: computedPartnerSeat7,
                ControllerTargetSeat: computedControllerTargetSeat7,
                Motion: computedMotion8,
                CanBeContacted: false);
        }
        if (_routines.TryGetValue(seat, out var routine))
        {
            if (routine.AutomaticPartingDeparture)
            {
                int? computedMotion9 = _actors.NativeGesture(seat);

                return new(
                    State: (int)CampusAiState.RoomTravel,
                    Action: (int)CampusAction.None,
                    Motion: computedMotion9,
                    CanBeContacted: false,
                    Flag14: true);
            }
            if (IsOrdinaryLink(routine) && routine.OrdinaryLink is { } link)
            {
                int computedState2 = link.ActualTask;
                int computedAction6 = routine.Plan.Action;
                int? computedControllerTargetSeat8 = link.ControllerTarget;
                int? computedOperation107TargetSeat = routine.Plan.Action == NativeOperation107 ? routine.Plan.TargetSeat : null;
                int? computedMotion10 = _actors.NativeGesture(seat);
                bool? computedCanBeContacted = location.Room is >= 0 and < PublicActivityRoomLimit &&
                        !_manualInteractionSeats.Contains(seat) && !_encounterParticipants.Contains(seat);

                return new(
                    State: computedState2,
                    Action: computedAction6,
                    ControllerTargetSeat: computedControllerTargetSeat8,
                    Operation107TargetSeat: computedOperation107TargetSeat,
                    Motion: computedMotion10,
                    CanBeContacted: computedCanBeContacted);
            }
            // 439510/56FF40 keep Follow Me in state4 across its room legs.
            int state = routine.FollowingPlayer ? (int)CampusAiState.NativeTask4 : UsesPublicContactPursuit(routine) &&
                routine.Stage is Stage.Door or Stage.Entry or Stage.Approach or Stage.PendingRoute ? (int)CampusAiState.ContactPursuit : routine.Stage switch
                {
                    Stage.Local => (int)CampusAiState.LocalRoute,
                    Stage.Door or Stage.Entry => (int)CampusAiState.RoomTravel,
                    Stage.Approach => (int)CampusAiState.NativeTask4,
                    Stage.Acting => (int)CampusAiState.Executing,
                    Stage.Gathering or Stage.PlayerPrompt or Stage.Following or Stage.Departing or Stage.PendingRoute or
                        Stage.ContactWaiting or Stage.LinkedFacing => (int)CampusAiState.Unknown,
                    _ => (int)CampusAiState.Unknown,
                };
            //56E590/573E20 use physical mover1 and desired9999 for solo
            //wandering, independently of task1/2. Both pass4E1DC0's gates.
            bool contactableWander = routine.Plan is { Action: (int)CampusAction.None, TargetSeat: null, AboutSeat: null } &&
                routine.Stage is Stage.Local or Stage.Door or Stage.Entry && routine.Gathering is null &&
                !routine.TravelOnly && !routine.FollowingPlayer && !routine.ObservingFight &&
                location.Room is >= 0 and < PublicActivityRoomLimit && !_encounterParticipants.Contains(seat) &&
                !_manualInteractionSeats.Contains(seat);

            int computedState3 = state;
            int computedAction7 = routine.Plan.Action;
            int? computedPartnerSeat8 = routine.Plan.TargetSeat;
            int? computedControllerTargetSeat9 = routine.Plan.TargetSeat;
            int? computedMotion11 = _actors.NativeGesture(seat);
            bool? computedCanBeContacted2 = routine.PublicReactionEscape ? false : contactableWander ? true : null;

            return new(
                State: computedState3,
                Action: computedAction7,
                PartnerSeat: computedPartnerSeat8,
                ControllerTargetSeat: computedControllerTargetSeat9,
                Motion: computedMotion11,
                Flag16: routine.PublicReactionEscape,
                CanBeContacted: computedCanBeContacted2);
        }
        // 561160 initializes68 to-1. Its coupled scene-specific writers are not
        // inferred from a conversation partner, outfit or generic reservation.
        bool eligibleIdle = location.Room is >= 0 and < PublicActivityRoomLimit &&
            !IsPublicSlapRecovering(seat) && !_encounterParticipants.Contains(seat) &&
            !_manualInteractionSeats.Contains(seat);

        int? computedMotion12 = _actors.NativeGesture(seat);

        return new(
            State: (int)CampusAiState.Idle,
            Action: (int)CampusAction.None,
            Motion: computedMotion12,
            CanBeContacted: eligibleIdle);
    }

    internal void SetManualFightContext(
        int first,
        int second,
        int? firstMotion,
        int? secondMotion)
    {
        _manualAiActivities.Clear();
        _manualAiActivities[first] = new(
            State: (int)CampusAiState.Executing,
            Action: (int)CampusAction.Fight,
            PartnerSeat: second,
            ControllerTargetSeat: second,
            Motion: firstMotion,
            CanBeContacted: false);
        _manualAiActivities[second] = new(
            State: (int)CampusAiState.Executing,
            Action: (int)CampusAction.Fight,
            PartnerSeat: first,
            ControllerTargetSeat: first,
            Motion: secondMotion,
            CanBeContacted: false);
    }

    internal void SetManualConversationContext(
        int player,
        int partner,
        int action,
        int? other)
    {
        _manualAiActivities.Clear();
        _manualAiActivities[player] = new(
            State: (int)CampusAiState.Executing,
            Action: action,
            PartnerSeat: partner,
            ControllerTargetSeat: partner,
            CanBeContacted: false);
        _manualAiActivities[partner] = new(
            State: (int)CampusAiState.Executing,
            Action: action,
            PartnerSeat: player,
            ControllerTargetSeat: player,
            CanBeContacted: false);
        if (other is { } third)
        {
            _manualAiActivities[third] = new(
                State: (int)CampusAiState.Executing,
                Action: action,
                PartnerSeat: partner,
                ControllerTargetSeat: partner,
                CanBeContacted: false);
        }
    }

    internal void SetManualDismissalContext(int player)
    {
        _manualAiActivities.Clear();
        _manualAiActivities[player] = new(
            State: (int)CampusAiState.RoomTravel,
            Action: (int)CampusAction.None,
            Flag14: true,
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
