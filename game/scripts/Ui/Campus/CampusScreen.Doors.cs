using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private CampusEncounterRequest? _specialDoorEncounter;

    private void WalkToSpecialDoor(int destination)
    {
        if (!CanNavigate || _map.Visible || InDoorway || _autonomy?.PlayerFollower is not { } follower ||
            !CampusPlayerActivities.IsSpecialDoor(destination))
        {
            return;
        }

        var path = _room.PathToSpecialDoor(PlayerPosition, destination);
        if (path.Count == 0)
        {
            return;
        }

        var outcome = _autonomy.ResolveDoorInvitation(follower, Period, _currentRoom);
        if (outcome is null)
        {
            ShowNotice("This location is unavailable.");

            return;
        }
        _autonomy.TakeManualPlayerControl();
        StopWalking();
        switch (_autonomy.BeginDoorTrip(destination, follower, outcome))
        {
            case DoorTripResult.Refused:
                OpenConversation(follower, initialReply: new(outcome));
                return;
            case DoorTripResult.FollowerUnavailable:
                return;
            case DoorTripResult.Walking:
                break;
            default:
                throw new InvalidOperationException();
        }

        _playerActivity = true;
        SetWaypoints(path);
        RefreshHud();
    }

    private void ArriveAtSpecialDoor()
    {
        if (_autonomy?.DoorTrip is not { } trip)
        {
            return;
        }

        if (!_autonomy.ArriveWithFollower(trip))
        {
            StopWalking();
            RefreshHud();

            return;
        }
        StopWalking();
        var request = CampusPlayerActivities.ArriveAtSpecialDoor(trip, _details.PlayerSeat, _periodClock, TimedPeriod);

        // 574B80 opens the action-102 dialogue controller upon reaching the private room.
        OpenConversation(trip.Follower, initialReply: new(trip.Outcome, request));
    }

    private void BeginSpecialDoorEncounter(CampusEncounterRequest request)
    {
        _playerActivity = true;
        _specialDoorEncounter = request;
        RequestEncounters([request]);
        if (EncountersRequested is null)
            EncounterFinished(request);
    }

    private void CancelSpecialDoor()
    {
        if (_autonomy?.CancelDoorTrip() != true)
            return;

        _playerActivity = false;
    }

    internal void EncounterFinished(CampusEncounterRequest request)
    {
        if (_specialDoorEncounter != request)
            return;

        _specialDoorEncounter = null;
        _playerActivity = false;
        RefreshHud();
    }
}
