using AAReborn.Gameplay.Actions.Activities;
using AAReborn.Gameplay.Actions.Conversations;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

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

    internal SpecialDoorTrip? DoorTrip { get; private set; }

    internal CampusSocialOutcome? ResolveDoorInvitation(int follower, CampusPeriod period, int room) => _social.ResolveSpecialDoor(new CampusConversationRequest(CampusAction.SpecialDoorEncounter, _class.PlayerSeat, follower, null), new CampusConversationContext(_class, period, room, RoomOccupants(room)), CampusRandom.Draw, null);

    internal DoorTripResult BeginDoorTrip(int destination, int follower, CampusSocialOutcome outcome)
    {
        if (outcome.Response != (int)CampusResponse.Accepted)
        {
            EndPlayerFollowing(follower);

            return DoorTripResult.Refused;
        }

        if (!ReserveDoorFollower(follower))
            return DoorTripResult.FollowerUnavailable;

        DoorTrip = new SpecialDoorTrip(destination, follower, outcome);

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

    internal bool ReserveDoorFollower(int seat)
    {
        if (!_routines.TryGetValue(seat, out Routine? routine) || !routine.FollowingPlayer)
            return false;

        _doorFollower = seat;

        return true;
    }

    internal void ReleaseDoorFollower()
    {
        _doorFollower = null;
    }
}