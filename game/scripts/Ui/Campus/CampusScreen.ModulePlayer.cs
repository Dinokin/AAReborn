using Godot;
using AAReborn.Characters;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private SelectedPlayerIdentity? _modulePlayerSelection;

    private void QueueModulePlayerSwitch(SelectedPlayerIdentity selected)
    {
        _modulePlayerSelection = selected;
    }

    private int ReadModulePlayerDestination()
    {
        if (_autonomy?.AutoPlayerControlled == true)
            return _autonomy.ModuleDestination(_details.PlayerSeat) ?? _currentRoom;

        return _activityTravelDestination ?? _dismissalDestination ?? (_route.Count == 0 ? _currentRoom : _route.Last());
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
        if (_modulePlayerSelection is not { } selected || !RoomAvailable || _goingHome || _conversation is not null
            || HasActiveEncounter || _periodTransition is not null || _playerActivity)
            return;

        _modulePlayerSelection = null;
        if (_details.PlayerSeat == selected.Seat || !_details.Roster.TryGetValue(selected.Seat, out var member) || member.CharacterId != selected.CharacterId)
            return;

        int previous = _details.PlayerSeat;
        var previousLocation = new CampusActorLocation(_currentRoom, _actor.Transform);
        _autonomy?.PrepareModulePlayerSwitch(selected.Seat);
        StopWalking();
        if (_map.Visible)
            _map.Close();

        var location = _world.TransferPlayerControl(previous, selected.Seat, previousLocation);
        _population.RemoveAvatar(selected.Seat);
        _details.SelectedPlayer = selected;
        _player = member;
        if (ShowRoom(location.Room))
            _actor.Transform = location.Pose;
        RefreshPlayerAppearance(force: true);
        _population.SetAutoPlayerAvatar(_avatar);
        ShowClassmates();
        _selectedRoomSeat = null;
        RefreshHud();
    }
}
