using Godot;
using AAReborn.Gameplay;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private int ReadModulePlayerDestination()
    {
        if (_autonomy?.AutoPlayerControlled == true)
            return _autonomy.ModuleDestination(_details.PlayerSeat) ?? _currentRoom;

        return Travel.ActivityDestination ?? Travel.DismissalDestination ?? Travel.DestinationRoom ?? _currentRoom;
    }

    private void SetModuleConversationGust(bool enabled)
    {
        _conversation?.SetModuleGust(enabled);
    }

    private bool TryLaunchModuleEncounter()
    {
        if (RoomProjectionPending || _playerActivity || !CanCommitEncounterTerminal() || GameSession.Instance.TakeScriptedEncounter(_details.PlayerSeat, _currentRoom) is not { } request)
            return false;

        if (EncountersRequested is null)
            GameSession.Instance.RejectCampusEncounter(request);
        else
            RequestEncounters([request]);

        return true;
    }

    private void SwitchModulePlayerWhenIdle()
    {
        if (!RoomAvailable || _goingHome || _conversation is not null
            || HasActiveEncounter || _periodTransition is not null || _playerActivity)
            return;

        if (GameSession.Instance.CommitCampusPlayerSwitch(_periodClock, _world) is not { } player)
            return;

        _player = player;
        StopWalking();
        if (_map.Visible)
            _map.Close();

        _population.RemoveAvatar(_details.PlayerSeat);
        _actor.Transform = _world.PlayerLocation.Pose;
        bool roomAlreadyPresented = _world.PlayerLocation.Room == _room.PresentedRoom;
        ProjectPlayerLocation();
        RefreshPlayerAppearance(force: true);
        _population.SetAutoPlayerAvatar(_avatar);
        if (roomAlreadyPresented)
            ShowClassmates();

        _selectedRoomSeat = null;
        RefreshHud();
    }
}
