using Godot;

internal sealed partial class CampusAutonomy
{
    private const int OrdinaryLinkFacingTimeoutMilliseconds = 10000;
    private const float OrdinaryLinkPathClearance = 10;
    private const float OrdinaryLinkNativeMovementRate = 10;
    private const int OrdinaryLinkMinimumRouteRooms = 2;
    private const int MaleOrdinaryLinkGender = 0;

    internal Func<CampusControllerMotion>? ManualPlayerMotion
    {
        get; set;
    }

    private enum OrdinaryLinkTask
    {
        None = 0,
        Local = 1,
        Travel = 2,
        Following = 4,
        Facing = 8,
    }

    private sealed class OrdinaryLinkState
    {
        internal int Task;
        internal int ActualTask;
        internal int Destination;
        internal int? ControllerTarget;
        internal bool Initialized;
        internal bool PendingInitialization;
        internal double FacingMilliseconds;
        internal Quaternion TurnFrom;
        internal Quaternion TurnTo;
        internal float TurnProgress;
        internal float TurnRate;
        internal Vector3? Entry;
    }

    private static bool IsOrdinaryLink(Routine routine)
    {
        return routine.Plan.Action is NativeObserverAction106 or NativeOperation107 &&
        routine.Plan.TargetSeat.HasValue && routine.Gathering is null && !routine.TravelOnly;
    }

    private bool OrdinaryLinkCanPlan(Routine routine)
    {
        return IsOrdinaryLink(routine) &&
        routine.Plan.Action == NativeOperation107 && !_manualInteractionSeats.Contains(routine.Seat);
    }

    private bool OrdinaryLinkCanReact(Routine routine)
    {
        return IsOrdinaryLink(routine) &&
        routine.OrdinaryLink is not null;
    }

    private bool PrepareOrdinaryLink(Routine routine)
    {
        if (routine.Plan.TargetSeat is not { } target || !TryTargetLocation(target, out var recipient) ||
            !_actors.TryGetLocation(routine.Seat, out var actor))
        {
            return false;
        }

        if (target == routine.Seat || _social.AiActivity(target).F79 || actor.Room is < 0 or >= PublicActivityRoomLimit ||
            (routine.OrdinaryLink is null || routine.Plan.Action == NativeObserverAction106) && recipient.Room is < 0 or >= PublicActivityRoomLimit)
        {
            return false;
        }

        var state = routine.OrdinaryLink ??= new()
        {
            Task = routine.Plan.Action == NativeObserverAction106 ? (int)OrdinaryLinkTask.Following : actor.Room == recipient.Room ? (int)OrdinaryLinkTask.Local : (int)OrdinaryLinkTask.Travel,
            ActualTask = routine.Plan.Action == NativeObserverAction106 ? (int)OrdinaryLinkTask.Following : (int)OrdinaryLinkTask.None,
            Destination = recipient.Room,
            ControllerTarget = routine.Plan.Action == NativeObserverAction106 ? target : null,
        };
        if (!state.Initialized)
        {
            routine.Running = true; //585380's106/107 default mode1.
            if (routine.Plan.Action == NativeObserverAction106)
            {
                routine.AnimationRate = AnimationRate(routine); //5754F0 before5549F0.
                _ = MovementMinimumLimitMilliseconds + Draw() % MovementLimitChoices;
                _ = Draw(); //5549F0 retains10 + rand*unit*0.
                routine.ApproachFollowMilliseconds = ApproachFollowMinimumMilliseconds + Draw() % ApproachFollowDelayChoices;
                routine.ApproachWaitMilliseconds = ApproachWaitMinimumMilliseconds + Draw() % ApproachWaitDelayChoices;
                //570170106 does not poll these completion clocks.
            }
            state.Initialized = true;
        }
        routine.Points.Clear();
        routine.MotionPending = false;
        if (routine.Plan.Action == NativeObserverAction106)
        {
            state.Destination = recipient.Room;
            if (actor.Room == recipient.Room)
            {
                float distance = FlatDistance(actor.Pose.Origin, recipient.Pose.Origin);
                if (distance < FollowContactDistance)
                {
                    routine.Stage = Stage.Following;
                    _actors.SetMotion(routine.Seat, false, partner: target);

                    return true;
                }
                var path = _rooms.PathInRoom(actor.Room, actor.Pose.Origin, recipient.Pose.Origin).ToArray();
                if (path.Length == 0)
                {
                    return false;
                }

                var previous = path.Length > 1 ? path[^2] : actor.Pose.Origin;
                global::Godot.Vector3 computedFrom = previous;
                global::Godot.Vector3 computedTo = path[^1];
                float last = FlatDistance(computedFrom, computedTo);
                if (last > OrdinaryLinkPathClearance)
                {
                    var endpoint = path[^1];
                    float retainedFraction = 1 - OrdinaryLinkPathClearance / last;
                    path[^1] = previous.Lerp(endpoint, retainedFraction);
                }
                else
                {
                    path[^1] = previous;
                }
                routine.AnimationRate = AnimationRate(routine);

                return Queue(routine, Stage.Approach, path);
            }
        }
        else if (state.Task == (int)OrdinaryLinkTask.Facing)
        {
            return true;
        }
        else if (state.Task == (int)OrdinaryLinkTask.Local || actor.Room == state.Destination)
        {
            state.Task = (int)OrdinaryLinkTask.Local;
            bool local = PrepareLocalLeg(
                routine,
                actor.Room,
                actor.Pose.Origin,
                state.Entry);
            if (local)
            {
                state.ActualTask = (int)OrdinaryLinkTask.Local;
                state.Entry = null;
            }

            return local;
        }
        var route = _rooms.GetRoute(actor.Room, state.Destination);
        if (route.Count < OrdinaryLinkMinimumRouteRooms)
        {
            return false;
        }

        routine.NextRoom = route[1];
        var doorway = _rooms.PathToDoor(
            actor.Room,
            actor.Pose.Origin,
            routine.NextRoom);
        routine.ExitFrame = doorway.ExitFrame;
        bool routed = routine.ExitFrame is not null && QueueLeg(routine, Stage.Door, doorway.Points);
        if (routed && routine.Plan.Action == NativeOperation107)
        {
            state.ActualTask = (int)OrdinaryLinkTask.Travel;
        }

        return routed;
    }

    private bool UpdateOrdinaryLink(Routine routine)
    {
        if (!IsOrdinaryLink(routine))
        {
            return false;
        }

        if (routine.Plan.TargetSeat is not { } target || !TryTargetLocation(target, out var recipient) ||
            !_actors.TryGetLocation(routine.Seat, out var actor) || _social.AiActivity(target).F79)
        {
            Finish(routine);

            return true;
        }
        var state = routine.OrdinaryLink;
        if (state is null)
        {
            if (!PrepareOrdinaryLink(routine))
            {
                routine.Stage = Stage.PendingRoute;
            }

            return true;
        }
        if (state.PendingInitialization)
        {
            return true;
        }

        if (routine.Plan.Action == NativeObserverAction106)
        {
            if (!OrdinaryLinkRoomAllowed(routine.Seat, recipient.Room) ||
                IsReciprocalOrdinaryFollow(routine.Seat, target))
            {
                Finish(routine);

                return true;
            }
            if (routine.Stage == Stage.Door && !routine.MotionPending && routine.Points.Count == 0)
            {
                CrossOrdinaryLinkDoor(routine, actor.Room, actor.Pose);
            }
            else if (routine.Stage is Stage.PendingRoute or Stage.Following ||
                     routine.Stage is Stage.Entry or Stage.Approach && !routine.MotionPending)
            {
                if (!PrepareOrdinaryLink(routine))
                {
                    routine.Stage = Stage.PendingRoute;
                }
            }

            return true;
        }
        //56E980 checks the latest D8 room during LOCAL,5764C0 during8.
        //The travel2 controller keeps its selected destination until arrival.
        if (state.Task is (int)OrdinaryLinkTask.Local or (int)OrdinaryLinkTask.Facing && actor.Room != recipient.Room)
        {
            if (!OrdinaryLinkRoomAllowed(routine.Seat, recipient.Room))
            {
                Finish(routine);

                return true;
            }
            state.Task = (int)OrdinaryLinkTask.Travel;
            state.Destination = recipient.Room;
            routine.Running = true;
            state.PendingInitialization = true;

            return true;
        }
        switch ((OrdinaryLinkTask)state.Task)
        {
            case OrdinaryLinkTask.Facing:
                UpdateFacingTask();
                break;
            case OrdinaryLinkTask.Local:
                UpdateLocalTask();
                break;
            case OrdinaryLinkTask.None:
            case OrdinaryLinkTask.Travel:
            case OrdinaryLinkTask.Following:
            default:
                UpdateTravelTask();
                break;
        }

        return true;

        void UpdateFacingTask()
        {
            state.FacingMilliseconds += _publicContactFrameMilliseconds;
            if (state.FacingMilliseconds >= OrdinaryLinkFacingTimeoutMilliseconds)
            {
                state.Task = (int)OrdinaryLinkTask.Local;
                routine.Running = false;
                state.PendingInitialization = true;
            }

        }

        void UpdateLocalTask()
        {
            if (routine.Stage == Stage.PendingRoute)
            {
                state.PendingInitialization = true;
            }
            else if ((!routine.MotionPending && routine.Points.Count == 0) ||
                     routine.LocalDeadline > 0 && _clock >= routine.LocalDeadline)
            {
                state.Task = (int)OrdinaryLinkTask.Facing;
                state.PendingInitialization = true;
            }

        }

        void UpdateTravelTask()
        {
            if (routine.Stage == Stage.PendingRoute)
            {
                state.PendingInitialization = true;
            }
            else if (!routine.MotionPending && routine.Points.Count == 0)
            {
                if (routine.Stage == Stage.Door)
                {
                    CrossOrdinaryLinkDoor(routine, actor.Room, actor.Pose);
                }
                else
                {
                    state.PendingInitialization = true;
                }
            }
        }
    }

    //55BA10: the old task handler requests a command, then planning may replace
    //it, then56E210 initializes the surviving request in this shuffled slot.
    private void InitializePendingOrdinaryLink(int seat)
    {
        if (!_routines.TryGetValue(seat, out var routine) || !IsOrdinaryLink(routine) ||
            routine.OrdinaryLink is not { PendingInitialization: true } state || IsManualRoutineHeld(routine))
        {
            return;
        }

        state.PendingInitialization = false;
        if (state.Task == (int)OrdinaryLinkTask.Facing && TryTargetLocation(seat, out var actor) &&
            routine.Plan.TargetSeat is { } target && TryTargetLocation(target, out var recipient))
        {
            BeginOrdinaryLinkFacing(routine, actor.Pose, recipient.Pose.Origin);
        }
        else if (!PrepareOrdinaryLink(routine))
        {
            routine.Stage = Stage.PendingRoute;
        }
    }

    private void CrossOrdinaryLinkDoor(Routine routine, int room, Transform3D pose)
    {
        if (routine.ExitFrame is null || _rooms.Crossing(room, routine.NextRoom, routine.ExitFrame) is not { } crossing)
        {
            routine.Stage = Stage.PendingRoute;

            return;
        }
        var spawn = crossing.Spawn;
        var inward = crossing.Inward;
        _actors.Move(routine.Seat, routine.NextRoom, spawn);
        if (routine.Plan.Action == NativeOperation107 && routine.OrdinaryLink is { } state && routine.NextRoom == state.Destination)
        {
            state.Task = (int)OrdinaryLinkTask.Local;
            state.Entry = inward;
            state.PendingInitialization = true;
        }
        else if (inward is { } entry)
        {
            Vector3[] entryPath = [entry];
            QueueLeg(routine, Stage.Entry, entryPath);
        }
        else if (!PrepareOrdinaryLink(routine))
        {
            routine.Stage = Stage.PendingRoute;
        }
    }

    private void BeginOrdinaryLinkFacing(Routine routine, Transform3D actor, Vector3 target)
    {
        var state = routine.OrdinaryLink!;
        state.ActualTask = (int)OrdinaryLinkTask.Facing;
        state.Task = (int)OrdinaryLinkTask.Facing;
        state.ControllerTarget = routine.Plan.TargetSeat;
        state.FacingMilliseconds = 0;
        state.TurnProgress = 0;
        state.TurnFrom = actor.Basis.GetRotationQuaternion();
        state.TurnTo = Face(actor, target).Basis.GetRotationQuaternion();
        var turningMember = _class.Roster[routine.Seat];
        state.TurnRate = CampusMotion.TurningRate(turningMember, 1);
        routine.Points.Clear();
        routine.MotionPending = false;
        routine.Stage = Stage.LinkedFacing;
        routine.AnimationRate = 1;
        if (_actors.NativeGesture(routine.Seat) != (int)CampusGesture.CallGroup)
        {
            global::CampusPopulation receiverActors = _actors;
            int computedSeat = routine.Seat;
            int computedPartner = routine.Plan.TargetSeat ?? NoActivitySeat;
            var standingMember = _class.Roster[routine.Seat];
            global::CampusGesture? computedGesture = CampusMotion.StandingGesture(standingMember);
            receiverActors.SetMotion(
                computedSeat,
                false,
                action: NativeOperation107,
                partner: computedPartner,
                gesture: computedGesture);
        }
    }

    private bool AdvanceOrdinaryLinkMotion(Routine routine, float delta)
    {
        if (!IsOrdinaryLink(routine) || routine.OrdinaryLink is not { } state)
        {
            return false;
        }

        if (!_actors.TryGetLocation(routine.Seat, out var actor))
        {
            return true;
        }

        if (state.Task == (int)OrdinaryLinkTask.Facing)
        {
            int ms = (int)Math.Clamp(_publicContactFrameMilliseconds, PublicContactMinimumFrameMilliseconds, PublicContactMaximumFrameMilliseconds);
            float rate = state.TurnRate * PublicContactTurnRateScale;
            float turnProgress = ms * (1f / PublicContactMinimumFrameMilliseconds) * rate + state.TurnProgress;
            state.TurnProgress = Math.Clamp(turnProgress, 0, 1);
            global::CampusPopulation receiverActors2 = _actors;
            int computedSeat2 = routine.Seat;
            int computedRoom = actor.Room;
            global::Godot.Quaternion computedQuaternion = state.TurnFrom.Slerp(state.TurnTo, state.TurnProgress);
            global::Godot.Basis computedBasis6 = new Basis(computedQuaternion);
            global::Godot.Transform3D computedPose = new Transform3D(computedBasis6, actor.Pose.Origin);
            receiverActors2.Move(computedSeat2, computedRoom, computedPose);

            return true;
        }
        if (routine.Plan.Action != NativeObserverAction106)
        {
            return false;
        }

        if (routine.Plan.TargetSeat is not { } target || !TryTargetLocation(target, out var recipient))
        {
            return true;
        }

        if (state.Destination != recipient.Room)
        {
            if (!PrepareOrdinaryLink(routine))
            {
                routine.Stage = Stage.PendingRoute;

                return true;
            }
        }
        if (routine.Stage is Stage.Approach or Stage.Following)
        {
            if (!PrepareOrdinaryLink(routine))
            {
                routine.Stage = Stage.PendingRoute;

                return true;
            }
            if (routine.Stage == Stage.Following)
            {
                return true;
            }
        }
        float distance = actor.Room == recipient.Room ? FlatDistance(actor.Pose.Origin, recipient.Pose.Origin) : float.PositiveInfinity;
        float speed;
        if (distance is >= FollowContactDistance and < FollowMaximumMatchingDistance)
        {
            var motion = IsManualPlayer(target) && ManualPlayerMotion is { } manualMotion
                ? manualMotion() : _actors.ControllerMotion(target);
            routine.Running = motion.Running;
            routine.AnimationRate = motion.Rate;
            if (motion.Walking)
            {
                var targetMember = _class.Roster[target];
                speed = CampusMotion.MovementSpeed(targetMember, motion.Running, motion.Rate);
            }
            else
            {
                speed = 0;
            }
            _actors.SetMotion(
                routine.Seat,
                motion.Walking,
                motion.Running,
                partner: target,
                animationRate: motion.Rate);
        }
        else
        {
            if (actor.Room == recipient.Room)
            {
                routine.Running = true;
            }

            var actorMember = _class.Roster[routine.Seat];
            speed = CampusMotion.MovementSpeed(actorMember, routine.Running, OrdinaryLinkNativeMovementRate);
            global::CampusPopulation receiverActors3 = _actors;
            int computedSeat3 = routine.Seat;
            bool computedRunning = routine.Running;
            int computedPartner2 = target;
            float computedAnimationRate = routine.AnimationRate * MovementScaleFor(routine.Seat);
            receiverActors3.SetMotion(
                computedSeat3,
                true,
                computedRunning,
                partner: computedPartner2,
                animationRate: computedAnimationRate);
        }
        //5709C0 copies the target physical rate or supplies gait*10. NPC speed
        //already affects a copied target rate; it does not scale the literal10.
        float elapsed = (float)(_publicContactFrameMilliseconds / CampusMillisecondsPerSecond);
        float movementDistance = elapsed * speed;
        routine.MotionPending = Move(
            routine,
            actor.Room,
            actor.Pose,
            movementDistance);
        if (!routine.MotionPending)
        {
            float animationRate = _actors.ControllerMotion(routine.Seat).Rate;
            _actors.SetMotion(
                routine.Seat,
                false,
                partner: target,
                animationRate: animationRate);
        }
        routine.MotionAdvanced = true;

        return true;
    }

    private bool OrdinaryLinkRoomAllowed(int actor, int room)
    {
        return room is >= 0 and < PublicActivityRoomLimit &&
        (_class.Roster[actor].Gender == MaleOrdinaryLinkGender ? room is not ((int)CampusRoom.FemaleLockerRoom or (int)CampusRoom.FemaleShower or (int)CampusRoom.FemaleRestroom) : room is not ((int)CampusRoom.MaleLockerRoom or (int)CampusRoom.MaleShower or (int)CampusRoom.MaleRestroom));
    }

    private bool IsReciprocalOrdinaryFollow(int actor, int target)
    {
        return _routines.TryGetValue(target, out var reciprocal) &&
        (reciprocal.FollowingPlayer || reciprocal.ObservingFight || reciprocal.Plan.Action == NativeObserverAction106) &&
        reciprocal.Plan.TargetSeat == actor;
    }
}
