using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.AI;

namespace AAReborn.Gameplay.Actions;

internal enum DoorTripResult
{
    Refused,
    FollowerUnavailable,
    Walking
}

internal sealed partial class CampusAutonomy
{
    private int? _doorFollower;
    internal SpecialDoorTrip? DoorTrip
    {
        get; private set;
    }

    internal CampusSocialOutcome? ResolveDoorInvitation(int follower, CampusPeriod period, int room)
    {
        return _social.ResolveSpecialDoor(new(CampusAction.SpecialDoorEncounter, _class.PlayerSeat, follower, null), new(_class, period, room, RoomOccupants(room)), CampusRandom.Draw, beforeNpcTally: null);
    }

    internal DoorTripResult BeginDoorTrip(int destination, int follower, CampusSocialOutcome outcome)
    {
        if (outcome.Response != (int)CampusResponse.Accepted)
        {
            EndPlayerFollowing(follower);

            return DoorTripResult.Refused;
        }

        if (!ReserveDoorFollower(follower))
            return DoorTripResult.FollowerUnavailable;

        DoorTrip = new(destination, follower, outcome);

        return DoorTripResult.Walking;
    }

    internal bool ArriveWithFollower(SpecialDoorTrip trip)
    {
        if (PlayerFollower != trip.Follower)
            return false;

        EndPlayerFollowing(trip.Follower);

        return true;
    }

    internal bool CancelDoorTrip()
    {
        if (DoorTrip is null)
            return false;

        DoorTrip = null;
        ReleaseDoorFollower();

        return true;
    }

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
