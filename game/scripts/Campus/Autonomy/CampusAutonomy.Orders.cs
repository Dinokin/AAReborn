using Godot;

internal sealed partial class CampusAutonomy
{
    private const int LastPrivateFollowerRoom = 60;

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

        int seat = outcome.RecipientSeat;
        if (!CanStartPlayerActivity(seat) || !_actors.TryGetLocation(seat, out var location))
        {
            return true;
        }

        InterruptForPlayer(seat);
        if (outcome.Action == (int)CampusAction.FollowMe)
        {
            // The original PC controller owns one follower pointer (+15C).
            foreach (var previous in _routines.Values.Where(
                routine => routine.FollowingPlayer).ToArray())
            {
                Finish(previous);
            }
            // 56FF40 starts the two native chasing timers. Action 49 uses the first.
            var plan = new NpcPlan((int)CampusAction.FollowMe, player, location.Room);
            var follower = new Routine(seat, plan, running: false)
            {
                FollowingPlayer = true,
                Stage = Stage.Following,
                LastFollowUpdate = _clock,
                Until = (ApproachFollowMinimumMilliseconds + Draw() % ApproachFollowDelayChoices) / CampusMillisecondsPerSecond,
            };
            _ = Draw();
            _routines[seat] = follower;

            return true;
        }
        int destination = _rooms.DismissalRoom(location.Room);
        if (destination >= 0 && destination != location.Room)
        {
            StartTravel(seat, (int)CampusAction.GoAway, destination);
        }

        return true;
    }

    internal void WalkCompanionToStationExit(int seat, int destination, int variant)
    {
        if (!_actors.TryGetLocation(seat, out var location) || location.Room != (int)CampusRoom.Station)
        {
            return;
        }

        var path = _rooms.PathToStationExit(location.Pose.Origin, destination, variant);
        var plan = new NpcPlan((int)CampusAction.GoHome, null, (int)CampusRoom.Station);
        var routine = new Routine(seat, plan, running: false)
        {
            TravelOnly = true
        };
        if (Queue(routine, Stage.Local, path))
        {
            _routines[seat] = routine;
        }
    }

    private bool StartTravel(int seat, int action, int destination)
    {
        var plan = new NpcPlan(action, null, destination);
        var routine = new Routine(seat, plan, running: false)
        {
            TravelOnly = true,
        };
        if (!PrepareLeg(routine))
        {
            return false;
        }
        _routines[seat] = routine;

        return true;
    }

    private void InterruptForPlayer(int seat)
    {
        foreach (var routine in _routines.Values.ToArray())
        {
            if (routine.Seat == seat || !IsOrdinaryLink(routine) && (routine.Plan.TargetSeat == seat ||
                routine.Plan.Action is >= FirstNativeInterruptionAction and <= LastNativeInterruptionAction && routine.Plan.AboutSeat == seat))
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
        if (routine.FollowRoom != player.Room)
        {
            routine.FollowRoom = player.Room;
            routine.FollowElapsed = 0;
        }
        else if (_doorFollower != routine.Seat && follower.Room == player.Room && player.Room is < PublicActivityRoomLimit or > LastPrivateFollowerRoom)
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
        if (routine.Stage == Stage.Following)
        {
            if (follower.Room != player.Room || FlatDistance(follower.Pose.Origin, player.Pose.Origin) > FollowMaximumMatchingDistance)
            {
                PrepareLeg(routine);
            }

            return true;
        }

        return false;
    }
}
