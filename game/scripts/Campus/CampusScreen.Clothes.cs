using Godot;

public partial class CampusScreen
{
    private const double ClothesFadeSeconds = 0.5;
    private const int ClothesFadeLegCount = 2;
    private Transform3D? _clothesArrival;
    private CampusClothesSelector? _clothesSelector;
    private ColorRect? _clothesFade;
    private double _clothesFadeElapsed;

    private bool CanChangeClothes()
    {
        int lockerRoomId = (int)CampusRoom.MaleLockerRoom + _player.Gender;

        return CanNavigate && !_map.Visible && !InDoorway && _currentRoom == lockerRoomId &&
            _autonomy?.IsPlayerSlapRecovering != true;
    }

    private void WalkToClothes()
    {
        if (!CanChangeClothes())
        {
            return;
        }

        var path = _room.PathToClothes(_actor.Position);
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
        _actor.Rotation = new Vector3(0, yaw, 0);
        _avatar?.SetWalking(false);
        StopNpcVoice();
        _playerActivity = true;
        PauseRoomActors(true);
        var selector = new CampusClothesSelector
        {
            Name = "ClothesSelector"
        };
        int outfit = _population.SchoolDay.Outfit(_details.PlayerSeat);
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
        if (_clothesSelector is null || _clothesFade is not null || AutoPlayer)
        {
            return;
        }

        if (_population.SchoolDay.ChangeOutfit(_details.PlayerSeat, outfit))
        {
            // 4D95E0 reloads even when the selected outfit equals the current one.
            RefreshPlayerAppearance(force: true);
            CueRequested?.Invoke(CampusCue.Confirm);
        }
        CloseClothesSelector();
    }

    private void CloseClothesSelector()
    {
        if (_clothesSelector is null || _clothesFade is not null)
        {
            return;
        }

        _clothesFadeElapsed = 0;
        _clothesFade = new ColorRect
        {
            Name = "ClothesFade",
            Color = Colors.Transparent,
            MouseFilter = MouseFilterEnum.Stop,
        };
        AddChild(_clothesFade);
        _clothesFade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    private bool ProcessClothes(double delta)
    {
        if (_clothesSelector is null)
        {
            return false;
        }

        if (AutoPlayer)
        {
            CloseClothesSelector();
        }
        if (_clothesFade is not { } fade)
        {
            return true;
        }

        // 4D9811 requests 500 ms out and 500 ms back in; campus time stays paused.
        _clothesFadeElapsed += delta;
        double opacity = _clothesFadeElapsed / ClothesFadeSeconds;
        if (_clothesFadeElapsed >= ClothesFadeSeconds)
        {
            _clothesSelector.Hide();
            opacity = ClothesFadeLegCount - opacity;
        }
        float alpha = (float)Math.Clamp(opacity, 0, 1);
        fade.Color = new Color(
            0,
            0,
            0,
            alpha);
        if (_clothesFadeElapsed >= ClothesFadeSeconds * ClothesFadeLegCount)
        {
            _clothesSelector.QueueFree();
            _clothesSelector = null;
            fade.QueueFree();
            _clothesFade = null;
            _playerActivity = false;
            PauseRoomActors(false);
            RefreshHud();
        }

        return true;
    }
}
