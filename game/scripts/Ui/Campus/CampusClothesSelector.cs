using AAReborn.Characters.Appearance;
using AAReborn.Ui.Menus;
using Godot;

namespace AAReborn.Ui.Campus;

internal sealed partial class CampusClothesSelector : CampusPicker
{
    private int _currentOutfit;
    private bool _finished;

    internal event Action<int>? OutfitSelected;

    internal void Configure(int currentOutfit)
    {
        _currentOutfit = currentOutfit;
    }

    public override void _Ready()
    {
        WardrobeSlot[] slots = Enum.GetValues<WardrobeSlot>();
        BuildPicker(TextFor("campus.changeClothes", "Change clothes"), slots.Length, 184, 8);

        foreach (WardrobeSlot slot in slots)
        {
            string id = slot.ToString().ToLowerInvariant();
            Button button = AddOption((int)slot, $"Outfit{(int)slot}", TextFor("wardrobe." + id, slot.ToString()), GD.Load<Texture2D>($"res://game/textures/svgs/{id}.svg"));
            button.Pressed += () => SelectOutfit((int)slot);

            if ((int)slot == _currentOutfit)
            {
                button.ButtonPressed = true;
                button.GrabFocus(true);
            }
        }
    }

    public override void _Input(InputEvent input)
    {
        if (IsVisibleInTree() && input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right })
        {
            GetViewport().SetInputAsHandled();
            Back();
        }
    }

    public override void Back()
    {
        if (_finished)
            return;

        _finished = true;
        base.Back();
    }

    private void SelectOutfit(int outfit)
    {
        if (_finished || !IsVisibleInTree())
            return;

        _finished = true;
        OutfitSelected?.Invoke(outfit);
    }
}