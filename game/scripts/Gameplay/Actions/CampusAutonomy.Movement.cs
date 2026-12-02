using Godot;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    internal bool IsApproachingPlayerConversation(int seat)
    {
        return _routines.TryGetValue(seat, out var routine) && routine is { Stage: RoutineStage.Approach, Plan.TargetSeat: { } partner } && IsManualPlayer(partner);
    }

    private bool PrepareLeg(Routine routine)
    {
        if (IsOrdinaryLink(routine))
        {
            return PrepareOrdinaryLink(routine);
        }

        if (_world.Location(routine.Seat) is not { } location)
        {
            return false;
        }

        var plan = routine.Plan;
        int destination = plan.Room;
        bool leaving = !plan.TargetSeat.HasValue && plan.Room is AutomaticMaleHomeRoom or AutomaticFemaleHomeRoom;
        if (leaving)
        {
            destination = (int)CampusRoom.Station;
        }

        Vector3 targetPoint = default;
        if (plan.TargetSeat is { } targetSeat)
        {
            if (!TryTargetLocation(targetSeat, out var targetLocation))
            {
                return false;
            }

            destination = targetLocation.Room;
            targetPoint = targetLocation.Pose.Origin;
        }

        var startPosition = location.Pose.Origin;
        if (location.Room != destination)
        {
            if (routine.FollowsActivityLeader && plan.Action is (int)CampusAction.GoHome or PromisedDateAction && location.Room == (int)CampusRoom.Station && destination == plan.Room)
                return QueueLeg(routine, RoutineStage.Departing, _world.Routes.PathToStationExit(startPosition, destination, StationTransferVariant));

            var route = _world.Routes.GetRoute(location.Room, destination);
            if (route.Count < 2)
            {
                return false;
            }

            routine.NextRoom = route[1];
            var path = _world.Routes.PathToDoor(
                location.Room,
                startPosition,
                routine.NextRoom);
            routine.ExitFrame = path.ExitFrame;

            return routine.ExitFrame is not null && QueueLeg(routine, RoutineStage.Door, path.Points);
        }

        if (plan.TargetSeat.HasValue)
        {
            float clearance = routine.TracksLeader ? FollowPathClearance : ConversationSpacing;
            var points = ApproachPath(
                location.Room,
                startPosition,
                targetPoint,
                clearance);

            bool queued = QueueLeg(routine, RoutineStage.Approach, points);
            if (queued && points.Length != 0 && plan.TargetSeat is { } partner && IsManualPlayer(partner) &&
                !routine.TracksLeader && !routine.ObservingFight && routine.Gathering is null && !IsPairedActivity(plan.Action) && !CampusGroupRules.Supports(plan.Action) &&
                plan.Action is not (TogetherForeverAction or MurderAction or PregnancyRevealAction))
                PlayerConversationApproaching?.Invoke(routine.Seat);

            return queued;
        }

        if (routine.TravelOnly)
        {
            Finish(routine);

            return true;
        }

        if (leaving)
        {
            IReadOnlyList<Vector3> stationExitPath = _world.Routes.PathToStationExit(startPosition, plan.Room, StationTransferVariant);

            return QueueLeg(routine, RoutineStage.Departing, stationExitPath);
        }

        if (routine.Gathering is { } gathering)
        {
            if (gathering.ActionId == (int)CampusAction.SpecialDoorEncounter)
            {
                // 4E1590 sends the initiator to the private exit after reaching the public staging room.
                int privateRoom = (int)CampusSpecialDoorRules.PrivateRoom((CampusRoom)location.Room);

                return QueueLeg(routine, RoutineStage.Departing, _world.Routes.PathToSpecialDoor(location.Room, startPosition, privateRoom));
            }
            // A group room command at its destination is consumed by 573E20 without a new path.
            WaitAtDestination(routine);

            return true;
        }
        if (IsPairedActivity(plan.Action) || CampusGroupRules.Supports(plan.Action))
        {
            return false;
        }

        if (!PrepareLocalLeg(routine, location.Room, startPosition))
            routine.Stage = RoutineStage.PendingIdle; // 56E590 requests idle when no local point is available.

        return true;
    }

    private static bool UsesGroupRoomPlacement(Gathering? gathering)
    {
        return gathering?.Group is { } group && CampusGroupRules.UsesRoomArrival(group.ActionId);
    }

    private static bool UsesPairedRoomPlacement(int action)
    {
        return (CampusAction)action is >= CampusAction.StudyTogether and <= CampusAction.DoClubActivity or
            CampusAction.GoToClass or CampusAction.HaveLunch or CampusAction.TakeRest;
    }

    private static bool UsesActivityRoomPlacement(Gathering? gathering)
    {
        return UsesGroupRoomPlacement(gathering) || gathering is { ActionId: (int)CampusAction.GatherAround } ||
            gathering is { Group: null } && UsesPairedRoomPlacement(gathering.ActionId);
    }

    private Vector3[] ApproachPath(
        int room,
        Vector3 startPosition,
        Vector3 targetPosition,
        float clearance)
    {
        var points = _world.Routes.PathToClassmate(room, startPosition, targetPosition).ToArray();
        if (points.Length == 0)
        {
            return points;
        }

        var previousWaypoint = points.Length > 1 ? points[^2] : startPosition;
        var endpoint = points[^1];
        float lastSegmentLength = FlatDistance(previousWaypoint, endpoint);
        if (lastSegmentLength > clearance)
        {
            float retainedFraction = 1 - clearance / lastSegmentLength;
            points[^1] = previousWaypoint.Lerp(endpoint, retainedFraction);
        }
        else
        {
            points[^1] = previousWaypoint;
        }

        return points;
    }

    private bool PrepareLocalLeg(
        Routine routine,
        int room,
        Vector3 startPosition,
        Vector3? inward = null)
    {
        return QueueLeg(routine, RoutineStage.Local, FindLocalRoomPath(routine.Seat, room, startPosition, inward));
    }

    internal IReadOnlyList<Vector3> PlanPlayerRoomWalk()
    {
        var location = _callbacks.PlayerLocation();

        return FindLocalRoomPath(_class.PlayerSeat, location.Room, location.Pose.Origin);
    }

    private IReadOnlyList<Vector3> FindLocalRoomPath(int seat, int room, Vector3 startPosition, Vector3? inward = null)
    {
        if (_world.ReserveRoomPoint(seat, room, _draw) is not { } anchor)
            return [];

        var path = _world.Routes.PathToRoomPoint(room, inward ?? startPosition, anchor);

        return inward is { } entryPoint && path.Count > 0 ? [entryPoint, .. path] : path;
    }

    private bool QueueLeg(Routine routine, RoutineStage nextStage, IReadOnlyList<Vector3> points)
    {
        if (points.Count == 0)
        {
            return false;
        }
        // 56E590/56F6C0 start the local movement deadline before 5754F0
        // selects locomotion. Arrival can finish this state before the timeout.
        if (nextStage == RoutineStage.Local || nextStage == RoutineStage.Departing && routine.Plan.Room == (int)CampusRoom.Station &&
            routine.Gathering is { } gathering && (UsesNpcPairStationExit(gathering) || CampusGroupRules.IsOuting(gathering.ActionId)))
        {
            routine.LocalDeadline = _clock + LocalRouteMinimumSeconds + _draw() % LocalRouteDelayChoices / CampusMillisecondsPerSecond;
        }
        else
        {
            routine.LocalDeadline = 0;
        }

        routine.AnimationRate = AnimationRate(routine);
        bool groupApproach = InitializeEncounterGroupApproachMotion(routine);
        if (routine.ObservingFight)
        {
            InitializePublicFightObservationMotion(routine);
        }
        else if (UsesPublicContactPursuit(routine))
        {
            InitializePublicContactPursuit(routine);
        }
        else if (!groupApproach && nextStage == RoutineStage.Approach && routine.Stage != RoutineStage.Approach && !routine.TracksLeader)
        {
            // 56FF40 initializes both state4 timers AFTER5754F0 locomotion setup.
            // A path refresh inside that state must retain the existing clocks.
            routine.ApproachFollowMilliseconds = ApproachFollowMinimumMilliseconds + _draw() % ApproachFollowDelayChoices;
            routine.ApproachWaitMilliseconds = ApproachWaitMinimumMilliseconds + _draw() % ApproachWaitDelayChoices;
        }

        Queue(routine, nextStage, points);

        return true;
    }

    private void Queue(Routine routine, RoutineStage nextStage, IReadOnlyList<Vector3> points, bool publishMovement = true)
    {
        routine.Stage = nextStage;
        routine.MotionAdvanced = false;
        foreach (var point in points)
        {
            routine.Points.Enqueue(point);
        }

        if (publishMovement)
        {
            var location = _world.Location(routine.Seat).GetValueOrDefault();
            bool moving = points.Any(
                point => FlatDistance(location.Pose.Origin, point) > MovementFacingTolerance);
            SetMovementMotion(routine, moving);
        }
    }

    private void SetMovementMotion(Routine routine, bool moving)
    {
        if (!moving && _world.NativeGesture(routine.Seat) is not null)
        {
            return;
        }

        bool running = moving && routine.Running;
        int partner = routine.Gathering?.Partner(routine.Seat) ?? NoActivitySeat;
        float animationRate = routine.AnimationRate * MovementScaleFor(routine.Seat);
        _world.SetMotion(routine.Seat, new(moving, running)
        {
            Action = routine.MotionActionId,
            Partner = partner,
            Rate = animationRate
        });
    }

    private void StopRouteMotion(Routine routine)
    {
        routine.MotionPending = false;
        var motion = _world.Motion(routine.Seat);
        if (motion.Walking || motion.Running)
            _world.SetMotion(routine.Seat, motion with { Walking = false, Running = false });
    }

    private void UpdateActionMotion(double delta)
    {
        UpdatePairedRoutines();

        ContinueEncounterGroupApproaches();
        CompleteGatherings();
        // 55BA10 advances controller geometry in roster order before observation.
        // Paired controllers have already advanced; movement handlers run later
        // in shuffled order.
        foreach (int actorSeat in _class.Roster.Keys)
        {
            AdvancePublicContactMotion(actorSeat);
            if (_routines.TryGetValue(actorSeat, out var routine) && !FinishModuleCancellation(routine))
            {
                if (!IsManualRoutineHeld(routine))
                {
                    if (routine.GroupProposalTurn is { Progress: < 1 } turn && _world.Location(actorSeat) is { } attendee)
                        AdvanceLookOnlyTurn(turn, actorSeat, attendee);
                    else
                        AdvanceMotion(routine, (float)delta * MovementScaleFor(actorSeat));
                }
                else if (!_manualInteractionSeats.Contains(actorSeat) && routine.Stage is RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Approach or RoutineStage.Local or RoutineStage.Departing)
                {
                    SetMovementMotion(routine, false);
                }
            }
        }
        ObservePublicReactions();
    }
}
