using Godot;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int OrdinaryLinkFacingTimeoutMilliseconds = 10000;
    private const float OrdinaryLinkPathClearance = 10;
    private const float OrdinaryLinkCatchupMovementRate = 10;
    private const int OrdinaryLinkMinimumRouteRooms = 2;
    private const int MaleOrdinaryLinkGender = 0;
    private const int FirstRunningBodySlot = 6;
    private const int LastGaitBodySlot = 10;
    private const int FirstStandingBodySlot = 59;
    private const int LastStandingBodySlot = 80;

    internal enum OrdinaryLinkTask
    {
        None = 0,
        Local = 1,
        Travel = 2,
        Following = 4,
        Facing = 8,
    }

    internal sealed record OrdinaryLinkState
    {
        internal int Task;
        internal int ActualTask;
        internal int Destination;
        internal int? ControllerTarget;
        internal bool Initialized;
        internal bool PendingInitialization;
        internal double FacingMilliseconds;
        internal LookOnlyTurn? Turn;
        internal Vector3? EntryWaypoint;
    }

    internal sealed record LookOnlyTurn(Quaternion From, Quaternion To, float Rate)
    {
        internal float Progress;
    }

    private static bool IsOrdinaryLink(Routine routine)
    {
        return routine.Gathering is null && !routine.TravelOnly &&
            (routine.Plan.Action is StalkAction or StalkFromAfarAction && routine.Plan.TargetSeat.HasValue ||
             routine.Plan.Action == (int)CampusAction.None && routine.OrdinaryLink is { ActualTask: (int)OrdinaryLinkTask.Facing });
    }

    private bool OrdinaryLinkCanPlan(Routine routine)
    {
        return IsOrdinaryLink(routine) &&
        routine.Plan.Action == StalkFromAfarAction && !_manualInteractionSeats.Contains(routine.Seat);
    }

    private bool OrdinaryLinkCanReact(Routine routine)
    {
        return IsOrdinaryLink(routine) &&
        routine.Plan.Action != (int)CampusAction.None && routine.OrdinaryLink is not null;
    }

    private bool PrepareOrdinaryLink(Routine routine, bool publishMovement = true)
    {
        if (routine.Plan.TargetSeat is not { } targetSeat || !TryTargetLocation(targetSeat, out var recipient) ||
            _world.Location(routine.Seat) is not { } actor)
        {
            return false;
        }

        if (targetSeat == routine.Seat || _social.AiActivity(targetSeat).IsEncounterActive || actor.Room is < 0 or >= PublicActivityRoomLimit ||
            (routine.OrdinaryLink is null || routine.Plan.Action == StalkAction) && recipient.Room is < 0 or >= PublicActivityRoomLimit)
        {
            return false;
        }

        var linkState = routine.OrdinaryLink ??= new()
        {
            Task = routine.Plan.Action == StalkAction ? (int)OrdinaryLinkTask.Following : actor.Room == recipient.Room ? (int)OrdinaryLinkTask.Local : (int)OrdinaryLinkTask.Travel,
            ActualTask = routine.Plan.Action == StalkAction ? (int)OrdinaryLinkTask.Following : (int)OrdinaryLinkTask.None,
            Destination = recipient.Room,
            ControllerTarget = routine.Plan.Action == StalkAction ? targetSeat : null,
        };
        if (!linkState.Initialized)
        {
            routine.Running = true; //585380's106/107 default mode1.
            if (routine.Plan.Action == StalkAction)
            {
                routine.AnimationRate = AnimationRate(routine); //5754F0 before5549F0.
                _ = MovementMinimumLimitMilliseconds + Draw() % MovementLimitChoices;
                _ = Draw(); //5549F0 retains10 + rand*unit*0.
                routine.ApproachFollowMilliseconds = ApproachFollowMinimumMilliseconds + Draw() % ApproachFollowDelayChoices;
                routine.ApproachWaitMilliseconds = ApproachWaitMinimumMilliseconds + Draw() % ApproachWaitDelayChoices;
                //570170106 does not poll these completion clocks.
            }
            linkState.Initialized = true;
        }
        routine.Points.Clear();
        routine.MotionPending = false;
        if (routine.Plan.Action == StalkAction)
        {
            linkState.Destination = recipient.Room;
            if (actor.Room == recipient.Room)
            {
                float distance = actor.Pose.Origin.DistanceTo(recipient.Pose.Origin);
                if (distance < FollowContactDistance)
                {
                    routine.Stage = RoutineStage.Following;
                    _world.SetMotion(routine.Seat, new(false)
                    {
                        Partner = targetSeat
                    });

                    return true;
                }
                var path = ApproachPath(actor.Room, actor.Pose.Origin, recipient.Pose.Origin, OrdinaryLinkPathClearance);
                if (path.Length == 0)
                {
                    return false;
                }

                routine.AnimationRate = AnimationRate(routine);

                return Queue(routine, RoutineStage.Approach, path, publishMovement);
            }
        }
        else if (linkState.Task == (int)OrdinaryLinkTask.Facing)
        {
            return true;
        }
        else if (linkState.Task == (int)OrdinaryLinkTask.Local || actor.Room == linkState.Destination)
        {
            linkState.Task = (int)OrdinaryLinkTask.Local;
            bool local = PrepareLocalLeg(
                routine,
                actor.Room,
                actor.Pose.Origin,
                linkState.EntryWaypoint);
            if (local)
            {
                linkState.ActualTask = (int)OrdinaryLinkTask.Local;
                linkState.EntryWaypoint = null;
            }
            else
            {
                routine.Stage = RoutineStage.PendingIdle;
            }

            return true;
        }
        var route = _world.Routes.GetRoute(actor.Room, linkState.Destination);
        if (route.Count < OrdinaryLinkMinimumRouteRooms)
        {
            return false;
        }

        routine.NextRoom = route[1];
        var doorway = _world.Routes.PathToDoor(
            actor.Room,
            actor.Pose.Origin,
            routine.NextRoom);
        routine.ExitFrame = doorway.ExitFrame;
        bool routed = routine.ExitFrame is not null && QueueLeg(routine, RoutineStage.Door, doorway.Points);
        if (routed && routine.Plan.Action == StalkFromAfarAction)
        {
            linkState.ActualTask = (int)OrdinaryLinkTask.Travel;
        }

        return routed;
    }

    private bool UpdateOrdinaryLink(Routine routine)
    {
        if (!IsOrdinaryLink(routine))
        {
            return false;
        }

        if (routine.Plan.Action == (int)CampusAction.None)
        {
            // 5764C0 keeps the existing look controller while its target is still linked.
            if (routine.OrdinaryLink!.ControllerTarget is not { } controllerTarget || !TryTargetLocation(controllerTarget, out _))
                Finish(routine);

            return true;
        }

        if (routine.Plan.TargetSeat is not { } targetSeat || !TryTargetLocation(targetSeat, out var recipient) ||
            _world.Location(routine.Seat) is not { } actor || _social.AiActivity(targetSeat).IsEncounterActive)
        {
            Finish(routine);

            return true;
        }
        var linkState = routine.OrdinaryLink;
        if (linkState is null)
        {
            if (!PrepareOrdinaryLink(routine))
            {
                routine.Stage = RoutineStage.PendingRoute;
            }

            return true;
        }
        if (linkState.PendingInitialization)
        {
            return true;
        }

        if (routine.Plan.Action == StalkAction)
        {
            if (!OrdinaryLinkRoomAllowed(routine.Seat, recipient.Room) ||
                IsReciprocalOrdinaryFollow(routine.Seat, targetSeat))
            {
                Finish(routine);

                return true;
            }
            if (routine.Stage == RoutineStage.Door && !routine.MotionPending && routine.Points.Count == 0)
            {
                CrossOrdinaryLinkDoor(routine, actor.Room, actor.Pose);
            }
            else if (routine.Stage is RoutineStage.PendingRoute or RoutineStage.Following ||
                     routine.Stage is RoutineStage.RoomEntry or RoutineStage.Approach && !routine.MotionPending)
            {
                if (!PrepareOrdinaryLink(routine))
                {
                    routine.Stage = RoutineStage.PendingRoute;
                }
            }

            return true;
        }
        //56E980 checks the latest D8 room during LOCAL,5764C0 during8.
        //The travel2 controller keeps its selected destination until arrival.
        if (linkState.Task is (int)OrdinaryLinkTask.Local or (int)OrdinaryLinkTask.Facing && actor.Room != recipient.Room)
        {
            if (!OrdinaryLinkRoomAllowed(routine.Seat, recipient.Room))
            {
                Finish(routine);

                return true;
            }
            linkState.Task = (int)OrdinaryLinkTask.Travel;
            linkState.Destination = recipient.Room;
            routine.Running = true;
            linkState.PendingInitialization = true;

            return true;
        }
        switch ((OrdinaryLinkTask)linkState.Task)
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
            linkState.FacingMilliseconds += _publicContactFrameMilliseconds;
            if (linkState.FacingMilliseconds >= OrdinaryLinkFacingTimeoutMilliseconds)
            {
                linkState.Task = (int)OrdinaryLinkTask.Local;
                routine.Running = false;
                linkState.PendingInitialization = true;
            }

        }

        void UpdateLocalTask()
        {
            if (routine.Stage == RoutineStage.PendingRoute)
            {
                linkState.PendingInitialization = true;
            }
            else if ((!routine.MotionPending && routine.Points.Count == 0) ||
                     routine.LocalDeadline > 0 && _clock >= routine.LocalDeadline)
            {
                linkState.Task = (int)OrdinaryLinkTask.Facing;
                linkState.PendingInitialization = true;
            }

        }

        void UpdateTravelTask()
        {
            if (routine.Stage == RoutineStage.PendingRoute)
            {
                linkState.PendingInitialization = true;
            }
            else if (!routine.MotionPending && routine.Points.Count == 0)
            {
                if (routine.Stage == RoutineStage.Door)
                {
                    CrossOrdinaryLinkDoor(routine, actor.Room, actor.Pose);
                }
                else
                {
                    linkState.PendingInitialization = true;
                }
            }
        }
    }

    //55BA10: the old task handler requests a command, then planning may replace
    //it, then56E210 initializes the surviving request in this shuffled slot.
    private void InitializePendingOrdinaryLink(int actorSeat)
    {
        if (!_routines.TryGetValue(actorSeat, out var routine) || !IsOrdinaryLink(routine) ||
            routine.OrdinaryLink is not { PendingInitialization: true } pendingLinkState || IsManualRoutineHeld(routine))
        {
            return;
        }

        pendingLinkState.PendingInitialization = false;
        if (pendingLinkState.Task == (int)OrdinaryLinkTask.Facing && TryTargetLocation(actorSeat, out var actor) &&
            routine.Plan.TargetSeat is { } targetSeat && TryTargetLocation(targetSeat, out var recipient))
        {
            BeginOrdinaryLinkFacing(routine, actor.Pose, recipient.Pose.Origin);
        }
        else if (!PrepareOrdinaryLink(routine))
        {
            routine.Stage = RoutineStage.PendingRoute;
        }
    }

    private void CrossOrdinaryLinkDoor(Routine routine, int sourceRoom, Transform3D pose)
    {
        if (routine.ExitFrame is null || _world.Routes.Crossing(sourceRoom, routine.NextRoom, routine.ExitFrame) is not { } crossing)
        {
            routine.Stage = RoutineStage.PendingRoute;

            return;
        }
        var spawn = crossing.Spawn;
        var inward = crossing.Inward;
        _world.Move(routine.Seat, routine.NextRoom, spawn);
        if (routine.Plan.Action == StalkFromAfarAction && routine.OrdinaryLink is { } linkState && routine.NextRoom == linkState.Destination)
        {
            linkState.Task = (int)OrdinaryLinkTask.Local;
            linkState.EntryWaypoint = inward;
            linkState.PendingInitialization = true;
        }
        else if (inward is { } inwardWaypoint)
        {
            Vector3[] entryPath = [inwardWaypoint];
            QueueLeg(routine, RoutineStage.RoomEntry, entryPath);
        }
        else if (!PrepareOrdinaryLink(routine))
        {
            routine.Stage = RoutineStage.PendingRoute;
        }
    }

    private void BeginOrdinaryLinkFacing(Routine routine, Transform3D actor, Vector3 targetOrigin)
    {
        var facingState = routine.OrdinaryLink!;
        facingState.ActualTask = (int)OrdinaryLinkTask.Facing;
        facingState.Task = (int)OrdinaryLinkTask.Facing;
        facingState.ControllerTarget = routine.Plan.TargetSeat;
        facingState.FacingMilliseconds = 0;
        facingState.Turn = BeginLookOnlyTurn(routine.Seat, actor, targetOrigin);
        routine.Points.Clear();
        routine.MotionPending = false;
        routine.Stage = RoutineStage.LinkedFacing;
        routine.AnimationRate = 1;
        if (_world.NativeGesture(routine.Seat) != (int)CampusGesture.CallGroup)
            _world.SetMotion(routine.Seat, new(false)
            {
                Action = StalkFromAfarAction,
                Partner = routine.Plan.TargetSeat ?? NoActivitySeat
            });
    }

    private LookOnlyTurn BeginLookOnlyTurn(int seat, Transform3D actor, Vector3 targetOrigin)
    {
        return new(actor.Basis.GetRotationQuaternion(), Face(actor, targetOrigin).Basis.GetRotationQuaternion(), _world.TurningRate(_class.Roster[seat], 1));
    }

    private void AdvanceLookOnlyTurn(LookOnlyTurn turn, int seat, CampusActorLocation actor)
    {
        int clampedFrameMilliseconds = (int)Math.Clamp(_publicContactFrameMilliseconds, PublicContactMinimumFrameMilliseconds, PublicContactMaximumFrameMilliseconds);
        float rate = turn.Rate * PublicContactTurnRateScale;
        float turnProgress = clampedFrameMilliseconds * (1f / PublicContactMinimumFrameMilliseconds) * rate + turn.Progress;
        turn.Progress = Math.Clamp(turnProgress, 0, 1);
        var basis = new Basis(turn.From.Slerp(turn.To, turn.Progress));
        _world.Move(seat, actor.Room, new Transform3D(basis, actor.Pose.Origin));
    }

    private bool AdvanceOrdinaryLinkMotion(Routine routine, float delta)
    {
        if (!IsOrdinaryLink(routine) || routine.OrdinaryLink is not { } linkState)
        {
            return false;
        }

        if (_world.Location(routine.Seat) is not { } actor)
        {
            return true;
        }

        if (linkState.Task == (int)OrdinaryLinkTask.Facing)
        {
            AdvanceLookOnlyTurn(linkState.Turn!, routine.Seat, actor);

            return true;
        }
        if (routine.Plan.Action != StalkAction)
        {
            return false;
        }

        if (routine.Plan.TargetSeat is not { } targetSeat || !TryTargetLocation(targetSeat, out var recipient))
        {
            return true;
        }

        if (linkState.Destination != recipient.Room)
        {
            if (!PrepareOrdinaryLink(routine))
            {
                routine.Stage = RoutineStage.PendingRoute;

                return true;
            }
        }
        if (routine.Stage is RoutineStage.Approach or RoutineStage.Following)
        {
            if (!PrepareOrdinaryLink(routine, publishMovement: false))
            {
                routine.Stage = RoutineStage.PendingRoute;

                return true;
            }
            if (routine.Stage == RoutineStage.Following)
            {
                return true;
            }
        }
        float distance = actor.Room == recipient.Room ? actor.Pose.Origin.DistanceTo(recipient.Pose.Origin) : float.PositiveInfinity;
        float speed;
        if (distance is >= FollowContactDistance and <= FollowMaximumMatchingDistance)
        {
            bool manualLeader = IsManualPlayer(targetSeat);
            var motion = manualLeader ? _world.PlayerTravel.ManualMotion : _world.ControllerMotion(targetSeat);
            int? bodySlot = (manualLeader ? _callbacks.ReadManualPlayerBodySlot?.Invoke() : null) ?? (int?)_world.Motion(targetSeat).Gesture;
            bool walking = bodySlot.HasValue ? bodySlot is >= (int)CampusGesture.StalkFallbackWalk and <= LastGaitBodySlot : motion.Walking;
            bool gestureFallback = bodySlot.HasValue && !walking && bodySlot is not (>= FirstStandingBodySlot and <= LastStandingBodySlot);
            routine.Running = bodySlot.HasValue ? bodySlot is >= FirstRunningBodySlot and <= LastGaitBodySlot : motion.Running;
            routine.AnimationRate = motion.Rate;
            if (motion.Walking)
            {
                var targetMember = _class.Roster[targetSeat];
                speed = _world.MovementSpeed(targetMember, motion.Running, motion.Rate);
            }
            else
            {
                speed = 0;
            }
            _world.SetMotion(routine.Seat, new(walking, routine.Running)
            {
                Partner = targetSeat,
                Gesture = gestureFallback ? CampusGesture.StalkFallbackWalk : null,
                Rate = motion.Rate
            });
        }
        else
        {
            if (actor.Room == recipient.Room)
            {
                routine.Running = true;
            }

            var actorMember = _class.Roster[routine.Seat];
            speed = _world.MovementSpeed(actorMember, routine.Running, OrdinaryLinkCatchupMovementRate);
            int catchupActorSeat = routine.Seat;
            bool catchupRunning = routine.Running;
            int catchupPartnerSeat = targetSeat;
            float catchupAnimationRate = routine.AnimationRate * MovementScaleFor(routine.Seat);
            _world.SetMotion(catchupActorSeat, new(true, catchupRunning)
            {
                Partner = catchupPartnerSeat,
                Rate = catchupAnimationRate
            });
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
        routine.MotionAdvanced = true;

        return true;
    }

    private bool OrdinaryLinkRoomAllowed(int actor, int roomId)
    {
        return roomId is >= 0 and < PublicActivityRoomLimit &&
        (_class.Roster[actor].Gender == MaleOrdinaryLinkGender ? roomId is not ((int)CampusRoom.FemaleLockerRoom or (int)CampusRoom.FemaleShower or (int)CampusRoom.FemaleRestroom) : roomId is not ((int)CampusRoom.MaleLockerRoom or (int)CampusRoom.MaleShower or (int)CampusRoom.MaleRestroom));
    }

    private bool IsReciprocalOrdinaryFollow(int actor, int targetSeat)
    {
        return _routines.TryGetValue(targetSeat, out var reciprocal) &&
        (reciprocal.FollowingPlayer || reciprocal.ObservingFight || reciprocal.Plan.Action == StalkAction) &&
        reciprocal.Plan.TargetSeat == actor;
    }
}
