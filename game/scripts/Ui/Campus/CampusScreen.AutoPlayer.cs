using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private bool _autoPlayerControl;
    private bool RoomProjectionPending => RoomAvailable && _currentRoom != _room.PresentedRoom;

    private void SyncAutoPlayerControl()
    {
        if (_autonomy is not { } autonomy)
            return;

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

        if (changed)
        {
            SetMeta("auto_player", _autoPlayerControl);
            RefreshHud();
        }
    }

    private void RefreshModulePlayerAppearance(int seat)
    {
        if (seat == _details.PlayerSeat && _avatar is not null)
            RefreshPlayerAppearance();
    }

    private void DisconnectModulePlayerAppearance()
    {
        _world.SchoolDay.ModuleAppearanceChanged -= RefreshModulePlayerAppearance;
    }

    private void ProjectPlayerLocation(bool force = false)
    {
        if (HasPrivateDoorConversation)
            return;

        CampusActorLocation location = _world.PlayerLocation;
        bool wasPending = RoomProjectionPending;

        if (!force && (_autonomy is null || !_world.HasAutoPlayer) && !wasPending && location.Room == _room.PresentedRoom)
            return;

        // DEVIATION: original AAReborn acknowledged entry before the room could be shown. The view now confirms entry. Reason: missing art needs a retry.
        if (location.Room != _room.PresentedRoom && _room.CanShowRoom(location.Room) && _room.ShowRoom(location.Room, Period == CampusPeriod.Evening))
        {
            FinishRoomEntry(location.Room, null, true);
            ShowClassmates();
        }
        else if (location.Room != _currentRoom)
        {
            _currentRoom = location.Room;
            SetMeta("room_id", location.Room);
        }

        _actor.Transform = location.Pose;
        _actor.Visible = !_playerVisibilityBeforeEncounter.HasValue && _room.PresentedRoom == location.Room && (location.Room != (int)CampusRoom.Karaoke || !_hideKaraokePlayer);
        RefreshPlayerAppearance();
        _avatar?.SetRoomFootwear(location.Room);

        if (_avatar is { } avatar)
        {
            bool carryingBag = _world.SchoolDay.CarryingBag(_details.PlayerSeat);
            avatar.SetCarryingBag(carryingBag);
        }

        _population.SetAutoPlayerAvatar(_avatar);

        if (wasPending != RoomProjectionPending)
            RefreshHud();

        if (Period == CampusPeriod.Evening && _autonomy?.AutoPlayerFinishedDay == true)
            Advance(false);
    }

    private void RefreshPlayerAppearance(bool force = false)
    {
        CharacterAppearanceState appearance = _world.SchoolDay.Appearance(_details.PlayerSeat);

        if (!force && _avatar?.TryApplyAppearance(appearance) == true)
            return;

        try
        {
            if (force)
                _population.ParkPlayer(null);

            CampusAvatar? replacement = _population.TakePlayer(appearance);

            if (replacement is null)
            {
                replacement = !force && TakePreparedPlayer(appearance) is { } prepared ? CampusAvatar.Build(prepared) : CampusAvatar.Build(_player, appearance);
                replacement.UsesRosterClock = true;
            }

            if (_avatar is { } prior)
            {
                replacement.KeepStandingPhase(prior);

                // Keep the fitted outfit while a locker or shower temporarily changes the player's clothing.
                if (!force && prior.ConversationModel is not null && prior.Appearance.Clothing == ClothingPreviewState.Dressed && appearance.Clothing != ClothingPreviewState.Dressed)
                    _population.ParkPlayer(prior);
                else
                    prior.QueueFree();
            }

            if (replacement.GetParent() is null)
                _actor.AddChild(replacement);

            _avatar = replacement;
            replacement.SetRoomFootwear(_currentRoom);
            bool carryingBag = _world.SchoolDay.CarryingBag(_details.PlayerSeat);
            replacement.SetCarryingBag(carryingBag);

            _population.SetAutoPlayerAvatar(replacement);

            if (!_world.HasAutoPlayer)
            {
                replacement.SetAnimationRate(Travel.ManualMotion.Rate);
                replacement.SetRunning(Travel.ManualMotion.Running);
            }
        }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidDataException or NotSupportedException)
        {
            var modelLoadWarning = $"Could not load the player's campus model. {error.Message}";
            Assets.Log?.Warn(modelLoadWarning);
        }
    }
}