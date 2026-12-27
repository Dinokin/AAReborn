using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Activities;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Rendering.Characters;
using AAReborn.Ui.Campus.Dialogue;
using Godot;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    internal bool HasPrivateDoorConversation => _conversation?.InitialReply?.Encounter is not null;

    private void WalkToSpecialDoor(int destination)
    {
        if (!ReadControlAvailability().CanUseRoomControls || _autonomy?.PlayerFollower is not { } follower || !CampusRoomRules.IsSpecialDoor(destination))
            return;

        IReadOnlyList<Vector3> path = _room.PathToSpecialDoor(PlayerPosition, destination);

        if (path.Count == 0)
            return;

        CampusSocialOutcome? outcome = _autonomy.ResolveDoorInvitation(follower, Period, _currentRoom);

        if (outcome is null)
        {
            ShowNotice("This location is unavailable.");

            return;
        }

        _autonomy.TakeManualPlayerControl();
        StopWalking();

        switch (_simulation.BeginDoorTrip(destination, follower, outcome))
        {
            case DoorTripResult.Refused:
                OpenConversation(follower, new ConversationPresentation(CampusContactKind.DoorReply)
                {
                    Door = new CampusConversation.DoorReply(outcome)
                });

                return;
            case DoorTripResult.FollowerUnavailable:
                return;
            case DoorTripResult.Walking:
                break;
            default:
                throw new InvalidOperationException();
        }

        SetWaypoints(path);
        RefreshHud();
    }

    private void ArriveAtSpecialDoor()
    {
        if (_autonomy?.DoorTrip is not { } trip)
            return;

        if (!_autonomy.ArriveWithFollower(trip))
        {
            StopWalking();
            RefreshHud();

            return;
        }

        StopWalking();
        CampusEncounterRequest request = CampusPlayerActivities.ArriveAtSpecialDoor(trip, _details.PlayerSeat, _periodClock, TimedPeriod);

        // 574B80 opens the action-102 dialogue controller upon reaching the private room.
        OpenConversation(trip.Follower, new ConversationPresentation(CampusContactKind.DoorReply)
        {
            Door = new CampusConversation.DoorReply(trip.Outcome, request)
        });
    }

    private void BeginSpecialDoorEncounter(CampusEncounterRequest request, CharacterModel.PreparedEncounterModels? partner = null)
    {
        _simulation.BeginSpecialDoorEncounter(request);
        RequestEncounters([request], partner);

        if (_worldEncounter != request)
            EncounterFinished(request);
    }

    internal void EncounterFinished(CampusEncounterRequest request, bool completed = false)
    {
        if (!_simulation.FinishSpecialDoorEncounter(request))
            return;

        RestoreUnstartedDoorPlacement();

        if (completed && CampusRoomRules.IsSpecialDoor(request.EncounterRoom))
            PlaceSpecialDoorReturn(request);

        RefreshHud();
    }

    private void RestoreUnstartedDoorPlacement()
    {
        if (_autonomy?.RestoreRenderedEncounterPose() == true)
            _actor.Transform = _world.PlayerLocation.Pose;
    }

    private void PlaceSpecialDoorReturn(CampusEncounterRequest request)
    {
        // 5AB8B0 returns the pair to the public room associated with the private room.
        var publicRoom = (int)CampusRoomRules.PublicRoom((CampusRoom)request.EncounterRoom);

        if (_currentRoom != publicRoom && !ShowRoom(publicRoom))
            return;

        int partner = request.InitiatorSeat == _details.PlayerSeat ? request.RecipientSeat : request.InitiatorSeat;
        _world.PlacePairedReturn(publicRoom, request.EncounterRoom, partner);
        _actor.Transform = _world.PlayerLocation.Pose;
        ShowClassmates();
    }
}