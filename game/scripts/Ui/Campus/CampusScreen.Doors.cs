using Godot;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private const int FirstSpecialDoorRoom = 45;
    private const int LastSpecialDoorRoom = 52;
    private const int SpecialDoorEncounterAction = (int)CampusAction.SpecialDoorEncounter;

    private sealed record SpecialDoorTrip(int Destination, int Follower, CampusSocialOutcome Outcome);
    private SpecialDoorTrip? _specialDoorTrip;
    private CampusEncounterRequest? _specialDoorEncounter;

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

        global::AAReborn.Gameplay.Class.Social.CampusSocialState socialState = GameSession.Instance.Social;
        int initiatorSeat = _details.PlayerSeat;
        int followerSeat = follower;
        global::AAReborn.Gameplay.Class.ClassData classDetails = _details;
        global::AAReborn.Gameplay.Campus.CampusPeriod periodArgument = _period;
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
            ShowNotice("This location is unavailable.");

            return;
        }
        _autonomy.TakeManualPlayerControl();
        StopWalking();
        if (outcome.Response != (int)CampusResponse.Accepted)
        {
            _autonomy.EndPlayerFollowing(follower);
            OpenConversation(follower, initialReply: new(outcome));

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
        if (_specialDoorTrip is not { } trip)
        {
            return;
        }

        if (_autonomy?.PlayerFollower != trip.Follower)
        {
            StopWalking();
            RefreshHud();

            return;
        }
        _autonomy.EndPlayerFollowing(trip.Follower);
        StopWalking();
        ApplyConversationCost(trip.Outcome);
        var request = new CampusEncounterRequest(
            SpecialDoorEncounterAction,
            _details.PlayerSeat,
            trip.Follower,
            trip.Destination,
            CampusEncounterRoute.Invitation);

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
        if (_specialDoorEncounter != request)
            return;

        _specialDoorEncounter = null;
        _playerActivity = false;
        RefreshHud();
    }
}
