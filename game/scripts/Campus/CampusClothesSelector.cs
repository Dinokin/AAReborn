using System.Globalization;
using System.Text;
using Godot;

public partial class CampusClothesSelector : ClassMenuScreen
{
    private const string LayoutFile = "ClothSelectUI.lst";
    private static readonly (WardrobeSlot Slot, string Label)[] Outfits =
    [
        (WardrobeSlot.Uniform, "Uniform"),
        (WardrobeSlot.Sports, "Sports"),
        (WardrobeSlot.Swimsuit, "Swimsuit"),
        (WardrobeSlot.Club, "Club"),
    ];
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(932)!;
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
        if (!sprites.TryGetValue("下地", out var background) || !sprites.TryGetValue("Now", out var current))
        {
            throw new InvalidDataException("The original clothing selector layout is missing.");
        }

        AddArt("Panel", background);
        for (int index = 0; index < Outfits.Length; index++)
        {
            var outfit = Outfits[index];
            int selectedOutfit = (int)outfit.Slot;
            string key = FormattableString.Invariant($"SEL_{selectedOutfit:00}");
            var sprite = sprites[key];
            var button = new TextureButton
            {
                Name = $"Outfit{selectedOutfit}",
                AccessibilityName = outfit.Label,
                Position = sprite.Bounds.Position,
                Size = sprite.Bounds.Size,
                IgnoreTextureSize = true,
            };
            AddChild(button);
            StyleButton(button, sprite.File, sprite.File);
            button.Pressed += () =>
            {
                SelectOutfit(selectedOutfit);
            };
            if (selectedOutfit == _currentOutfit)
            {
                var highlight = current with { Bounds = sprite.Bounds };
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
        byte[]? data = Assets.Instance.ReadMember("jg2p00_00_00", LayoutFile);
        if (data is null)
        {
            return sprites;
        }

        var textures = new List<string>();
        bool spriteRows = false;
        using var reader = new StringReader(ShiftJis.GetString(data));
        while (reader.ReadLine() is { } line)
        {
            if (line == "SP")
            {
                spriteRows = true;
            }

            string[] fields = line.Split('\t');
            if (!spriteRows && fields.Length >= 3)
            {
                textures.Add(fields[2]);
            }
            else if (spriteRows && fields.Length >= 6 &&
                int.TryParse(fields[1], CultureInfo.InvariantCulture, out int texture) &&
                texture >= 0 && texture < textures.Count &&
                int.TryParse(fields[2], CultureInfo.InvariantCulture, out int width) &&
                int.TryParse(fields[3], CultureInfo.InvariantCulture, out int height) &&
                int.TryParse(fields[4], CultureInfo.InvariantCulture, out int x) &&
                int.TryParse(fields[5], CultureInfo.InvariantCulture, out int y))
            {
                var bounds = new Rect2(
                    x,
                    y,
                    width,
                    height);
                sprites[fields[0]] = new Sprite(textures[texture], bounds);
            }
        }

        return sprites;
    }
}
