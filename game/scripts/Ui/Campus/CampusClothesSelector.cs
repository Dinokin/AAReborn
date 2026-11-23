using System.Globalization;
using System.Text;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;

namespace AAReborn.Ui.Campus;

public partial class CampusClothesSelector : ClassMenuScreen
{
    private const string LayoutFile = "ClothSelectUI.lst";
    private const string LayoutPack = "jg2p00_00_00";
    private const int ShiftJisCodePage = 932;
    private const int TextureDefinitionFieldCount = 3;
    private const int TextureFileColumn = 2;
    private const int SpriteFieldCount = 6;
    private const int SpriteNameColumn = 0;
    private const int SpriteTextureColumn = 1;
    private const int SpriteWidthColumn = 2;
    private const int SpriteHeightColumn = 3;
    private const int SpriteXColumn = 4;
    private const int SpriteYColumn = 5;
    private static readonly (WardrobeSlot Slot, string Label)[] Outfits =
    [
        (WardrobeSlot.Uniform, "Uniform"),
        (WardrobeSlot.Sports, "Sports"),
        (WardrobeSlot.Swimsuit, "Swimsuit"),
        (WardrobeSlot.Club, "Club"),
    ];
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;
    private sealed record Sprite(string File, Rect2 Bounds);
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
        var sprites = ReadLayout();
        if (!sprites.TryGetValue("下地", out var background) || !sprites.TryGetValue("Now", out var currentMarker))
        {
            throw new InvalidDataException("The original clothing selector layout is missing.");
        }

        AddArt("Panel", background);
        for (int outfitIndex = 0; outfitIndex < Outfits.Length; outfitIndex++)
        {
            var outfit = Outfits[outfitIndex];
            int outfitSlot = (int)outfit.Slot;
            FormattableString choiceKey = $"SEL_{outfitSlot:00}";
            string spriteKey = FormattableString.Invariant(choiceKey);
            var sprite = sprites[spriteKey];
            var button = new TextureButton
            {
                Name = $"Outfit{outfitSlot}",
                AccessibilityName = outfit.Label,
                Position = sprite.Bounds.Position,
                Size = sprite.Bounds.Size,
                IgnoreTextureSize = true,
            };
            AddChild(button);
            StyleButton(button, sprite.File, sprite.File);
            button.Pressed += () =>
            {
                SelectOutfit(outfitSlot);
            };
            if (outfitSlot == _currentOutfit)
            {
                var highlight = currentMarker with
                {
                    Bounds = sprite.Bounds
                };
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
        {
            return;
        }

        _finished = true;
        EmitClosed();
    }

    private void SelectOutfit(int outfit)
    {
        if (_finished || !IsVisibleInTree())
        {
            return;
        }

        _finished = true;
        OutfitSelected?.Invoke(outfit);
    }

    private void AddArt(string name, Sprite sprite)
    {
        var art = new TextureRect
        {
            Name = name,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            Texture = Texture(sprite.File),
            Position = sprite.Bounds.Position,
            Size = sprite.Bounds.Size,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        AddChild(art);
    }

    private static Dictionary<string, Sprite> ReadLayout()
    {
        var sprites = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        byte[]? layoutBytes = Assets.Instance.ReadMember(LayoutPack, LayoutFile);
        if (layoutBytes is null)
        {
            return sprites;
        }

        var textures = new List<string>();
        bool spriteRows = false;
        string layout = ShiftJis.GetString(layoutBytes);
        using var reader = new StringReader(layout);
        while (reader.ReadLine() is { } line)
        {
            if (line == "SP")
            {
                spriteRows = true;
            }

            string[] columns = line.Split('\t');
            if (!spriteRows && columns.Length >= TextureDefinitionFieldCount)
            {
                textures.Add(columns[TextureFileColumn]);
            }
            else if (spriteRows && columns.Length >= SpriteFieldCount &&
                int.TryParse(columns[SpriteTextureColumn], CultureInfo.InvariantCulture, out int texture) &&
                texture >= 0 && texture < textures.Count &&
                int.TryParse(columns[SpriteWidthColumn], CultureInfo.InvariantCulture, out int width) &&
                int.TryParse(columns[SpriteHeightColumn], CultureInfo.InvariantCulture, out int height) &&
                int.TryParse(columns[SpriteXColumn], CultureInfo.InvariantCulture, out int x) &&
                int.TryParse(columns[SpriteYColumn], CultureInfo.InvariantCulture, out int y))
            {
                var bounds = new Rect2(
                    x,
                    y,
                    width,
                    height);
                string textureFile = textures[texture];
                sprites[columns[SpriteNameColumn]] = new Sprite(textureFile, bounds);
            }
        }

        return sprites;
    }
}
