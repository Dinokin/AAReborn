namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private int? _doorFollower;

    internal int? PlayerFollower
    {
        get
        {
            return _routines.Values.FirstOrDefault(
                routine => routine.FollowingPlayer)?.Seat;
        }
    }

    internal bool ReserveDoorFollower(int seat)
    {
        if (!_routines.TryGetValue(seat, out var routine) || !routine.FollowingPlayer)
        {
            return false;
        }

        _doorFollower = seat;

        return true;
    }

    internal void ReleaseDoorFollower()
    {
        _doorFollower = null;
    }

    internal void EndPlayerFollowing(int seat)
    {
        if (_doorFollower == seat)
        {
            _doorFollower = null;
        }

        if (_routines.TryGetValue(seat, out var routine) && routine.FollowingPlayer)
        {
            Finish(routine);
        }
    }
}
