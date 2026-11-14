using System.Buffers.Binary;
using Godot;

public partial class WardrobeScreen
{
    private static readonly string[] PartNames =
    [
        "Top 1", "Top 2", "Top 3", "Top 4", "Bottom 1", "Bottom 2", "Underwear", "Socks", "Indoor shoes", "Outdoor shoes"
    ];
    private static readonly string[] FemaleSocks = ["No socks", "Knee socks", "Short socks", "Loose socks", "Ankle socks"];
    private static readonly Rect2 PaletteBounds = new(
        9,
        25,
        216,
        142);
    private static readonly Rect2 BrightnessBounds = new(
        230,
        27,
        13,
        138);
    private const int PatternRows = 6;

    private Control _socksPanel = null!;
    private Control _lengthPanel = null!;
    private Control _partsPanel = null!;
    private Control _colorPanel = null!;
    private Control _adjustPanel = null!;
    private Control _patternPanel = null!;
    private readonly List<TextureButton> _socksButtons = [];
    private readonly List<TextureButton> _lengthButtons = [];
    private readonly List<TextureButton> _partButtons = [];
    private readonly List<TextureButton> _patternButtons = [];
    private TextureButton _patternUp = null!;
    private TextureButton _patternDown = null!;
    private TextureButton _textureTab = null!;
    private TextureButton _shadowTab = null!;
    private TextureRect _paletteCursor = null!;
    private TextureRect _brightnessCursor = null!;
    private TextureRect _hueCursor = null!;
    private TextureRect _lightnessCursor = null!;
    private ColorRect _currentColor = null!;
    private ColorRect _copiedColor = null!;
    private TextureButton _paste = null!;
    private uint? _clipboard;
    private Vector3 _paletteHsv;
    private int _part = -1;
    private int _patternStyle = -1;
    private int _patternPart = -1;
    private int _patternOffset;
    private bool _adjustShadow;
    private IReadOnlyList<WardrobePatterns.Choice> _patterns = [];

    private void BuildEditingPanels()
    {
        int offset = _expandedClothes ? 128 : 0;
        _socksPanel = AddPanel("SocksPanel", new Rect2(
            8,
            240 + offset,
            256,
            88), "sp_00_01_00_00.tga");
        int sockOptions = Member.Gender == 0 ? 2 : 5;
        for (int index = 0; index < sockOptions; index++)
        {
            int choice = index;
            var button = AddButton(
                $"Socks{index}",
                new Rect2(
                    12 + index * 48,
                    32,
                    40,
                    40),
                () => SetSelection(5, choice),
                _socksPanel);
            button.TextureNormal = Texture($"sp_00_01_{(Member.Gender == 0 ? 2 : 1):D2}_{index:D2}.tga");
            button.AccessibilityName = Member.Gender == 0 ? (index == 0 ? "No socks" : "Socks") : FemaleSocks[index];
            AddSelection(button);
            _socksButtons.Add(button);
        }

        _lengthPanel = AddPanel("SkirtLength", new Rect2(
            8,
            336 + offset,
            256,
            72), "sp_00_02_00_00.tga");
        for (int index = 0; index < 2; index++)
        {
            int choice = index;
            var button = AddButton(
                index == 0 ? "Long" : "Short",
                new Rect2(
                    16 + index * 120,
                    32,
                    104,
                    24),
                () => SetSelection(4, choice),
                _lengthPanel);
            AddSelection(button);
            _lengthButtons.Add(button);
        }

        _partsPanel = AddPanel("Parts", new Rect2(
            1016,
            64,
            256,
            136), "sp_00_04_00_00.tga");
        for (int index = 0; index < PartNames.Length; index++)
        {
            int part = index;
            var button = AddButton(
                $"Part{part}",
                new Rect2(
                    12 + index % 5 * 48,
                    32 + index / 5 * 48,
                    40,
                    40),
                () => SelectPart(part),
                _partsPanel);
            button.TextureNormal = Texture($"sp_00_04_01_{index:D2}.tga");
            button.AccessibilityName = PartNames[index];
            AddSelection(button);
            _partButtons.Add(button);
        }

        BuildColorPanel();
        BuildPatternPanels();
    }

    private void BuildColorPanel()
    {
        _colorPanel = AddPanel("Color", new Rect2(
            1016,
            208,
            256,
            208), "sp_00_05_00_00.tga");
        AddDrag(
            "Palette",
            _colorPanel,
            PaletteBounds,
            PickPaletteColor,
            editPose: true);
        AddDrag(
            "Brightness",
            _colorPanel,
            BrightnessBounds,
            PickBrightness);
        _paletteCursor = AddArt(new Rect2(
            0,
            0,
            16,
            16), Texture("sp_00_05_01_01.tga"), _colorPanel);
        _brightnessCursor = AddArt(new Rect2(
            0,
            0,
            24,
            8), Texture("sp_00_05_01_00.tga"), _colorPanel);
        _currentColor = AddSwatch(_colorPanel, new Vector2(11, 180));
        _copiedColor = AddSwatch(_colorPanel, new Vector2(43, 180));
        _copiedColor.Hide();
        AddButton(
            "Copy",
            new Rect2(
                112,
                176,
                64,
                24),
            CopyColor,
            _colorPanel);
        _paste = AddButton(
            "Paste",
            new Rect2(
                184,
                176,
                64,
                24),
            PasteColor,
            _colorPanel);
        _paste.Disabled = true;
    }

    private void BuildPatternPanels()
    {
        _adjustPanel = AddPanel("TextureAdjustment", new Rect2(
            1016,
            208,
            256,
            208), "sp_00_06_00_00.tga");
        AddDrag(
            "Hue",
            _adjustPanel,
            new Rect2(
                24,
                50,
                208,
                20),
            point => SetAdjustment(point.X, hue: true),
            editPose: true);
        AddDrag(
            "Lightness",
            _adjustPanel,
            new Rect2(
                24,
                114,
                208,
                20),
            point => SetAdjustment(point.X, hue: false),
            editPose: true);
        var knob = Texture("sp_00_05_01_01.tga");
        _hueCursor = AddArt(new Rect2(
            0,
            52,
            16,
            16), knob, _adjustPanel);
        _lightnessCursor = AddArt(new Rect2(
            0,
            116,
            16,
            16), knob, _adjustPanel);
        _textureTab = AddButton(
            "Texture",
            new Rect2(
                8,
                176,
                50,
                24),
            () => SelectAdjustment(false),
            _adjustPanel);
        _shadowTab = AddButton(
            "Shadow",
            new Rect2(
                64,
                176,
                50,
                24),
            () => SelectAdjustment(true),
            _adjustPanel);
        AddSelection(_textureTab);
        AddSelection(_shadowTab);
        AddButton(
            "Reset",
            new Rect2(
                184,
                176,
                64,
                24),
            ResetAdjustment,
            _adjustPanel);

        _patternPanel = AddPanel("Texture", new Rect2(
            1016,
            424,
            256,
            232), "sp_00_07_00_00.tga");
        for (int index = 0; index < PatternRows; index++)
        {
            int row = index;
            var button = AddButton(
                $"Pattern{index}",
                new Rect2(
                    10,
                    27 + index * 32,
                    211,
                    32),
                () => SelectPattern(row),
                _patternPanel);
            var label = new Label
            {
                Name = "Text",
                Size = new Vector2(211, 32),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            button.AddChild(label);
            AddSelection(button);
            _patternButtons.Add(button);
        }
        _patternUp = AddButton(
            "Up",
            new Rect2(
                223,
                25,
                24,
                24),
            () => ScrollPatterns(-1),
            _patternPanel);
        _patternDown = AddButton(
            "Down",
            new Rect2(
                223,
                200,
                24,
                24),
            () => ScrollPatterns(1),
            _patternPanel);
    }

    private void RefreshEditingPanels()
    {
        var record = CurrentRecord();
        int styleId = WardrobeFile.StyleId(_wardrobe, _useCase);
        var style = _styles.Find(
            choice => choice.Style.Id == styleId).Style;
        int parts = style?.EditableParts ?? 0;
        _socksPanel.Visible = style?.SelectableSocks == true;
        _lengthPanel.Visible = Member.Gender == 1 && style?.Skirt == true;
        UpdateChoice(_socksButtons, record[5]);
        UpdateChoice(_lengthButtons, record[4]);

        _partsPanel.Visible = parts != 0;
        if (_part < 0 || (parts & (1 << _part)) == 0)
        {
            _part = parts == 0 ? -1 : System.Numerics.BitOperations.TrailingZeroCount(parts);
        }

        for (int part = 0; part < _partButtons.Count; part++)
        {
            _partButtons[part].Visible = (parts & (1 << part)) != 0;
        }

        UpdateChoice(_partButtons, _part);

        _patternPanel.Visible = Member.Gender == 1 && (_part == 6 || _part == 4 && style?.Skirt == true);
        int selected = _patternPanel.Visible ? WardrobePatterns.Read(record, _part == 4).Id : 0;
        if (_patternPanel.Visible && (_patternStyle != styleId || _patternPart != _part))
        {
            _patternStyle = styleId;
            _patternPart = _part;
            _adjustShadow = false;
            _patterns = WardrobePatterns.List(styleId, _part == 4);
            _patternOffset = 0;
            for (int index = 0; index < _patterns.Count; index++)
            {
                if (_patterns[index].Id == selected)
                {
                    _patternOffset = Math.Max(0, index - PatternRows + 1);
                }
            }
        }
        bool patternSelected = selected > 0 && _patterns.Any(
            choice => choice.Id == selected);
        _adjustPanel.Visible = patternSelected;
        _colorPanel.Visible = _part >= 0 && !patternSelected;
        if (_patternPanel.Visible)
        {
            RefreshPatterns();
        }

        if (_colorPanel.Visible)
        {
            LoadColor();
        }

        if (_adjustPanel.Visible)
        {
            RefreshAdjustment();
        }
    }

    private void SetSelection(int offset, int choice)
    {
        var record = CurrentRecord();
        if (record[offset] == choice)
        {
            return;
        }

        record[offset] = (byte)choice;
        RefreshEditingPanels();
        if (offset == 4)
        {
            _preview.ChangeSkirtLength();
        }
        else
        {
            _preview.ChangeLegwear(_part == 9);
        }

        _preview.ChangeWardrobePose();
        SelectionChanged?.Invoke();
    }

    private void SelectPart(int part)
    {
        if (_part == part)
        {
            return;
        }

        bool shoeChanged = (_part == 9) != (part == 9);
        _part = part;
        _adjustShadow = false;
        RefreshEditingPanels();
        if (shoeChanged)
        {
            _preview.ChangeLegwear(_part == 9);
        }

        _preview.ChangeWardrobePose(underwear: part == 6);
        SelectionChanged?.Invoke();
    }

    private uint ReadPartColor()
    {
        return BinaryPrimitives.ReadUInt32LittleEndian(CurrentRecord()[(8 + _part * 4)..]);
    }

    private void WritePartColor(uint color)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(CurrentRecord()[(8 + _part * 4)..], color);
    }

    private void SetColor(Vector3 hsv)
    {
        _paletteHsv = hsv;
        var color = Color.FromHsv(hsv.X, hsv.Y, hsv.Z);
        uint rgb = ((uint)color.R8 << 16) | ((uint)color.G8 << 8) | (uint)color.B8;
        uint current = ReadPartColor();
        if ((current & 0xffffff) != rgb)
        {
            WritePartColor((current & 0xff000000) | rgb);
            _preview.OutfitPartChanged(_part);
        }
        RefreshColor();
    }

    private static Color RgbColor(uint color)
    {
        return Color.Color8((byte)(color >> 16), (byte)(color >> 8), (byte)color);
    }

    private void PickPaletteColor(Vector2 point)
    {
        SetColor(new Vector3(point.X, 1 - point.Y, _paletteHsv.Z));
    }

    private void PickBrightness(Vector2 point)
    {
        SetColor(new Vector3(_paletteHsv.X, _paletteHsv.Y, 1 - point.Y));
    }

    private void LoadColor()
    {
        var current = RgbColor(ReadPartColor());
        _paletteHsv = new Vector3(current.H, current.S, current.V);
        RefreshColor();
    }

    private void RefreshColor()
    {
        var color = RgbColor(ReadPartColor());
        _currentColor.Color = color;
        _paletteCursor.Position = PaletteBounds.Position + PaletteBounds.Size * new Vector2(_paletteHsv.X, 1 - _paletteHsv.Y) - _paletteCursor.Size / 2;
        _brightnessCursor.Position = new Vector2(225, BrightnessBounds.Position.Y + BrightnessBounds.Size.Y * (1 - _paletteHsv.Z) - 4);
    }

    private void CopyColor()
    {
        uint color = ReadPartColor();
        _clipboard = color;
        _copiedColor.Color = RgbColor(color);
        _copiedColor.Show();
        _paste.Disabled = false;
        SelectionChanged?.Invoke();
    }

    private void PasteColor()
    {
        if (_clipboard is not { } color)
        {
            return;
        }

        WritePartColor(color);
        LoadColor();
        _preview.OutfitPartChanged(_part);
        SelectionChanged?.Invoke();
    }

    private void RefreshPatterns()
    {
        int selected = WardrobePatterns.Read(CurrentRecord(), _part == 4).Id;
        for (int row = 0; row < _patternButtons.Count; row++)
        {
            var button = _patternButtons[row];
            int index = _patternOffset + row;
            button.Visible = index < _patterns.Count;
            if (!button.Visible)
            {
                continue;
            }

            var choice = _patterns[index];
            button.AccessibilityName = choice.Label;
            button.GetNode<Label>("Text").Text = choice.Label;
            button.GetNode<Panel>("Selection").Visible = choice.Id == selected;
        }
        _patternUp.Disabled = _patternOffset == 0;
        _patternDown.Disabled = _patternOffset + PatternRows >= _patterns.Count;
    }

    private void ScrollPatterns(int step)
    {
        _patternOffset = Math.Clamp(_patternOffset + step, 0, Math.Max(0, _patterns.Count - PatternRows));
        RefreshPatterns();
    }

    private void SelectPattern(int row)
    {
        int index = _patternOffset + row;
        if (index >= _patterns.Count)
        {
            return;
        }

        bool skirt = _part == 4;
        var settings = WardrobePatterns.Read(CurrentRecord(), skirt);
        int id = _patterns[index].Id;
        if (settings.Id == id)
        {
            return;
        }

        WardrobePatterns.Write(CurrentRecord(), skirt, settings with
        {
            Id = id
        });
        RefreshEditingPanels();
        _preview.OutfitPartChanged(_part);
        _preview.ChangeWardrobePose();
        SelectionChanged?.Invoke();
    }

    private void SelectAdjustment(bool shadow)
    {
        _adjustShadow = shadow;
        RefreshAdjustment();
        SelectionChanged?.Invoke();
    }

    private void RefreshAdjustment()
    {
        var settings = WardrobePatterns.Read(CurrentRecord(), _part == 4);
        int hue = _adjustShadow ? settings.ShadowHue : settings.Hue;
        int lightness = _adjustShadow ? settings.ShadowLightness : settings.Lightness;
        _hueCursor.Position = new Vector2(16 + 208 * Mathf.Clamp((hue + 359) / 718f, 0, 1), 52);
        _lightnessCursor.Position = new Vector2(16 + 208 * Mathf.Clamp((lightness + 100) / 200f, 0, 1), 116);
        _textureTab.GetNode<Panel>("Selection").Visible = !_adjustShadow;
        _shadowTab.GetNode<Panel>("Selection").Visible = _adjustShadow;
    }

    private void SetAdjustment(float position, bool hue)
    {
        bool skirt = _part == 4;
        var settings = WardrobePatterns.Read(CurrentRecord(), skirt);
        int value = hue
            ? Mathf.RoundToInt(Mathf.Lerp(WardrobePatterns.MinHue, WardrobePatterns.MaxHue, position))
            : Mathf.RoundToInt(Mathf.Lerp(WardrobePatterns.MinLightness, WardrobePatterns.MaxLightness, position));
        var edited = (hue, _adjustShadow) switch
        {
            (true, true) => settings with
            {
                ShadowHue = value
            },
            (true, false) => settings with
            {
                Hue = value
            },
            (false, true) => settings with
            {
                ShadowLightness = value
            },
            _ => settings with
            {
                Lightness = value
            },
        };
        if (edited != settings)
        {
            WardrobePatterns.Write(CurrentRecord(), skirt, edited);
            RefreshAdjustment();
            _preview.OutfitPartChanged(_part);
        }
    }

    private void ResetAdjustment()
    {
        bool skirt = _part == 4;
        var settings = WardrobePatterns.Read(CurrentRecord(), skirt);
        settings = _adjustShadow ? settings with
        {
            ShadowHue = 0,
            ShadowLightness = 0
        } : settings with
        {
            Hue = 0,
            Lightness = 0
        };
        WardrobePatterns.Write(CurrentRecord(), skirt, settings);
        RefreshAdjustment();
        _preview.OutfitPartChanged(_part);
        SelectionChanged?.Invoke();
    }

    private static void UpdateChoice(List<TextureButton> buttons, int index)
    {
        for (int i = 0; i < buttons.Count; i++)
        {
            buttons[i].GetNode<Panel>("Selection").Visible = i == index;
        }
    }

    private Control AddPanel(string name, Rect2 bounds, string art)
    {
        var panel = new Control
        {
            Name = name,
            Position = bounds.Position,
            Size = bounds.Size,
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(panel);
        AddArt(new Rect2(Vector2.Zero, bounds.Size), Texture(art), panel);

        return panel;
    }

    private static ColorRect AddSwatch(Control parent, Vector2 position)
    {
        var swatch = new ColorRect
        {
            Position = position,
            Size = new Vector2(17, 17),
            MouseFilter = MouseFilterEnum.Ignore
        };
        parent.AddChild(swatch);

        return swatch;
    }

    private void AddDrag(
        string name,
        Control panel,
        Rect2 bounds,
        Action<Vector2> change,
        bool editPose = false)
    {
        var target = new Control
        {
            Name = name,
            Position = bounds.Position,
            Size = bounds.Size
        };
        bool dragging = false;
        target.GuiInput += input =>
        {
            if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } button)
            {
                if (!button.Pressed && !dragging)
                {
                    return;
                }

                dragging = button.Pressed;
                if (dragging && editPose)
                {
                    _preview.ChangeWardrobePose();
                }

                change((button.Position / bounds.Size).Clamp(Vector2.Zero, Vector2.One));
                target.AcceptEvent();
            }
            else if (dragging && input is InputEventMouseMotion motion)
            {
                change((motion.Position / bounds.Size).Clamp(Vector2.Zero, Vector2.One));
                target.AcceptEvent();
            }
        };
        panel.AddChild(target);
    }
}
