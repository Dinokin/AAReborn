using Godot;
using AAReborn.Characters;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private void QueueModulePlayerSwitch(SelectedPlayerIdentity selected)
    {
        _activities.QueuePlayerSwitch(selected);
    }

    private int ReadModulePlayerDestination()
    {
        if (_autonomy?.AutoPlayerControlled == true)
            return _autonomy.ModuleDestination(_details.PlayerSeat) ?? _currentRoom;

        return Travel.ActivityDestination ?? _dismissalDestination ?? Travel.DestinationRoom ?? _currentRoom;
    }

    private void SetModuleConversationGust(bool enabled)
    {
        _conversation?.SetModuleGust(enabled);
    }

    private bool TryLaunchModuleEncounter()
    {
        if (_playerActivity || !CanCommitEncounterTerminal() || GameSession.Instance.Modules is not { } modules
            || modules.TakeScriptedEncounter(_details.PlayerSeat, _currentRoom) is not { } request)
            return false;

        if (EncountersRequested is null)
            modules.RejectScriptedEncounter();
        else
            RequestEncounters([request]);

        return true;
    }

    private void SwitchModulePlayerWhenIdle()
    {
        if (!RoomAvailable || _goingHome || _conversation is not null
            || HasActiveEncounter || _periodTransition is not null || _playerActivity)
            return;

        if (_activities.TakePlayerSwitch() is not { } selected || _world.ValidatePlayerSwitch(selected) is not { } playerSwitch)
            return;

        var previousLocation = new CampusActorLocation(_currentRoom, _actor.Transform);
        _autonomy?.PrepareModulePlayerSwitch(selected.Seat);
        StopWalking();
        if (_map.Visible)
            _map.Close();

        var location = _world.TransferPlayerControl(playerSwitch, previousLocation);
        _population.RemoveAvatar(selected.Seat);
        _world.CommitPlayerSwitch(playerSwitch);
        _player = playerSwitch.Member;
        if (ShowRoom(location.Room))
            _actor.Transform = location.Pose;
        RefreshPlayerAppearance(force: true);
        _population.SetAutoPlayerAvatar(_avatar);
        ShowClassmates();
        _selectedRoomSeat = null;
        RefreshHud();
    }
}
