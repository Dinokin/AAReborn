using Godot;

public partial class CampusScreen
{
    private const int FirstSpecialDoorRoom = 45;
    private const int LastSpecialDoorRoom = 52;
    private const int SpecialDoorEncounterAction = 102;

    private sealed class SpecialDoorTrip(int destination, int follower, CampusSocialOutcome outcome)
    {
        internal readonly int Destination = destination;
        internal readonly int Follower = follower;
        internal readonly CampusSocialOutcome Outcome = outcome;
        internal CampusEncounterRequest? Request;
    }

    private SpecialDoorTrip? _specialDoorTrip;

    private void WalkToSpecialDoor(int destination)
    {
        if (!CanNavigate || _map.Visible || InDoorway || _autonomy?.PlayerFollower is not { } follower ||
            destination is < FirstSpecialDoorRoom or > LastSpecialDoorRoom)
        {
            return;
        }

        var path = _room.PathToSpecialDoor(_actor.Position, destination);
        if (path.Count == 0)
        {
            return;
        }

        global::CampusSocialState socialState = GameSession.Instance.Social;
        int initiatorSeat = _details.PlayerSeat;
        int followerSeat = follower;
        global::ClassData classDetails = _details;
        global::CampusPeriod periodArgument = _period;
        int currentRoomArgument = _currentRoom;
        int occupantCount = _autonomy.RoomOccupants(_currentRoom);
        var outcome = socialState.ResolveSpecialDoor(
            initiatorSeat,
            followerSeat,
            classDetails,
            periodArgument,
            currentRoomArgument,
            occupantCount);
        if (outcome is null)
        {
            _hud.ShowNotice("This location is unavailable.");

            return;
        }
        _autonomy.TakeManualPlayerControl();
        StopWalking();
        if (outcome.Response != (int)CampusResponse.Accepted)
        {
            _autonomy.EndPlayerFollowing(follower);
            OpenConversation(follower, initialReply: outcome);

            return;
        }
        if (!_autonomy.ReserveDoorFollower(follower))
        {
            return;
        }

        _specialDoorTrip = new(destination, follower, outcome);
        _playerActivity = true;
        SetWaypoints(path);
        RefreshHud();
    }

    private void ArriveAtSpecialDoor()
    {
        if (_specialDoorTrip is not { Request: null } trip)
        {
            return;
        }

        if (_autonomy?.PlayerFollower != trip.Follower)
        {
            StopWalking();
            RefreshHud();

            return;
        }
        _avatar?.SetWalking(false);
        _autonomy.EndPlayerFollowing(trip.Follower);
        StopNpcVoice();
        ApplyConversationCost(trip.Outcome);
        trip.Request = new(
            SpecialDoorEncounterAction,
            _details.PlayerSeat,
            trip.Follower,
            trip.Destination,
            CampusEncounterRoute.Invitation);
        CampusEncounterRequest[] requests = [trip.Request];
        RequestEncounters(requests);
        if (EncountersRequested is null)
        {
            EncounterFinished(trip.Request);
        }
    }

    private void CancelSpecialDoor()
    {
        if (_specialDoorTrip is null)
        {
            return;
        }

        _specialDoorTrip = null;
        _autonomy?.ReleaseDoorFollower();
        _playerActivity = false;
    }

    internal void EncounterFinished(CampusEncounterRequest request)
    {
        if (_specialDoorTrip?.Request != request)
        {
            return;
        }

        CancelSpecialDoor();
        RefreshHud();
    }
}
