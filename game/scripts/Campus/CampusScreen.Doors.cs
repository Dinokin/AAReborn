using Godot;

public partial class CampusScreen
{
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
            destination is < 45 or > 52)
        {
            return;
        }

        var path = _room.PathToSpecialDoor(_actor.Position, destination);
        if (path.Count == 0)
        {
            return;
        }

        var outcome = ClassSaves.Instance.Social.ResolveSpecialDoor(
            _details.PlayerSeat,
            follower,
            _details,
            _period,
            _currentRoom,
            _autonomy.RoomOccupants(_currentRoom));
        if (outcome is null)
        {
            _hud.ShowNotice("This location is unavailable.");

            return;
        }
        _autonomy.TakeManualPlayerControl();
        StopWalking();
        if (outcome.Response != 1)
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
            102,
            _details.PlayerSeat,
            trip.Follower,
            trip.Destination,
            CampusEncounterRoute.Invitation);
        RequestEncounters([trip.Request]);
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
