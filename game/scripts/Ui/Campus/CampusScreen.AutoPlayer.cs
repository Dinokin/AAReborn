using Godot;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private bool _autoPlayerControl;
    private bool _listeningForPlayerStyle;

    private void SyncAutoPlayerControl()
    {
        if (_autonomy is not { } autonomy)
        {
            return;
        }

        if (!_listeningForPlayerStyle)
        {
            _listeningForPlayerStyle = true;
            _population.PlayerStyleChanged += RefreshPlayerStyle;
            if (!ReferenceEquals(_player, _population.LowDetailMember(_details.PlayerSeat, _player)))
                RefreshPlayerStyle();
        }


        bool changed = _autoPlayerControl != AutoPlayer;
        if (AutoPlayer && !_autoPlayerControl)
        {
            StopWalking();
            if (_map.Visible)
            {
                _map.Close();
                PauseRoomActors(false);
            }
        }
        _autoPlayerControl = AutoPlayer;
        autonomy.SyncAutoPlayer(AutoPlayer);
        _population.SetAutoPlayerAvatar(_avatar);
        SetMeta("auto_player", AutoPlayer);
        if (changed)
        {
            RefreshHud();
        }
    }

    private void RefreshAutoPlayerPopulationPose()
    {
        _autonomy?.RefreshAutoPlayerPose();
    }

    private void RefreshPlayerStyle()
    {
        RefreshPlayerAppearance(force: true);
        _population.SetAutoPlayerAvatar(_avatar);
    }

    private void MirrorAutoPlayer()
    {
        if (_autonomy?.AutoPlayerControlled != true ||
            _world.Location(_details.PlayerSeat) is not { } location)
        {
            return;
        }

        if (location.Room != _currentRoom)
        {
            if (_room.CanShowRoom(location.Room) && ShowRoom(location.Room))
            {
                ShowClassmates();
            }
            else
            {
                _currentRoom = location.Room;
                SetMeta("room_id", location.Room);
            }
        }
        _world.SetPlayerLocation(location);
        _actor.Transform = location.Pose;
        _actor.Visible = _room.CanShowRoom(location.Room);
        RefreshPlayerAppearance();
        _avatar?.SetRoomFootwear(location.Room);
        if (_avatar is { } avatar)
        {
            bool carryingBag = _world.SchoolDay.CarryingBag(_details.PlayerSeat);
            avatar.SetCarryingBag(carryingBag);
        }
        _population.SetAutoPlayerAvatar(_avatar);
        if (Period == CampusPeriod.Evening && _autonomy.AutoPlayerFinishedDay)
        {
            Advance(false);
        }
    }

    private void RefreshPlayerAppearance(bool force = false)
    {
        var appearance = _world.SchoolDay.Appearance(_details.PlayerSeat);
        if (!force && _avatar?.Appearance == appearance)
        {
            return;
        }

        try
        {
            var replacement = CampusAvatar.Build(_population.LowDetailMember(_details.PlayerSeat, _player), appearance);
            _avatar?.QueueFree();
            _avatar = replacement;
            Travel.ResetAppliedMotion();
            _actor.AddChild(replacement);
            replacement.SetRoomFootwear(_currentRoom);
            bool carryingBag = _world.SchoolDay.CarryingBag(_details.PlayerSeat);
            replacement.SetCarryingBag(carryingBag);
        }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidDataException or NotSupportedException)
        {
            string modelLoadWarning = $"Could not load the player's campus model. {error.Message}";
            GD.PushWarning(modelLoadWarning);
        }
    }
}
