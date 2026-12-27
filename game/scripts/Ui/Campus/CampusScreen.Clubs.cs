using AAReborn.Gameplay.Campus;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private ClubPicker? _clubPicker;

    private bool CanChangeClub() => ReadControlAvailability().CanUseRoomControls && _details.Clubs.Count > 0;

    private void WalkToClubDesk()
    {
        if (!CanChangeClub())
            return;

        WalkToHotspot(CampusRouteAction.ClubDesk, _room.PathToClubDesk(PlayerPosition));
    }

    private void OpenClubPicker(float yaw)
    {
        StopPlayerRunning();

        if (!CanChangeClub())
            return;

        FacePlayer(yaw);
        StopNpcVoice();
        _simulation.HoldPlayerForPresentation();
        PauseRoomActors(true);

        var picker = new ClubPicker
        {
            Name = "ClubPicker",
            Clubs = _details.Clubs,
            SelectedClub = _player.Club,
            MouseFilter = MouseFilterEnum.Stop
        };

        picker.SelectionChanged += () => CueRequested?.Invoke(CampusCue.Open);
        picker.Confirmed += ApplyPlayerClub;
        picker.Closed += CancelClubPicker;
        _clubPicker = picker;
        AddChild(picker);
        picker.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        RefreshHud();
    }

    private void ApplyPlayerClub(int club)
    {
        if (AutoPlayer)
            return;

        if (_player.Club != club)
            ChangeClub(_details.PlayerSeat, club);

        CueRequested?.Invoke(CampusCue.Confirm);
        CloseClubPicker();
    }

    private void CancelClubPicker()
    {
        CueRequested?.Invoke(CampusCue.Back);
        CloseClubPicker();
    }

    private void CloseClubPicker()
    {
        _clubPicker!.QueueFree();
        RemoveChild(_clubPicker);
        _clubPicker = null;
        _simulation.ReleasePlayer();
        PauseRoomActors(false);
        RefreshHud();
    }
}