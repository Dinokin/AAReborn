using Godot;

internal sealed partial class CampusAutonomy
{
    internal bool ExecutePlayerOrder(CampusSocialOutcome outcome)
    {
        int player = _class.PlayerSeat;
        if (outcome.Action is not (49 or 50 or 51))
            return false;
        if (outcome.InitiatorSeat != player || outcome.Action == 51)
            return true;
        int seat = outcome.RecipientSeat;
        if (!CanStartPlayerActivity(seat) || !_actors.TryGetLocation(seat, out var location))
            return true;
        InterruptForPlayer(seat);
        if (outcome.Action == 49)
        {
            // The original PC controller owns one follower pointer (+15C).
            foreach (var previous in _routines.Values.Where(routine => routine.FollowingPlayer).ToArray())
                Finish(previous);
            // 56FF40 starts the two native chasing timers. Action 49 uses the first.
            var follower = new Routine(seat, new NpcPlan(49, player, location.Room), running: false)
            {
                FollowingPlayer = true, Stage = Stage.Following, LastFollowUpdate = _clock,
                Until = (15000 + Draw() % 5001) / 1000.0,
            };
            _ = Draw();
            _routines[seat] = follower;
            return true;
        }
        int destination = _rooms.DismissalRoom(location.Room);
        if (destination >= 0 && destination != location.Room)
            StartTravel(seat, 50, destination, null);
        return true;
    }

    private bool StartMeeting(int seat)
    {
        foreach (var (requester, room) in _social.PendingMeetings(seat))
            if (StartTravel(seat, 51, room, requester))
                return true;
        return false;
    }

    internal void WalkCompanionToStationExit(int seat, int destination, int variant)
    {
        if (!_actors.TryGetLocation(seat, out var location) || location.Room != 39)
            return;
        var path = _rooms.PathToStationExit(location.Pose.Origin, destination, variant);
        var routine = new Routine(seat, new NpcPlan(27, null, 39), running: false) { TravelOnly = true };
        if (Queue(routine, Stage.Local, path))
            _routines[seat] = routine;
    }

    internal void MeetPlayer(int seat, int room)
    {
        int player = _class.PlayerSeat;
        if (_routines.TryGetValue(seat, out var routine) && routine.Stage == Stage.HoldingMeeting &&
            routine.MeetingRequester == player && routine.Plan.Room == room)
        {
            _social.CompleteMeeting(seat, player, room);
            Finish(routine);
        }
    }

    private bool StartTravel(int seat, int action, int destination, int? requester)
    {
        var routine = new Routine(seat, new NpcPlan(action, null, destination), running: false)
        {
            TravelOnly = true, MeetingRequester = requester,
        };
        if (!PrepareLeg(routine))
            return false;
        _routines[seat] = routine;
        return true;
    }

    private void InterruptForPlayer(int seat)
    {
        foreach (var routine in _routines.Values.ToArray())
            if (routine.Seat == seat || routine.Plan.TargetSeat == seat)
                Finish(routine);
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
        else if (_doorFollower != routine.Seat && follower.Room == player.Room && player.Room is < 40 or > 60)
            routine.FollowElapsed += _clock - routine.LastFollowUpdate;
        routine.LastFollowUpdate = _clock;
        if (routine.FollowElapsed >= routine.Until)
        {
            _social.RecordFollowTimeout(routine.Seat, _class.PlayerSeat);
            Finish(routine);
            return true;
        }
        if (routine.Stage == Stage.Following)
        {
            if (follower.Room != player.Room || FlatDistance(follower.Pose.Origin, player.Pose.Origin) > 13)
                PrepareLeg(routine);
            return true;
        }
        return false;
    }
}
