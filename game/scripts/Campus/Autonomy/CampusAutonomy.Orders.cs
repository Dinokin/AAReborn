using Godot;

internal sealed partial class CampusAutonomy
{
    private const int LastFollowerTimeoutPausedRoom = 60;
    private const float FollowerCatchupMovementRate = 10;

    internal bool ExecutePlayerOrder(CampusSocialOutcome outcome)
    {
        int player = _class.PlayerSeat;
        if (outcome.Action is not ((int)CampusAction.FollowMe or (int)CampusAction.GoAway or (int)CampusAction.MeetLater))
        {
            return false;
        }

        if (outcome.InitiatorSeat != player || outcome.Action == (int)CampusAction.MeetLater)
        {
            return true;
        }

        int recipientSeat = outcome.RecipientSeat;
        if (!CanStartPlayerActivity(recipientSeat) || !_actors.TryGetLocation(recipientSeat, out var location))
        {
            return true;
        }

        InterruptForPlayer(recipientSeat);
        if (outcome.Action == (int)CampusAction.FollowMe)
        {
            // The original PC controller owns one follower pointer (+15C).
            foreach (var previousFollower in _routines.Values.Where(
                routine => routine.FollowingPlayer).ToArray())
            {
                Finish(previousFollower);
            }
            // 56FF40 starts the two native chasing timers. Action 49 uses the first.
            var followerPlan = new NpcPlan((int)CampusAction.FollowMe, player, location.Room);
            var follower = new Routine(recipientSeat, followerPlan, running: false)
            {
                FollowingPlayer = true,
                Stage = RoutineStage.Following,
                LastFollowUpdate = _clock,
                Until = (ApproachFollowMinimumMilliseconds + Draw() % ApproachFollowDelayChoices) / CampusMillisecondsPerSecond,
            };
            _ = Draw();
            _routines[recipientSeat] = follower;

            return true;
        }
        int destination = _rooms.DismissalRoom(location.Room);
        if (destination >= 0 && destination != location.Room)
        {
            StartTravel(recipientSeat, (int)CampusAction.GoAway, destination);
        }

        return true;
    }

    internal void WalkCompanionToStationExit(int companionSeat, int destination, int variant)
    {
        if (!_actors.TryGetLocation(companionSeat, out var location) || location.Room != (int)CampusRoom.Station)
        {
            return;
        }

        var path = _rooms.PathToStationExit(location.Pose.Origin, destination, variant);
        var stationExitPlan = new NpcPlan((int)CampusAction.GoHome, null, (int)CampusRoom.Station);
        var routine = new Routine(companionSeat, stationExitPlan, running: false)
        {
            TravelOnly = true
        };
        if (Queue(routine, RoutineStage.Local, path))
        {
            _routines[companionSeat] = routine;
        }
    }

    private bool StartTravel(int travelerSeat, int travelActionId, int destination)
    {
        var plan = new NpcPlan(travelActionId, null, destination);
        var routine = new Routine(travelerSeat, plan, running: false)
        {
            TravelOnly = true,
        };
        if (!PrepareLeg(routine))
        {
            return false;
        }
        _routines[travelerSeat] = routine;

        return true;
    }

    private void InterruptForPlayer(int interruptedSeat)
    {
        foreach (var routine in _routines.Values.ToArray())
        {
            if (routine.Seat == interruptedSeat || !IsOrdinaryLink(routine) && (routine.Plan.TargetSeat == interruptedSeat ||
                routine.Plan.Action is >= FirstNativeInterruptionAction and <= LastNativeInterruptionAction && routine.Plan.AboutSeat == interruptedSeat))
            {
                Finish(routine);
            }
        }
    }

    private bool UpdateFollower(Routine routine)
    {
        if (!_actors.TryGetLocation(routine.Seat, out var follower))
        {
            Finish(routine);

            return true;
        }
        var player = _playerLocation();
        if (routine.LastPlayerRoom != player.Room)
        {
            routine.LastPlayerRoom = player.Room;
            routine.FollowElapsed = 0;
        }
        else if (_doorFollower != routine.Seat && follower.Room == player.Room && player.Room is < PublicActivityRoomLimit or > LastFollowerTimeoutPausedRoom)
        {
            routine.FollowElapsed += _clock - routine.LastFollowUpdate;
        }

        routine.LastFollowUpdate = _clock;
        if (routine.FollowElapsed >= routine.Until)
        {
            _social.RecordFollowTimeout(routine.Seat, _class.PlayerSeat);
            Finish(routine);

            return true;
        }
        if (routine.Stage == RoutineStage.Following)
        {
            if (follower.Room != player.Room || FlatDistance(follower.Pose.Origin, player.Pose.Origin) > FollowMaximumMatchingDistance)
            {
                PrepareLeg(routine);
            }

            return true;
        }

        return false;
    }

    private void AdvanceFollowerMotion(Routine routine)
    {
        if (routine.Stage is not (RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Approach or RoutineStage.Following) ||
            !_actors.TryGetLocation(routine.Seat, out var follower))
        {
            return;
        }

        var player = _playerLocation();
        bool sameRoom = follower.Room == player.Room;
        float distance = sameRoom ? follower.Pose.Origin.DistanceTo(player.Pose.Origin) : float.PositiveInfinity;
        if (sameRoom && distance < FollowContactDistance)
        {
            // Reverse-door spawns can remain inside NO_jimen until the authored entry finishes.
            if (routine.Stage == RoutineStage.RoomEntry)
            {
                routine.MotionPending = routine.Points.Count > 0;
            }
            else
            {
                routine.Points.Clear();
                routine.MotionPending = false;
                routine.Stage = RoutineStage.Following;
            }
            routine.MotionAdvanced = true;
            float animationRate = _actors.ControllerMotion(routine.Seat).Rate;
            _actors.SetMotion(
                routine.Seat,
                false,
                partner: _class.PlayerSeat,
                animationRate: animationRate);

            return;
        }
        if (routine.Stage is RoutineStage.Following or RoutineStage.Approach)
        {
            routine.Points.Clear();
            if (!PrepareLeg(routine))
            {
                return;
            }
        }

        float speed;
        if (sameRoom && distance is >= FollowContactDistance and <= FollowMaximumMatchingDistance)
        {
            var motion = IsManualPlayer(_class.PlayerSeat) && ManualPlayerMotion is { } manualMotion
                ? manualMotion() : _actors.ControllerMotion(_class.PlayerSeat);
            routine.Running = motion.Running;
            routine.AnimationRate = motion.Rate;
            var leader = _class.Roster[_class.PlayerSeat];
            speed = motion.Walking ? CampusMotion.MovementSpeed(leader, motion.Running, motion.Rate) : 0;
            _actors.SetMotion(
                routine.Seat,
                motion.Walking,
                motion.Running,
                partner: _class.PlayerSeat,
                animationRate: motion.Rate);
        }
        else
        {
            routine.Running = sameRoom;
            routine.AnimationRate = AnimationRate(routine);
            var member = _class.Roster[routine.Seat];
            speed = CampusMotion.MovementSpeed(member, routine.Running, FollowerCatchupMovementRate);
            float animationRate = routine.AnimationRate * MovementScaleFor(routine.Seat);
            _actors.SetMotion(
                routine.Seat,
                true,
                routine.Running,
                partner: _class.PlayerSeat,
                animationRate: animationRate);
        }

        // 5709C0 copies the leader's physical rate or supplies gait*10;
        // the NPC animation-speed setting must not multiply either again.
        float elapsed = (float)(_publicContactFrameMilliseconds / CampusMillisecondsPerSecond);
        float movementDistance = elapsed * speed;
        routine.MotionPending = Move(
            routine,
            follower.Room,
            follower.Pose,
            movementDistance);
        routine.MotionAdvanced = true;
    }
}
