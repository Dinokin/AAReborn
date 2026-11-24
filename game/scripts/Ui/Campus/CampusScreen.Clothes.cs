using Godot;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private Transform3D? _clothesArrival;
    private CampusClothesSelector? _clothesSelector;

    private bool CanChangeClothes()
    {
        return CanNavigate && !_map.Visible && !InDoorway && _autonomy?.CanChangePlayerClothes(_currentRoom) == true;
    }

    private void WalkToClothes()
    {
        if (!CanChangeClothes())
        {
            return;
        }

        var path = _room.PathToClothes(PlayerPosition);
        if (path.Points.Count == 0)
        {
            return;
        }

        _autonomy?.TakeManualPlayerControl();
        StopWalking();
        _clothesArrival = path.Pose;
        SetWaypoints(path.Points);
    }

    private void OpenClothesSelector(Transform3D pose)
    {
        _clothesArrival = null;
        if (!CanChangeClothes())
        {
            return;
        }

        float yaw = Mathf.Atan2(pose.Basis.Z.X, pose.Basis.Z.Z);
        FacePlayer(yaw);
        SetPlayerRunning(false);
        StopNpcVoice();
        _playerActivity = true;
        PauseRoomActors(true);
        var selector = new CampusClothesSelector
        {
            Name = "ClothesSelector"
        };
        int outfit = _world.SchoolDay.Outfit(_details.PlayerSeat);
        selector.Configure(outfit);
        selector.OutfitSelected += ApplyClothes;
        selector.Closed += CloseClothesSelector;
        _clothesSelector = selector;
        AddChild(selector);
        selector.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        RefreshHud();
    }

    private void ApplyClothes(int outfit)
    {
        if (_clothesSelector is null || AutoPlayer)
            return;

        if (_autonomy is not null && _world.SchoolDay.ChangeOutfit(_details.PlayerSeat, outfit))
        {
            // 4D95E0 reloads even when the selected outfit equals the current one.
            RefreshPlayerAppearance(force: true);
            CueRequested?.Invoke(CampusCue.Confirm);
        }
        CloseClothesSelector();
    }

    private void CloseClothesSelector()
    {
        if (_clothesSelector is not { } selector)
            return;

        selector.QueueFree();
        RemoveChild(selector);
        _clothesSelector = null;
        _playerActivity = false;
        PauseRoomActors(false);
        RefreshHud();
    }
}
