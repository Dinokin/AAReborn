using Godot;

internal sealed partial class CampusAutonomy
{
    internal Func<(bool Walking, bool Running, float Rate)>? ManualPlayerMotion
    {
        get; set;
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
        internal Quaternion TurnFrom, TurnTo;
        internal float TurnProgress, TurnRate;
        internal Vector3? Entry;
    }

    private static bool IsOrdinaryLink(Routine routine)
    {
        return routine.Plan.Action is 106 or 107 &&
        routine.Plan.TargetSeat.HasValue && routine.Gathering is null && !routine.TravelOnly;
    }

    private bool OrdinaryLinkCanPlan(Routine routine)
    {
        return IsOrdinaryLink(routine) &&
        routine.Plan.Action == 107 && !_manualInteractionSeats.Contains(routine.Seat);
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

        if (target == routine.Seat || _social.AiActivity(target).F79 || actor.Room is < 0 or >= 40 ||
            (routine.OrdinaryLink is null || routine.Plan.Action == 106) && recipient.Room is < 0 or >= 40)
        {
            return false;
        }

        var state = routine.OrdinaryLink ??= new()
        {
            Task = routine.Plan.Action == 106 ? 4 : actor.Room == recipient.Room ? 1 : 2,
            ActualTask = routine.Plan.Action == 106 ? 4 : 0,
            Destination = recipient.Room,
            ControllerTarget = routine.Plan.Action == 106 ? target : null,
        };
        if (!state.Initialized)
        {
            routine.Running = true; //585380's106/107 default mode1.
            if (routine.Plan.Action == 106)
            {
                routine.AnimationRate = AnimationRate(routine); //5754F0 before5549F0.
                _ = 30000 + Draw() % 20001;
                _ = Draw(); //5549F0 retains10 + rand*unit*0.
                routine.ApproachFollowMilliseconds = 15000 + Draw() % 5001;
                routine.ApproachWaitMilliseconds = 20000 + Draw() % 10001;
                //570170106 does not poll these completion clocks.
            }
            state.Initialized = true;
        }
        routine.Points.Clear();
        routine.MotionPending = false;
        if (routine.Plan.Action == 106)
        {
            state.Destination = recipient.Room;
            if (actor.Room == recipient.Room)
            {
                float distance = FlatDistance(actor.Pose.Origin, recipient.Pose.Origin);
                if (distance < 5.51f)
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
                float last = FlatDistance(previous, path[^1]);
                path[^1] = last > 10 ? previous.Lerp(path[^1], 1 - 10 / last) : previous;
                routine.AnimationRate = AnimationRate(routine);

                return Queue(routine, Stage.Approach, path);
            }
        }
        else if (state.Task == 8)
        {
            return true;
        }
        else if (state.Task == 1 || actor.Room == state.Destination)
        {
            state.Task = 1;
            bool local = PrepareLocalLeg(
                routine,
                actor.Room,
                actor.Pose.Origin,
                state.Entry);
            if (local)
            {
                state.ActualTask = 1;
                state.Entry = null;
            }

            return local;
        }
        var route = _rooms.GetRoute(actor.Room, state.Destination);
        if (route.Count < 2)
        {
            return false;
        }

        routine.NextRoom = route[1];
        var doorway = _rooms.PathToDoor(
            actor.Room,
            actor.Pose.Origin,
            routine.NextRoom,
            out routine.ExitFrame);
        bool routed = routine.ExitFrame is not null && QueueLeg(routine, Stage.Door, doorway);
        if (routed && routine.Plan.Action == 107)
        {
            state.ActualTask = 2;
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

        if (routine.Plan.Action == 106)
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
        if (state.Task is 1 or 8 && actor.Room != recipient.Room)
        {
            if (!OrdinaryLinkRoomAllowed(routine.Seat, recipient.Room))
            {
                Finish(routine);

                return true;
            }
            state.Task = 2;
            state.Destination = recipient.Room;
            routine.Running = true;
            state.PendingInitialization = true;

            return true;
        }
        if (state.Task == 8)
        {
            state.FacingMilliseconds += _publicContactFrameMilliseconds;
            if (state.FacingMilliseconds >= 10000)
            {
                state.Task = 1;
                routine.Running = false;
                state.PendingInitialization = true;
            }

            return true;
        }
        if (state.Task == 1)
        {
            if (routine.Stage == Stage.PendingRoute)
            {
                state.PendingInitialization = true;
            }
            else if ((!routine.MotionPending && routine.Points.Count == 0) ||
                     routine.LocalDeadline > 0 && _clock >= routine.LocalDeadline)
            {
                state.Task = 8;
                state.PendingInitialization = true;
            }

            return true;
        }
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

        return true;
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
        if (state.Task == 8 && TryTargetLocation(seat, out var actor) &&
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
        if (routine.ExitFrame is null || !_rooms.TryCrossing(
            room,
            routine.NextRoom,
            routine.ExitFrame,
            out var spawn,
            out var inward))
        {
            routine.Stage = Stage.PendingRoute;

            return;
        }
        _actors.Move(routine.Seat, routine.NextRoom, spawn);
        if (routine.Plan.Action == 107 && routine.OrdinaryLink is { } state && routine.NextRoom == state.Destination)
        {
            state.Task = 1;
            state.Entry = inward;
            state.PendingInitialization = true;
        }
        else if (inward is { } entry)
        {
            QueueLeg(routine, Stage.Entry, [entry]);
        }
        else if (!PrepareOrdinaryLink(routine))
        {
            routine.Stage = Stage.PendingRoute;
        }
    }

    private void BeginOrdinaryLinkFacing(Routine routine, Transform3D actor, Vector3 target)
    {
        var state = routine.OrdinaryLink!;
        state.Task = state.ActualTask = 8;
        state.ControllerTarget = routine.Plan.TargetSeat;
        state.FacingMilliseconds = 0;
        state.TurnProgress = 0;
        state.TurnFrom = actor.Basis.GetRotationQuaternion();
        state.TurnTo = Face(actor, target).Basis.GetRotationQuaternion();
        state.TurnRate = CampusMotion.TurningRate(_class.Roster[routine.Seat], 1);
        routine.Points.Clear();
        routine.MotionPending = false;
        routine.Stage = Stage.LinkedFacing;
        routine.AnimationRate = 1;
        if (_actors.NativeGesture(routine.Seat) != 51)
        {
            _actors.SetMotion(
                routine.Seat,
                false,
                action: 107,
                partner: routine.Plan.TargetSeat ?? -1,
                gesture: CampusMotion.StandingGesture(_class.Roster[routine.Seat]));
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

        if (state.Task == 8)
        {
            int ms = (int)Math.Clamp(_publicContactFrameMilliseconds, 17, 50);
            float rate = state.TurnRate * .1f;
            state.TurnProgress = Math.Clamp(ms * (1f / 17f) * rate + state.TurnProgress, 0, 1);
            _actors.Move(routine.Seat, actor.Room, new Transform3D(new Basis(state.TurnFrom.Slerp(state.TurnTo, state.TurnProgress)), actor.Pose.Origin));

            return true;
        }
        if (routine.Plan.Action != 106)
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
        if (routine.Stage == Stage.Approach || routine.Stage == Stage.Following)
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
        if (distance is >= 5.51f and < 13)
        {
            var motion = IsManualPlayer(target) && ManualPlayerMotion is { } manualMotion
                ? manualMotion() : _actors.ControllerMotion(target);
            routine.Running = motion.Running;
            routine.AnimationRate = motion.Rate;
            speed = motion.Walking ? CampusMotion.MovementSpeed(_class.Roster[target], motion.Running, motion.Rate) : 0;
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

            speed = CampusMotion.MovementSpeed(_class.Roster[routine.Seat], routine.Running, 10);
            _actors.SetMotion(
                routine.Seat,
                true,
                routine.Running,
                partner: target,
                animationRate: routine.AnimationRate * MovementScaleFor(routine.Seat));
        }
        //5709C0 copies the target physical rate or supplies gait*10. NPC speed
        //already affects a copied target rate; it does not scale the literal10.
        float elapsed = (float)(_publicContactFrameMilliseconds / 1000);
        routine.MotionPending = Move(
            routine,
            actor.Room,
            actor.Pose,
            elapsed * speed);
        routine.MotionAdvanced = true;

        return true;
    }

    private bool OrdinaryLinkRoomAllowed(int actor, int room)
    {
        return room is >= 0 and < 40 &&
        (_class.Roster[actor].Gender == 0 ? room is not (5 or 7 or 21) : room is not (4 or 6 or 20));
    }

    private bool IsReciprocalOrdinaryFollow(int actor, int target)
    {
        return _routines.TryGetValue(target, out var reciprocal) &&
        (reciprocal.FollowingPlayer || reciprocal.ObservingFight || reciprocal.Plan.Action == 106) &&
        reciprocal.Plan.TargetSeat == actor;
    }
}
