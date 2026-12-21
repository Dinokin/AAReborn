using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using Godot;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int GroupEncounterPursuitMinimumMilliseconds = 120000;
    private const int GroupEncounterPursuitDelayChoices = 60001;

    private readonly Dictionary<int, GroupEncounterApproach> _groupEncounterApproaches = [];

    internal Func<CampusEncounterRequest, bool>? StartPlayerGroupEncounterApproach { get; set; }

    internal Action<CampusEncounterRequest>? PlayerGroupEncounterApproachCancelled { get; set; }

    private void StartGroupEncounterApproach(CampusEncounterRequest request)
    {
        var plan = new NpcPlan(request.ActionId, request.RecipientSeat, request.EncounterRoom);
        bool running = ShouldRun(request.InitiatorSeat, request.EncounterRoom, plan);
        var initiator = new Routine(request.InitiatorSeat, plan, running);
        Routine? recipient = null;

        if (!IsManualPlayer(request.RecipientSeat))
        {
            var recipientWaitingPlan = new NpcPlan((int)CampusAction.None, null, request.EncounterRoom);

            recipient = new Routine(request.RecipientSeat, recipientWaitingPlan, false)
            {
                Stage = RoutineStage.Gathering
            };

            _routines[request.RecipientSeat] = recipient;
            _world.SetMotion(request.RecipientSeat, new CampusActorMotion(false));
        }

        var approach = new GroupEncounterApproach(request, initiator, recipient);
        _groupEncounterApproaches[request.InitiatorSeat] = approach;
        _routines[request.InitiatorSeat] = initiator;

        if (IsManualPlayer(request.InitiatorSeat))
        {
            initiator.Stage = RoutineStage.PlayerPrompt;
            InitializeEncounterGroupApproachMotion(initiator);
            approach.PlayerMovementStarted = StartPlayerGroupEncounterApproach?.Invoke(request) == true;
        }
        else if (!PrepareLeg(initiator))
        {
            initiator.Stage = RoutineStage.PendingRoute;

            _world.SetMotion(initiator.Seat, new CampusActorMotion(false)
            {
                Action = request.ActionId,
                Partner = request.RecipientSeat
            });
        }
    }

    private void ContinueEncounterGroupApproaches()
    {
        foreach (GroupEncounterApproach approach in _groupEncounterApproaches.Values.ToArray())
        {
            if (IsManualPlayer(approach.Request.InitiatorSeat) && !approach.PlayerMovementStarted)
                approach.PlayerMovementStarted = StartPlayerGroupEncounterApproach?.Invoke(approach.Request) == true;
        }
    }

    private bool IsEncounterGroupApproach(Routine routine) => _groupEncounterApproaches.TryGetValue(routine.Seat, out GroupEncounterApproach? approach) && approach.Initiator == routine;

    private bool InitializeEncounterGroupApproachMotion(Routine routine)
    {
        if (!IsEncounterGroupApproach(routine))
            return false;

        if (!routine.PublicPursuitInitialized)
        {
            routine.PublicPursuitLimitMilliseconds = GroupEncounterPursuitMinimumMilliseconds + _draw() % GroupEncounterPursuitDelayChoices;
            routine.PublicPursuitElapsedMilliseconds = 0;
            routine.PublicPursuitInitialized = true;
        }

        return true;
    }

    private bool BeginEncounterGroupPairContact(Routine routine)
    {
        GroupEncounterApproach approach = _groupEncounterApproaches[routine.Seat];
        CampusEncounterRequest request = approach.Request;

        if (_publicContacts.TryGetValue(routine, out PublicContact? existing))
        {
            if (existing.ControllerStarting)
                CompleteGroupEncounterApproach(approach);

            return true;
        }

        if (!TryTargetLocation(request.InitiatorSeat, out CampusActorLocation initiatorLocation) || !TryTargetLocation(request.RecipientSeat, out CampusActorLocation recipientLocation))
            return false;

        bool reached = HasReachedContactTarget(routine, initiatorLocation, recipientLocation, 0);

        if (!reached)
            return PrepareLeg(routine);

        if (IsManualPlayer(request.InitiatorSeat) || IsManualPlayer(request.RecipientSeat))
        {
            CompleteGroupEncounterApproach(approach);
        }
        else
        {
            CampusAiActivity previousRecipientActivity = ReadAiActivity(request.RecipientSeat);
            var contact = new PublicContact(routine, request.RecipientSeat, previousRecipientActivity);
            _contactsChanged = true;
            _publicContacts[routine] = contact;

            if (approach.Recipient is { } recipient)
                RemoveGroupEncounterApproachRoutine(recipient);

            routine.Points.Clear();
            routine.MotionPending = false;
            routine.Stage = RoutineStage.ContactWaiting;

            _world.SetMotion(routine.Seat, new CampusActorMotion(false)
            {
                Action = request.ActionId,
                Partner = request.RecipientSeat
            });

            Transform3D facing = Face(initiatorLocation.Pose, recipientLocation.Pose.Origin);
            _world.Move(routine.Seat, initiatorLocation.Room, facing);
        }

        return true;
    }

    internal void CompletePlayerGroupEncounterApproach(int recipient)
    {
        if (!_groupEncounterApproaches.TryGetValue(_class.PlayerSeat, out GroupEncounterApproach? approach) || approach.Request.RecipientSeat != recipient)
            return;

        CompleteGroupEncounterApproach(approach);
    }

    private void CompleteGroupEncounterApproach(GroupEncounterApproach approach)
    {
        _groupEncounterApproaches.Remove(approach.Request.InitiatorSeat);
        RemoveGroupEncounterApproachRoutine(approach.Initiator);

        if (approach.Recipient is { } recipient)
            RemoveGroupEncounterApproachRoutine(recipient);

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
            _world.SetMotion(routine.Seat, new CampusActorMotion(false));
        }
    }

    private void CancelEncounterGroupApproach(Routine routine)
    {
        GroupEncounterApproach? approach = _groupEncounterApproaches.Values.FirstOrDefault(candidate => candidate.Initiator == routine || candidate.Recipient == routine);

        if (approach is null)
            return;

        _groupEncounterApproaches.Remove(approach.Request.InitiatorSeat);
        PlayerGroupEncounterApproachCancelled?.Invoke(approach.Request);
        Routine? partner = approach.Initiator == routine ? approach.Recipient : approach.Initiator;

        if (partner is not null && _routines.GetValueOrDefault(partner.Seat) == partner)
        {
            RemoveGroupEncounterApproachRoutine(partner);
            _ready[partner.Seat] = Clock + IdleDelay(partner.Seat);
        }
    }

    private void ResetEncounterGroupApproaches()
    {
        foreach (GroupEncounterApproach approach in _groupEncounterApproaches.Values.ToArray())
        {
            PlayerGroupEncounterApproachCancelled?.Invoke(approach.Request);
            _contactsChanged = true;
            _publicContacts.Remove(approach.Initiator);
            RemoveGroupEncounterApproachRoutine(approach.Initiator);

            if (approach.Recipient is { } recipient)
                RemoveGroupEncounterApproachRoutine(recipient);
        }

        _groupEncounterApproaches.Clear();
    }

    private CampusAiActivity? ReadEncounterGroupApproachActivity(int actorSeat)
    {
        foreach (GroupEncounterApproach approach in _groupEncounterApproaches.Values)
        {
            bool isInitiator = approach.Request.InitiatorSeat == actorSeat;

            if (!isInitiator && approach.Request.RecipientSeat != actorSeat)
                continue;

            if (_publicContacts.TryGetValue(approach.Initiator, out PublicContact? contact))
            {
                int contactAiState = contact.ControllerStarting ? (int)CampusAiState.Executing : isInitiator ? (int)CampusAiState.ContactInitiator : contact.RecipientInitialized ? (int)CampusAiState.ContactRecipient : contact.RecipientPreviousAiState;
                int contactActionId = isInitiator || contact.ControllerStarting ? approach.Request.ActionId : contact.RecipientPreviousActionId;
                int partner = isInitiator ? approach.Request.RecipientSeat : approach.Request.InitiatorSeat;

                int? contactGesture = _world.NativeGesture(actorSeat);

                return new CampusAiActivity(contactAiState, contactActionId, partner, partner, contactGesture, CanBeContacted: false, HasGroupEncounterPairContext: true);
            }

            int approachAiState = isInitiator ? (int)CampusAiState.ContactPursuit : (int)CampusAiState.Unknown;
            int approachActionId = isInitiator ? approach.Request.ActionId : (int)CampusAction.None;
            int? approachControllerTargetSeat = isInitiator ? approach.Request.RecipientSeat : null;
            int? approachGesture = _world.NativeGesture(actorSeat);

            return new CampusAiActivity(approachAiState, approachActionId, ControllerTargetSeat: approachControllerTargetSeat, GestureId: approachGesture, CanBeContacted: false, HasGroupEncounterPairContext: true);
        }

        return null;
    }

    private sealed record GroupEncounterApproach(CampusEncounterRequest Request, Routine Initiator, Routine? Recipient)
    {
        internal bool PlayerMovementStarted;
    }
}