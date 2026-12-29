using AAReborn.Characters;
using AAReborn.Gameplay.Actions.Activities;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const float ConversationSpacing = CampusPlayerTravel.ConversationDistance;
    private const int ApproachFollowMinimumMilliseconds = 15000;
    private const int ApproachFollowDelayChoices = 5001;
    private const int ApproachWaitMinimumMilliseconds = 20000;
    private const int ApproachWaitDelayChoices = 10001;
    private const int MovementMinimumLimitMilliseconds = 30000;
    private const int MovementLimitChoices = 20001;
    private const float FollowContactDistance = 5.51f;
    private const float FollowPathClearance = 5.52f;
    private const float FollowMaximumMatchingDistance = 13;
    private const double LocalRouteMinimumSeconds = 25;
    private const int LocalRouteDelayChoices = 5001;
    private const float MovementFacingTolerance = .001f;
    private const int NextRoomIndex = 1;
    private const int FollowingRoomIndex = 2;

    internal bool IsChangingRooms(int actorSeat) => _routines.TryGetValue(actorSeat, out Routine? routine) && routine.Stage is RoutineStage.Door or RoutineStage.RoomEntry;

    internal uint ApproachingRoomSeats(int room)
    {
        uint arrivals = 0;

        foreach ((int seat, Routine routine) in _routines)
        {
            if (routine.Stage == RoutineStage.Door && routine.NextRoom == room && seat != _class.PlayerSeat)
                arrivals |= 1u << seat;
        }

        return arrivals;
    }

    internal bool IsApproachingPlayerConversation(int seat) => _routines.TryGetValue(seat, out Routine? routine) && routine is { Stage: RoutineStage.Approach, Plan.TargetSeat: { } partner } && IsManualPlayer(partner);

    private bool PrepareLeg(Routine routine)
    {
        if (IsOrdinaryLink(routine))
            return PrepareOrdinaryLink(routine);

        if (_world.Location(routine.Seat) is not { } location)
            return false;

        NpcPlan plan = routine.Plan;
        int destination = plan.Room;
        bool leaving = !plan.TargetSeat.HasValue && plan.Room is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome;

        if (leaving)
            destination = (int)CampusRoom.Station;

        Vector3 targetPoint = default;

        if (plan.TargetSeat is { } targetSeat)
        {
            if (!TryTargetLocation(targetSeat, out CampusActorLocation targetLocation))
                return false;

            destination = targetLocation.Room;
            targetPoint = targetLocation.Pose.Origin;
        }

        Vector3 startPosition = location.Pose.Origin;

        if (location.Room != destination)
        {
            if (routine.FollowsActivityLeader && plan.Action is (int)CampusAction.GoHome or (int)CampusAction.PromisedDate && location.Room == (int)CampusRoom.Station && destination == plan.Room)
                return QueueLeg(routine, RoutineStage.Departing, _world.Routes.PathToStationExit(startPosition, destination, StationTransferVariant));

            return QueueDoorLeg(routine, location, destination);
        }

        if (plan.TargetSeat.HasValue)
        {
            float clearance = routine.TracksLeader ? FollowPathClearance : ConversationSpacing;
            Vector3[] points = ApproachPath(location.Room, startPosition, targetPoint, clearance);

            bool queued = QueueLeg(routine, RoutineStage.Approach, points);

            if (queued && points.Length != 0 && plan.TargetSeat is { } partner && IsManualPlayer(partner) && !routine.TracksLeader && !routine.ObservingFight && routine.Gathering is null && !IsPairedActivity(plan.Action) && !CampusGroupRules.Supports(plan.Action) && plan.Action is not ((int)CampusAction.TogetherForever or (int)CampusAction.Murder or (int)CampusAction.RevealPregnancy))
                PlayerConversationApproaching?.Invoke(routine.Seat, plan.Action);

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
                var privateRoom = (int)CampusRoomRules.PrivateRoom((CampusRoom)location.Room);

                return QueueLeg(routine, RoutineStage.Departing, _world.Routes.PathToSpecialDoor(location.Room, startPosition, privateRoom));
            }

            // A group room command at its destination is consumed by 573E20 without a new path.
            WaitAtDestination(routine);

            return true;
        }

        if (IsPairedActivity(plan.Action) || CampusGroupRules.Supports(plan.Action))
            return false;

        if (!PrepareLocalLeg(routine, location.Room, startPosition))
            routine.Stage = RoutineStage.PendingIdle; // 56E590 requests idle when no local point is available.

        return true;
    }

    private static bool UsesGroupRoomPlacement(Gathering? gathering) => gathering?.Group is { } group && CampusGroupRules.UsesRoomArrival(group.ActionId);

    private static bool UsesPairedRoomPlacement(int action) => (CampusAction)action is >= CampusAction.StudyTogether and <= CampusAction.DoClubActivity or CampusAction.GoToClass or CampusAction.HaveLunch or CampusAction.TakeRest;

    private static bool UsesActivityRoomPlacement(Gathering? gathering) => UsesGroupRoomPlacement(gathering) || gathering is { ActionId: (int)CampusAction.GatherAround } || (gathering is { Group: null } && UsesPairedRoomPlacement(gathering.ActionId));

    private Vector3[] ApproachPath(int room, Vector3 startPosition, Vector3 targetPosition, float clearance)
    {
        Vector3[] points = _world.Routes.PathToClassmate(room, startPosition, targetPosition);

        if (points.Length == 0)
            return points;

        Vector3 previousWaypoint = points.Length > 1 ? points[^2] : startPosition;
        Vector3 endpoint = points[^1];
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

    private bool PrepareLocalLeg(Routine routine, int room, Vector3 startPosition, Vector3? inward = null) => QueueLeg(routine, RoutineStage.Local, FindLocalRoomPath(routine.Seat, room, startPosition, inward));

    internal IReadOnlyList<Vector3> PlanPlayerRoomWalk()
    {
        CampusActorLocation location = _callbacks.PlayerLocation();

        return FindLocalRoomPath(_class.PlayerSeat, location.Room, location.Pose.Origin);
    }

    private IReadOnlyList<Vector3> FindLocalRoomPath(int seat, int room, Vector3 startPosition, Vector3? inward = null)
    {
        if (_world.ReserveRoomPoint(seat, room, _draw) is not { } anchor)
            return [];

        IReadOnlyList<Vector3> path = _world.Routes.PathToRoomPoint(room, inward ?? startPosition, anchor);

        return inward is { } entryPoint && path.Count > 0
            ?
            [
                entryPoint,
                .. path
            ]
            : path;
    }

    private bool QueueDoorLeg(Routine routine, CampusActorLocation location, int destination)
    {
        IReadOnlyList<int> route = _world.Routes.GetRoute(location.Room, destination);

        if (route.Count <= NextRoomIndex)
            return false;

        routine.NextRoom = route[NextRoomIndex];
        CampusDoorPath path = _world.Routes.PathToDoor(location.Room, location.Pose.Origin, routine.NextRoom);
        routine.ExitFrame = path.ExitFrame;

        if (routine.ExitFrame is null || !QueueLeg(routine, RoutineStage.Door, path.Points))
            return false;

        // PathToDoor already read the next room's reciprocal anchor. The following door needs its own.
        if (route.Count > FollowingRoomIndex)
            _world.Routes.AnticipateNavigation?.Invoke(route[FollowingRoomIndex]);

        return true;
    }

    private bool QueueLeg(Routine routine, RoutineStage nextStage, IReadOnlyList<Vector3> points)
    {
        if (points.Count == 0)
            return false;

        // 56E590/56F6C0 start the local movement deadline before 5754F0
        // selects locomotion. Arrival can finish this state before the timeout.
        if (nextStage == RoutineStage.Local || (nextStage == RoutineStage.Departing && routine.Plan.Room == (int)CampusRoom.Station && routine.Gathering is { } gathering && (UsesNpcPairStationExit(gathering) || CampusGroupRules.IsOuting(gathering.ActionId))))
            routine.LocalDeadline = Clock + LocalRouteMinimumSeconds + _draw() % LocalRouteDelayChoices / CampusMillisecondsPerSecond;
        else
            routine.LocalDeadline = 0;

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

        Vector3 origin = publishMovement ? _world.Location(routine.Seat).GetValueOrDefault().Pose.Origin : default;
        var moving = false;

        for (var index = 0; index < points.Count; index++)
        {
            Vector3 point = points[index];
            routine.EnqueueWaypoint(point);

            if (publishMovement && !moving)
                moving = FlatDistance(origin, point) > MovementFacingTolerance;
        }

        if (publishMovement)
            SetMovementMotion(routine, moving);
    }

    private void SetMovementMotion(Routine routine, bool moving)
    {
        if (!moving && _world.NativeGesture(routine.Seat) is not null)
            return;

        bool running = moving && routine.Running;
        int partner = routine.Gathering?.Partner(routine.Seat) ?? NoActivitySeat;
        float animationRate = routine.AnimationRate * MovementScaleFor(routine.Seat);

        _world.SetMotion(routine.Seat, new CampusActorMotion(moving, running)
        {
            Action = routine.MotionActionId,
            Partner = partner,
            Rate = animationRate
        });
    }

    private void StopRouteMotion(Routine routine)
    {
        routine.MotionPending = false;
        CampusActorMotion motion = _world.Motion(routine.Seat);

        if (motion.Walking || motion.Running)
            _world.SetMotion(routine.Seat, motion with
            {
                Walking = false,
                Running = false
            });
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

            if (_routines.TryGetValue(actorSeat, out Routine? routine) && !FinishModuleCancellation(routine))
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

    private void CompleteDeparture(Routine routine, Transform3D pose)
    {
        _world.Move(routine.Seat, routine.Plan.Room, pose);

        if (FinishModuleCancellation(routine))
            return;

        if (routine.Gathering is not null)
            WaitAtDestination(routine);
        else
            Finish(routine);
    }

    private bool ContinueDoorMovement(Routine routine, CampusActorLocation location)
    {
        if (_world.Routes.Crossing(location.Room, routine.NextRoom, routine.ExitFrame!) is { } spawn)
        {
            _world.Move(routine.Seat, routine.NextRoom, spawn);

            if (FinishModuleCancellation(routine))
                return true;

            if (routine.NextRoom == routine.Plan.Room)
            {
                routine.PublicReactionEscape = false;

                if (routine is { TravelOnly: true, Plan.Action: (int)CampusAction.GoAway })
                {
                    // 5A8670 releases GetOut on room entry, while 574B80 queues independent local movement.
                    routine.TravelOnly = false;

                    routine.Plan = routine.Plan with
                    {
                        Action = (int)CampusAction.None
                    };

                    routine.MotionActionId = (int)CampusAction.None;
                }
            }

            // 574F83 leaves state 4 tracking its target after the doorway crossing.
            if (routine.TracksLeader)
            {
                routine.Stage = RoutineStage.Following;

                return true;
            }

            // 574B80 requests local1 immediately at the final room.
            if (routine.NextRoom == routine.Plan.Room && routine.Plan.TargetSeat is null && !routine.TravelOnly && (UsesActivityRoomPlacement(routine.Gathering) || (routine.Gathering is null && routine.Plan.Action is (int)CampusAction.None or (int)CampusAction.ChangeClothes or >= (int)CampusAction.TrainIntelligence and <= (int)CampusAction.TrainClubAbility)))
            {
                if (PrepareLocalLeg(routine, routine.NextRoom, spawn.Origin))
                    return true;

                if (UsesActivityRoomPlacement(routine.Gathering))
                    WaitAtDestination(routine);
                else
                    EndMovement(routine);

                return true;
            }

            if (PrepareLeg(routine))
            {
                //574B80 returns to572A40 in the same task pass, after perception
                //was sampled without the arriving actor in the destination room.
                if (routine.Stage == RoutineStage.Approach && UsesPublicContactPursuit(routine) && routine.Plan.TargetSeat is { } targetSeat && _world.Location(routine.Seat) is { } entered && TryTargetLocation(targetSeat, out CampusActorLocation recipient) && HasReachedContactTarget(routine, entered, recipient))
                    return BeginContactOrActivity(routine);

                return true;
            }
        }

        return false;
    }

    private bool ContinueApproachMovement(Routine routine)
    {
        if (routine.ObservingFight)
        {
            routine.Points.Clear();
            int observerSeat = routine.Seat;
            int observedPartnerSeat = routine.Plan.TargetSeat ?? NoActivitySeat;

            _world.SetMotion(observerSeat, new CampusActorMotion(false)
            {
                Partner = observedPartnerSeat
            });

            return true;
        }

        if (routine.TracksLeader)
        {
            routine.Stage = RoutineStage.Following;

            return true;
        }

        if (UsesPublicContactPursuit(routine))
        {
            if (!BeginContactOrActivity(routine))
                EndMovement(routine);

            return true;
        }

        return false;
    }

    private void AdvanceMotion(Routine routine, float delta)
    {
        if (FinishModuleCancellation(routine))
            return;

        if (routine.TracksLeader)
        {
            AdvanceFollowerMotion(routine);

            return;
        }

        if (AdvanceOrdinaryLinkMotion(routine))
            return;

        if (routine.Stage is not (RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Approach or RoutineStage.Local or RoutineStage.Departing) || _world.Location(routine.Seat) is not { } location)
            return;

        // 559330 tests live target contact inside controller advancement.
        // Stop geometry now; dialogue/effects still belong to the shuffled handler.
        routine.ContactTarget = null;
        float contactBudget = float.PositiveInfinity;

        if (routine is { Stage: RoutineStage.Approach, Plan.TargetSeat: { } targetSeat } && TryTargetLocation(targetSeat, out CampusActorLocation partner) && partner.Room == location.Room)
        {
            float distance = FlatDistance(location.Pose.Origin, partner.Pose.Origin);
            contactBudget = distance <= ConversationSpacing + PublicReactionSpacingTolerance ? 0 : distance - ConversationSpacing;

            if (contactBudget <= 0)
            {
                routine.ContactTarget = targetSeat;
            }
            else if (!routine.ObservingFight)
            {
                Vector3[] points = ApproachPath(location.Room, location.Pose.Origin, partner.Pose.Origin, ConversationSpacing);
                routine.Points.Clear();

                foreach (Vector3 point in points)
                    routine.EnqueueWaypoint(point);
            }
        }

        if (contactBudget <= 0)
        {
            routine.MotionPending = false;
            routine.MotionAdvanced = true;

            return;
        }

        RosterMember member = _class.Roster[routine.Seat];
        float speed = _world.MovementSpeed(member, routine.Running, routine.AnimationRate);
        float movementDistance = Math.Min(delta * speed, contactBudget);
        routine.MotionPending = Move(routine, location.Room, location.Pose, movementDistance);
        CampusActorLocation moved = _world.Location(routine.Seat).GetValueOrDefault();

        if (routine is { Stage: RoutineStage.Approach, Plan.TargetSeat: { } reached } && TryTargetLocation(reached, out CampusActorLocation recipient) && HasReachedContactTarget(routine, moved, recipient))
        {
            routine.ContactTarget = reached;
            routine.MotionPending = false;
        }

        if (routine.MotionPending)
        {
            bool moving = movementDistance > 0;
            SetMovementMotion(routine, moving);
        }

        routine.MotionAdvanced = true;
    }

    private void EndMovement(Routine routine)
    {
        if (routine.Gathering is { } gathering)
        {
            gathering.Failed = true;
            WaitAtDestination(routine);
        }
        else
        {
            Finish(routine);
        }
    }

    private bool Move(Routine routine, int room, Transform3D pose, float budget)
    {
        _world.Routes.UpdatePath(room, pose.Origin, routine.Points, routine.PathGoal);

        while (routine.Points.TryPeek(out Vector3 point))
        {
            float segmentLength = FlatDistance(pose.Origin, point);

            if (segmentLength > MovementFacingTolerance)
                pose = Face(pose, point);

            if (budget < segmentLength)
            {
                float progress = budget / segmentLength;
                Vector3 position = pose.Origin.Lerp(point, progress);

                if (_world.Routes.FloorHeight(room, position) is { } height)
                    position.Y = height;

                var nextPose = new Transform3D(pose.Basis, position);
                _world.Move(routine.Seat, room, nextPose);

                return true;
            }

            pose.Origin = point;
            budget -= segmentLength;
            routine.Points.Dequeue();
        }

        _world.Move(routine.Seat, room, pose);

        return false;
    }

    private bool StartTravel(int travelerSeat, int travelActionId, int destination)
    {
        var plan = new NpcPlan(travelActionId, null, destination);

        var routine = new Routine(travelerSeat, plan, false)
        {
            TravelOnly = true
        };

        if (!PrepareLeg(routine))
            return false;

        _routines[travelerSeat] = routine;

        return true;
    }

    private static float FlatDistance(Vector3 from, Vector3 to)
    {
        float deltaX = to.X - from.X;
        float deltaZ = to.Z - from.Z;
        var horizontalOffset = new Vector2(deltaX, deltaZ);

        return horizontalOffset.Length();
    }

    private static Transform3D Face(Transform3D pose, Vector3 targetPosition)
    {
        Vector3 targetOffset = targetPosition - pose.Origin;

        if (targetOffset.X != 0 || targetOffset.Z != 0)
        {
            Vector3 axis = Vector3.Up;
            float angle = Mathf.Atan2(targetOffset.X, targetOffset.Z);
            var facing = new Basis(axis, angle);
            Vector3 origin = pose.Origin;

            return new Transform3D(facing, origin);
        }

        return pose;
    }

    private LookOnlyTurn BeginLookOnlyTurn(int seat, Transform3D actor, Vector3 targetOrigin) => new(actor.Basis.GetRotationQuaternion(), Face(actor, targetOrigin).Basis.GetRotationQuaternion(), _world.TurningRate(_class.Roster[seat], 1));

    private void AdvanceLookOnlyTurn(LookOnlyTurn turn, int seat, CampusActorLocation actor)
    {
        var motion = new NativePlayback.Turn(turn.From, turn.To, turn.Progress, turn.Rate);
        motion.Advance(_publicContactFrameMilliseconds);
        turn.Progress = motion.Progress;
        _world.Move(seat, actor.Room, new Transform3D(motion.Orientation, actor.Pose.Origin));
    }

    internal sealed record LookOnlyTurn(Quaternion From, Quaternion To, float Rate)
    {
        internal float Progress;
    }
}