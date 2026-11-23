using Godot;
using AAReborn.Gameplay.Campus;
using AAReborn.Ui.Menus;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private Transform3D? _clubDeskArrival;
    private ClubPicker? _clubPicker;

    private bool CanChangeClub()
    {
        return CanNavigate && !_map.Visible && !InDoorway && _details.Clubs.Count > 0;
    }

    private void WalkToClubDesk()
    {
        if (!CanChangeClub())
            return;

        var path = _room.PathToClubDesk(_actor.Position);
        if (path.Points.Count == 0)
            return;

        _autonomy?.TakeManualPlayerControl();
        StopWalking();
        _clubDeskArrival = path.Pose;
        SetWaypoints(path.Points);
    }

    private void OpenClubPicker(Transform3D desk)
    {
        _clubDeskArrival = null;
        _avatar?.SetWalking(false);
        if (!CanChangeClub())
            return;

        float yaw = Mathf.Atan2(desk.Basis.Z.X, desk.Basis.Z.Z);
        _actor.Rotation = new Vector3(0, yaw, 0);
        StopNpcVoice();
        _playerActivity = true;
        PauseRoomActors(true);
        var picker = new ClubPicker
        {
            Name = "ClubPicker",
            Clubs = _details.Clubs,
            MouseFilter = MouseFilterEnum.Stop,
        };
        picker.SelectionChanged += () => CueRequested?.Invoke(CampusCue.Open);
        picker.Confirmed += ApplyPlayerClub;
        picker.Closed += CancelClubPicker;
        _clubPicker = picker;
        AddChild(picker);
        picker.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        picker.SetSelection(_player.Club);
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
        _playerActivity = false;
        PauseRoomActors(false);
        RefreshHud();
    }
}
