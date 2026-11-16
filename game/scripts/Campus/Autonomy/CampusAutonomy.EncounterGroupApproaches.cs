internal sealed partial class CampusAutonomy
{
    private const int GroupEncounterPursuitMinimumMilliseconds = 120000;
    private const int GroupEncounterPursuitDelayChoices = 60001;

    private sealed record GroupEncounterApproach(CampusEncounterRequest Request, Routine Initiator, Routine? Recipient)
    {
        internal bool PlayerMovementStarted;
    }

    private readonly Dictionary<int, GroupEncounterApproach> _groupEncounterApproaches = [];

    internal Func<CampusEncounterRequest, bool>? StartPlayerGroupEncounterApproach
    {
        get; set;
    }

    internal Action<CampusEncounterRequest>? PlayerGroupEncounterApproachCancelled
    {
        get; set;
    }

    internal bool IsPlayerGroupEncounterApproaching
    {
        get
        {
            return IsManualPlayer(_class.PlayerSeat) && _groupEncounterApproaches.ContainsKey(_class.PlayerSeat);
        }
    }

    private void StartGroupEncounterApproach(CampusEncounterRequest request)
    {
        var plan = new NpcPlan(request.Action, request.RecipientSeat, request.Room);
        bool running = ShouldRun(request.InitiatorSeat, request.Room, plan);
        var initiator = new Routine(request.InitiatorSeat, plan, running);
        Routine? recipient = null;
        if (!IsManualPlayer(request.RecipientSeat))
        {
            var waitingPlan = new NpcPlan((int)CampusAction.None, null, request.Room);
            recipient = new Routine(request.RecipientSeat, waitingPlan, running: false)
            {
                Stage = Stage.Gathering,
            };
            _routines[request.RecipientSeat] = recipient;
            _actors.SetMotion(request.RecipientSeat, false);
        }

        var approach = new GroupEncounterApproach(request, initiator, recipient);
        _groupEncounterApproaches[request.InitiatorSeat] = approach;
        _routines[request.InitiatorSeat] = initiator;
        if (IsManualPlayer(request.InitiatorSeat))
        {
            initiator.Stage = Stage.PlayerPrompt;
            InitializeEncounterGroupApproachMotion(initiator);
            approach.PlayerMovementStarted = StartPlayerGroupEncounterApproach?.Invoke(request) == true;
        }
        else if (!PrepareLeg(initiator))
        {
            initiator.Stage = Stage.PendingRoute;
            _actors.SetMotion(
                initiator.Seat,
                false,
                action: request.Action,
                partner: request.RecipientSeat);
        }
    }

    private void ContinueEncounterGroupApproaches()
    {
        foreach (var approach in _groupEncounterApproaches.Values.ToArray())
        {
            if (IsManualPlayer(approach.Request.InitiatorSeat) && !approach.PlayerMovementStarted)
            {
                approach.PlayerMovementStarted = StartPlayerGroupEncounterApproach?.Invoke(approach.Request) == true;
            }
        }
    }

    private bool IsEncounterGroupApproach(Routine routine)
    {
        return _groupEncounterApproaches.TryGetValue(routine.Seat, out var approach) && approach.Initiator == routine;
    }

    private bool InitializeEncounterGroupApproachMotion(Routine routine)
    {
        if (!IsEncounterGroupApproach(routine))
        {
            return false;
        }

        if (!routine.PublicPursuitInitialized)
        {
            routine.PublicPursuitLimitMilliseconds = GroupEncounterPursuitMinimumMilliseconds + Draw() % GroupEncounterPursuitDelayChoices;
            routine.PublicPursuitElapsedMilliseconds = 0;
            routine.PublicPursuitInitialized = true;
        }

        return true;
    }

    private bool BeginEncounterGroupPairContact(Routine routine)
    {
        var approach = _groupEncounterApproaches[routine.Seat];
        var request = approach.Request;
        if (_publicContacts.TryGetValue(routine, out var existing))
        {
            if (existing.ControllerStarting)
            {
                CompleteGroupEncounterApproach(approach);
            }

            return true;
        }

        if (!TryTargetLocation(request.InitiatorSeat, out var first) ||
            !TryTargetLocation(request.RecipientSeat, out var second))
        {
            return false;
        }

        bool reached = HasReachedContactTarget(
            routine,
            first,
            second,
            0);
        if (!reached)
        {
            return PrepareLeg(routine);
        }

        if (IsManualPlayer(request.InitiatorSeat) || IsManualPlayer(request.RecipientSeat))
        {
            CompleteGroupEncounterApproach(approach);
        }
        else
        {
            var previous = ReadAiActivity(request.RecipientSeat);
            var contact = new PublicContact(routine, request.RecipientSeat, previous);
            _publicContacts[routine] = contact;
            if (approach.Recipient is { } recipient)
            {
                RemoveGroupEncounterApproachRoutine(recipient);
            }

            routine.Points.Clear();
            routine.MotionPending = false;
            routine.Stage = Stage.ContactWaiting;
            _actors.SetMotion(
                routine.Seat,
                false,
                action: request.Action,
                partner: request.RecipientSeat);
            var facing = Face(first.Pose, second.Pose.Origin);
            _actors.Move(routine.Seat, first.Room, facing);
        }

        return true;
    }

    internal bool CompletePlayerGroupEncounterApproach(int recipient)
    {
        if (!_groupEncounterApproaches.TryGetValue(_class.PlayerSeat, out var approach) ||
            approach.Request.RecipientSeat != recipient)
        {
            return false;
        }

        CompleteGroupEncounterApproach(approach);

        return true;
    }

    private void CompleteGroupEncounterApproach(GroupEncounterApproach approach)
    {
        _groupEncounterApproaches.Remove(approach.Request.InitiatorSeat);
        RemoveGroupEncounterApproachRoutine(approach.Initiator);
        if (approach.Recipient is { } recipient)
        {
            RemoveGroupEncounterApproachRoutine(recipient);
        }

        if (EncountersReady is { } ready)
        {
            CampusEncounterRequest[] requests = [approach.Request];
            ready(requests);
        }
    }

    private void RemoveGroupEncounterApproachRoutine(Routine routine)
    {
        if (_routines.GetValueOrDefault(routine.Seat) == routine)
        {
            _routines.Remove(routine.Seat);
            _actors.SetMotion(routine.Seat, false);
        }
    }

    private void CancelEncounterGroupApproach(Routine routine)
    {
        var approach = _groupEncounterApproaches.Values.FirstOrDefault(
            candidate => candidate.Initiator == routine || candidate.Recipient == routine);
        if (approach is null)
        {
            return;
        }

        _groupEncounterApproaches.Remove(approach.Request.InitiatorSeat);
        PlayerGroupEncounterApproachCancelled?.Invoke(approach.Request);
        var partner = approach.Initiator == routine ? approach.Recipient : approach.Initiator;
        if (partner is not null && _routines.GetValueOrDefault(partner.Seat) == partner)
        {
            RemoveGroupEncounterApproachRoutine(partner);
            _ready[partner.Seat] = _clock + IdleDelay(partner.Seat);
        }
    }

    private void ResetEncounterGroupApproaches()
    {
        foreach (var approach in _groupEncounterApproaches.Values.ToArray())
        {
            PlayerGroupEncounterApproachCancelled?.Invoke(approach.Request);
            _publicContacts.Remove(approach.Initiator);
            RemoveGroupEncounterApproachRoutine(approach.Initiator);
            if (approach.Recipient is { } recipient)
            {
                RemoveGroupEncounterApproachRoutine(recipient);
            }
        }

        _groupEncounterApproaches.Clear();
    }

    private CampusAiActivity? ReadEncounterGroupApproachActivity(int seat)
    {
        foreach (var approach in _groupEncounterApproaches.Values)
        {
            bool first = approach.Request.InitiatorSeat == seat;
            if (!first && approach.Request.RecipientSeat != seat)
            {
                continue;
            }

            if (_publicContacts.TryGetValue(approach.Initiator, out var contact))
            {
                int state = contact.ControllerStarting ? (int)CampusAiState.Executing : first ? (int)CampusAiState.ContactInitiator : contact.RecipientInitialized ? (int)CampusAiState.ContactRecipient : contact.PreviousState;
                int action = first || contact.ControllerStarting ? approach.Request.Action : contact.PreviousAction;
                int partner = first ? approach.Request.RecipientSeat : approach.Request.InitiatorSeat;

                int computedState = state;
                int computedAction = action;
                int? computedPartnerSeat = partner;
                int? computedControllerTargetSeat = partner;
                int? computedMotion = _actors.NativeGesture(seat);

                return new CampusAiActivity(
                    State: computedState,
                    Action: computedAction,
                    PartnerSeat: computedPartnerSeat,
                    ControllerTargetSeat: computedControllerTargetSeat,
                    Motion: computedMotion,
                    CanBeContacted: false,
                    Flag32: true);
            }

            int computedState2 = first ? (int)CampusAiState.ContactPursuit : (int)CampusAiState.Unknown;
            int computedAction2 = first ? approach.Request.Action : (int)CampusAction.None;
            int? computedControllerTargetSeat2 = first ? approach.Request.RecipientSeat : null;
            int? computedMotion2 = _actors.NativeGesture(seat);

            return new CampusAiActivity(
                State: computedState2,
                Action: computedAction2,
                ControllerTargetSeat: computedControllerTargetSeat2,
                Motion: computedMotion2,
                CanBeContacted: false,
                Flag32: true);
        }

        return null;
    }
}
