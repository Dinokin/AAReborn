using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Content.Original;
using Godot;

namespace AAReborn.Ui.Campus;

public partial class CampusClothesSelector : ClassMenuScreen
{
    private static readonly (WardrobeSlot Slot, string Label)[] Outfits = [(WardrobeSlot.Uniform, "Uniform"), (WardrobeSlot.Sports, "Sports"), (WardrobeSlot.Swimsuit, "Swimsuit"), (WardrobeSlot.Club, "Club")];

    private int _currentOutfit;
    private bool _finished;

    internal event Action<int>? OutfitSelected;

    internal void Configure(int currentOutfit)
    {
        _currentOutfit = currentOutfit;
    }

    public override void _Ready()
    {
        CloseOnEscape = false;
        MouseFilter = MouseFilterEnum.Stop;
        PrepareButtonArt();
        Dictionary<string, OriginalCampusSprite> sprites = OriginalCampusLayouts.ReadClothesSelector(Assets.Instance.ReadMember);

        if (!sprites.TryGetValue("下地", out OriginalCampusSprite? background) || !sprites.TryGetValue("Now", out OriginalCampusSprite? currentMarker))
            throw new InvalidDataException("The original clothing selector layout is missing.");

        AddArt("Panel", background);

        for (var outfitIndex = 0; outfitIndex < Outfits.Length; outfitIndex++)
        {
            (WardrobeSlot Slot, string Label) outfit = Outfits[outfitIndex];
            var outfitSlot = (int)outfit.Slot;
            FormattableString choiceKey = $"SEL_{outfitSlot:00}";
            string spriteKey = FormattableString.Invariant(choiceKey);
            OriginalCampusSprite sprite = sprites[spriteKey];
            var button = new TextureButton { Name = $"Outfit{outfitSlot}", AccessibilityName = outfit.Label, Position = sprite.Bounds.Position, Size = sprite.Bounds.Size, IgnoreTextureSize = true };
            AddChild(button);
            StyleButton(button, sprite.File, sprite.File);
            button.Pressed += () => { SelectOutfit(outfitSlot); };

            if (outfitSlot == _currentOutfit)
            {
                OriginalCampusSprite highlight = currentMarker with { Bounds = sprite.Bounds };
                AddArt("CurrentOutfit", highlight);
                button.GrabFocus();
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
        EmitClosed();
    }

    private void SelectOutfit(int outfit)
    {
        if (_finished || !IsVisibleInTree())
            return;

        _finished = true;
        OutfitSelected?.Invoke(outfit);
    }

    private void AddArt(string name, OriginalCampusSprite sprite)
    {
        var art = new TextureRect { Name = name, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, Texture = Assets.Instance.Texture(sprite.File), Position = sprite.Bounds.Position, Size = sprite.Bounds.Size, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(art);
    }
}