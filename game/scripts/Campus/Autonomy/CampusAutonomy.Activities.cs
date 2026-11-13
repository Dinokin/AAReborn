internal sealed partial class CampusAutonomy
{
    private readonly Dictionary<int, CampusAiActivity> _manualAiActivities = [];

    internal CampusAiActivity ReadAiActivity(int seat)
    {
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
            return new(State: 0, Action: -1, CanBeContacted: false);
        }

        if (ContactForSeat(seat) is { } contact)
        {
            bool receiver = seat == contact.Recipient;
            int contactPartner = receiver ? contact.Initiator.Seat : contact.Recipient;

            return new(
                State: contact.ControllerStarting ? 7 : receiver ? contact.RecipientInitialized ? 5 : contact.PreviousState : 6,
                Action: receiver && !contact.ControllerStarting ? contact.PreviousAction : contact.Initiator.Plan.Action,
                PartnerSeat: contactPartner,
                ControllerTargetSeat: contactPartner,
                Motion: _actors.NativeGesture(seat),
                CanBeContacted: false);
        }
        //439510 clears the operation;5775D0 enters idle0 with byte1F set.
        //The retained recovery routine is a remake timer owner, not native talk7.
        if (IsPublicSlapRecovering(seat))
        {
            return new(
                State: 0,
                Action: -1,
                Motion: _actors.NativeGesture(seat),
                CanBeContacted: false);
        }

        if (_routines.TryGetValue(seat, out var observation) && observation.ObservingFight)
        {
            return new(
                State: 4,
                Action: -1,
                PartnerSeat: observation.Plan.TargetSeat,
                ControllerTargetSeat: observation.Plan.TargetSeat,
                Motion: _actors.NativeGesture(seat),
                CanBeContacted: false,
                Flag16: true);
        }

        if (ActiveConversation(seat) is { } conversation && conversation.Plan.TargetSeat is { } partner)
        {
            // Triple role3 keeps the original selected-partner pointer.
            int linked = seat == partner ? conversation.Seat : partner;

            return new(
                State: 7,
                Action: conversation.Plan.Action,
                PartnerSeat: linked,
                ControllerTargetSeat: linked,
                Motion: _actors.NativeGesture(seat),
                CanBeContacted: false);
        }
        if (_routines.TryGetValue(seat, out var routine))
        {
            if (routine.AutomaticPartingDeparture)
            {
                return new(
                    State: 2,
                    Action: -1,
                    Motion: _actors.NativeGesture(seat),
                    CanBeContacted: false,
                    Flag14: true);
            }
            if (IsOrdinaryLink(routine) && routine.OrdinaryLink is { } link)
            {
                return new(
                    State: link.ActualTask,
                    Action: routine.Plan.Action,
                    ControllerTargetSeat: link.ControllerTarget,
                    Operation107TargetSeat: routine.Plan.Action == 107 ? routine.Plan.TargetSeat : null,
                    Motion: _actors.NativeGesture(seat),
                    CanBeContacted: location.Room is >= 0 and < 40 &&
                        !_manualInteractionSeats.Contains(seat) && !_encounterParticipants.Contains(seat));
            }
            // 439510/56FF40 keep Follow Me in state4 across its room legs.
            int state = routine.FollowingPlayer ? 4 : UsesPublicContactPursuit(routine) &&
                routine.Stage is Stage.Door or Stage.Entry or Stage.Approach or Stage.PendingRoute ? 3 : routine.Stage switch
                {
                    Stage.Local => 1,
                    Stage.Door or Stage.Entry => 2,
                    Stage.Approach => 4,
                    Stage.Acting => 7,
                    _ => -1,
                };
            //56E590/573E20 use physical mover1 and desired9999 for solo
            //wandering, independently of task1/2. Both pass4E1DC0's gates.
            bool contactableWander = routine.Plan is { Action: -1, TargetSeat: null, AboutSeat: null } &&
                routine.Stage is Stage.Local or Stage.Door or Stage.Entry && routine.Gathering is null &&
                !routine.TravelOnly && !routine.FollowingPlayer && !routine.ObservingFight &&
                location.Room is >= 0 and < 40 && !_encounterParticipants.Contains(seat) &&
                !_manualInteractionSeats.Contains(seat);

            return new(
                State: state,
                Action: routine.Plan.Action,
                PartnerSeat: routine.Plan.TargetSeat,
                ControllerTargetSeat: routine.Plan.TargetSeat,
                Motion: _actors.NativeGesture(seat),
                CanBeContacted: contactableWander ? true : null);
        }
        // 561160 initializes68 to-1. Its coupled scene-specific writers are not
        // inferred from a conversation partner, outfit or generic reservation.
        bool eligibleIdle = location.Room is >= 0 and < 40 &&
            !IsPublicSlapRecovering(seat) && !_encounterParticipants.Contains(seat) &&
            !_manualInteractionSeats.Contains(seat);

        return new(
            State: 0,
            Action: -1,
            Motion: _actors.NativeGesture(seat),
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
            State: 7,
            Action: 34,
            PartnerSeat: second,
            ControllerTargetSeat: second,
            Motion: firstMotion,
            CanBeContacted: false);
        _manualAiActivities[second] = new(
            State: 7,
            Action: 34,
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
            State: 7,
            Action: action,
            PartnerSeat: partner,
            ControllerTargetSeat: partner,
            CanBeContacted: false);
        _manualAiActivities[partner] = new(
            State: 7,
            Action: action,
            PartnerSeat: player,
            ControllerTargetSeat: player,
            CanBeContacted: false);
        if (other is { } third)
        {
            _manualAiActivities[third] = new(
                State: 7,
                Action: action,
                PartnerSeat: partner,
                ControllerTargetSeat: partner,
                CanBeContacted: false);
        }
    }

    internal void ClearManualAiContext()
    {
        _manualAiActivities.Clear();
    }

    internal void DetachAiActivitySource()
    {
        ManualPlayerMotion = null;
        if (ReferenceEquals(_social.AiActivitySource?.Target, this))
        {
            _social.AiActivitySource = null;
        }
    }
}
