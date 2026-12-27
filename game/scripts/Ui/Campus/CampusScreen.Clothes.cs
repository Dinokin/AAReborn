using AAReborn.Gameplay.Campus;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private CampusClothesSelector? _clothesSelector;

    private bool CanChangeClothes() => ReadControlAvailability().CanUseRoomControls && _autonomy?.CanChangePlayerClothes(_currentRoom) == true;

    private void WalkToClothes()
    {
        if (!CanChangeClothes())
            return;

        WalkToHotspot(CampusRouteAction.Clothes, _room.PathToClothes(PlayerPosition));
    }

    private void OpenClothesSelector(float yaw)
    {
        if (!CanChangeClothes())
            return;

        FacePlayer(yaw);
        StopPlayerRunning();
        StopNpcVoice();
        _simulation.HoldPlayerForPresentation();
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
            RefreshPlayerAppearance(true);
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
        _simulation.ReleasePlayer();
        PauseRoomActors(false);
        RefreshHud();
    }
}