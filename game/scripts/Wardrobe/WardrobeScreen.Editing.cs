using System.Buffers.Binary;
using Godot;

public partial class WardrobeScreen
{
    private enum WardrobePart
    {
        None = -1,
        TopOne = 0,
        TopTwo = 1,
        TopThree = 2,
        TopFour = 3,
        BottomOne = 4,
        BottomTwo = 5,
        Underwear = 6,
        Socks = 7,
        IndoorShoes = 8,
        OutdoorShoes = 9,
    }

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
    private const int ExpandedEditingPanelOffset = 128;
    private const int WardrobeSocksOffset = 5;
    private const int WardrobeSkirtLengthOffset = 4;
    private const int WardrobePaletteOffset = 8;
    private const int MaleSockChoiceCount = 2;
    private const int FemaleSockChoiceCount = 5;
    private const int SocksPanelTop = 240;
    private const int SocksPanelHeight = 88;
    private const int SkirtLengthPanelTop = 336;
    private const int SkirtLengthPanelHeight = 72;
    private const int SocksGridLeft = 12;
    private const int SocksGridStep = 48;
    private const int EditingButtonTop = 32;
    private const int EditingIconSize = 40;
    private const int LengthChoiceCount = 2;
    private const int LengthChoiceLeft = 16;
    private const int LengthChoiceStep = 120;
    private const int LengthChoiceWidth = 104;
    private const int LengthChoiceHeight = 24;
    private const int PartGridColumns = 5;
    private const int PartGridLeft = 12;
    private const int PartGridTop = 32;
    private const int PartGridStep = 48;
    private const int PatternListTop = 27;
    private const int PatternListStep = 32;
    private const int PatternListLeft = 10;
    private const int PatternButtonWidth = 211;
    private const int PatternButtonHeight = 32;
    private const int BrightnessCursorLeft = 225;
    private const int BrightnessCursorHalfHeight = 4;
    private const int AdjustmentCursorLeft = 16;
    private const int AdjustmentCursorTravel = 208;
    private const int HueCursorTop = 52;
    private const int LightnessCursorTop = 116;
    private const int SwatchSize = 17;
    private static readonly Vector2 CurrentSwatchPosition = new(11, 180);
    private static readonly Vector2 CopiedSwatchPosition = new(43, 180);
    private static readonly Rect2 WardrobePartsPanelBounds = new(
        1016,
        64,
        256,
        136);
    private static readonly Rect2 WardrobeColorPanelBounds = new(
        1016,
        208,
        256,
        208);
    private static readonly Rect2 PaletteCursorBounds = new(
        0,
        0,
        16,
        16);
    private static readonly Rect2 BrightnessCursorBounds = new(
        0,
        0,
        24,
        8);
    private static readonly Rect2 CopyWardrobeColorBounds = new(
        112,
        176,
        64,
        24);
    private static readonly Rect2 PasteWardrobeColorBounds = new(
        184,
        176,
        64,
        24);
    private static readonly Rect2 HueDragBounds = new(
        24,
        50,
        208,
        20);
    private static readonly Rect2 LightnessDragBounds = new(
        24,
        114,
        208,
        20);
    private static readonly Rect2 HueCursorBounds = new(
        0,
        52,
        16,
        16);
    private static readonly Rect2 LightnessCursorBounds = new(
        0,
        116,
        16,
        16);
    private static readonly Rect2 TextureAdjustmentTabBounds = new(
        8,
        176,
        50,
        24);
    private static readonly Rect2 ShadowAdjustmentTabBounds = new(
        64,
        176,
        50,
        24);
    private static readonly Rect2 WardrobePatternPanelBounds = new(
        1016,
        424,
        256,
        232);
    private static readonly Rect2 PatternUpBounds = new(
        223,
        25,
        24,
        24);
    private static readonly Rect2 PatternDownBounds = new(
        223,
        200,
        24,
        24);
    private const int PatternRows = 6;
    private const float HueAdjustmentRange = 718f;
    private const float LightnessAdjustmentRange = 200f;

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
    private WardrobePart _part = WardrobePart.None;
    private int _patternStyle = -1;
    private WardrobePart _patternPart = WardrobePart.None;
    private int _patternOffset;
    private bool _adjustShadow;
    private IReadOnlyList<WardrobePatterns.Choice> _patterns = [];

    private void BuildEditingPanels()
    {
        int offset = _expandedClothes ? ExpandedEditingPanelOffset : 0;
        int socksY = SocksPanelTop + offset;
        var socksBounds = new Rect2(
            ClothesPanelX,
            socksY,
            ClothesPanelWidth,
            SocksPanelHeight);
        _socksPanel = AddPanel("SocksPanel", socksBounds, "sp_00_01_00_00.tga");
        int sockOptions = Member.Gender == 0 ? MaleSockChoiceCount : FemaleSockChoiceCount;
        for (int index = 0; index < sockOptions; index++)
        {
            int choice = index;
            string computedName = $"Socks{index}";
            float computedX4 = SocksGridLeft + index * SocksGridStep;
            global::Godot.Rect2 computedBounds = new Rect2(
                computedX4,
                EditingButtonTop,
                EditingIconSize,
                EditingIconSize);
            var button = AddButton(
                computedName,
                computedBounds,
                () => SetSelection(WardrobeSocksOffset, choice),
                _socksPanel);
            string socksArt = $"sp_00_01_{(Member.Gender == 0 ? MaleStyleIconGroup : FemaleStyleIconGroup):D2}_{index:D2}.tga";
            button.TextureNormal = Texture(socksArt);
            button.AccessibilityName = Member.Gender == 0 ? (index == 0 ? "No socks" : "Socks") : FemaleSocks[index];
            AddSelection(button);
            _socksButtons.Add(button);
        }

        int lengthY = SkirtLengthPanelTop + offset;
        var lengthBounds = new Rect2(
            ClothesPanelX,
            lengthY,
            ClothesPanelWidth,
            SkirtLengthPanelHeight);
        _lengthPanel = AddPanel("SkirtLength", lengthBounds, "sp_00_02_00_00.tga");
        for (int index = 0; index < LengthChoiceCount; index++)
        {
            int choice = index;
            string computedName2 = index == 0 ? "Long" : "Short";
            float computedX5 = LengthChoiceLeft + index * LengthChoiceStep;
            global::Godot.Rect2 computedBounds2 = new Rect2(
                computedX5,
                EditingButtonTop,
                LengthChoiceWidth,
                LengthChoiceHeight);
            var button = AddButton(
                computedName2,
                computedBounds2,
                () => SetSelection(WardrobeSkirtLengthOffset, choice),
                _lengthPanel);
            AddSelection(button);
            _lengthButtons.Add(button);
        }

        _partsPanel = AddPanel("Parts", WardrobePartsPanelBounds, "sp_00_04_00_00.tga");
        for (int index = 0; index < PartNames.Length; index++)
        {
            var part = (WardrobePart)index;
            string computedName3 = $"Part{(int)part}";
            float computedX6 = PartGridLeft + index % PartGridColumns * PartGridStep;
            float computedY4 = PartGridTop + index / PartGridColumns * PartGridStep;
            global::Godot.Rect2 computedBounds3 = new Rect2(
                computedX6,
                computedY4,
                EditingIconSize,
                EditingIconSize);
            var button = AddButton(
                computedName3,
                computedBounds3,
                () => SelectPart(part),
                _partsPanel);
            string partArt = $"sp_00_04_01_{index:D2}.tga";
            button.TextureNormal = Texture(partArt);
            button.AccessibilityName = PartNames[index];
            AddSelection(button);
            _partButtons.Add(button);
        }

        BuildColorPanel();
        BuildPatternPanels();
    }

    private void BuildColorPanel()
    {
        _colorPanel = AddPanel("Color", WardrobeColorPanelBounds, "sp_00_05_00_00.tga");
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
        var paletteCursorTexture = Texture("sp_00_05_01_01.tga");
        _paletteCursor = AddArt(PaletteCursorBounds, paletteCursorTexture, _colorPanel);
        var brightnessCursorTexture = Texture("sp_00_05_01_00.tga");
        _brightnessCursor = AddArt(BrightnessCursorBounds, brightnessCursorTexture, _colorPanel);
        _currentColor = AddSwatch(_colorPanel, CurrentSwatchPosition);
        _copiedColor = AddSwatch(_colorPanel, CopiedSwatchPosition);
        _copiedColor.Hide();
        AddButton(
            "Copy",
            CopyWardrobeColorBounds,
            CopyColor,
            _colorPanel);
        _paste = AddButton(
            "Paste",
            PasteWardrobeColorBounds,
            PasteColor,
            _colorPanel);
        _paste.Disabled = true;
    }

    private void BuildPatternPanels()
    {
        _adjustPanel = AddPanel("TextureAdjustment", WardrobeColorPanelBounds, "sp_00_06_00_00.tga");
        AddDrag(
            "Hue",
            _adjustPanel,
            HueDragBounds,
            point => SetAdjustment(point.X, hue: true),
            editPose: true);
        AddDrag(
            "Lightness",
            _adjustPanel,
            LightnessDragBounds,
            point => SetAdjustment(point.X, hue: false),
            editPose: true);
        var knob = Texture("sp_00_05_01_01.tga");
        _hueCursor = AddArt(HueCursorBounds, knob, _adjustPanel);
        _lightnessCursor = AddArt(LightnessCursorBounds, knob, _adjustPanel);
        _textureTab = AddButton(
            "Texture",
            TextureAdjustmentTabBounds,
            () => SelectAdjustment(false),
            _adjustPanel);
        _shadowTab = AddButton(
            "Shadow",
            ShadowAdjustmentTabBounds,
            () => SelectAdjustment(true),
            _adjustPanel);
        AddSelection(_textureTab);
        AddSelection(_shadowTab);
        AddButton(
            "Reset",
            PasteWardrobeColorBounds,
            ResetAdjustment,
            _adjustPanel);

        _patternPanel = AddPanel("Texture", WardrobePatternPanelBounds, "sp_00_07_00_00.tga");
        for (int index = 0; index < PatternRows; index++)
        {
            int row = index;
            string computedName4 = $"Pattern{index}";
            float computedY5 = PatternListTop + index * PatternListStep;
            global::Godot.Rect2 computedBounds4 = new Rect2(
                PatternListLeft,
                computedY5,
                PatternButtonWidth,
                PatternButtonHeight);
            var button = AddButton(
                computedName4,
                computedBounds4,
                () => SelectPattern(row),
                _patternPanel);
            var label = new Label
            {
                Name = "Text",
                Size = new Vector2(PatternButtonWidth, PatternButtonHeight),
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
            PatternUpBounds,
            () => ScrollPatterns(-1),
            _patternPanel);
        _patternDown = AddButton(
            "Down",
            PatternDownBounds,
            () => ScrollPatterns(1),
            _patternPanel);
    }

    private void RefreshEditingPanels()
    {
        var record = CurrentRecord();
        int useCase = (int)_useCase;
        int styleId = WardrobeFile.StyleId(_wardrobe, useCase);
        var style = _styles.Find(
            choice => choice.Style.Id == styleId).Style;
        int parts = style?.EditableParts ?? 0;
        _socksPanel.Visible = style?.SelectableSocks == true;
        _lengthPanel.Visible = Member.Gender == 1 && style?.Skirt == true;
        UpdateChoice(_socksButtons, record[WardrobeSocksOffset]);
        UpdateChoice(_lengthButtons, record[WardrobeSkirtLengthOffset]);

        _partsPanel.Visible = parts != 0;
        if ((int)_part < 0 || (parts & (1 << (int)_part)) == 0)
        {
            _part = parts == 0 ? WardrobePart.None : (WardrobePart)System.Numerics.BitOperations.TrailingZeroCount(parts);
        }

        for (int part = 0; part < _partButtons.Count; part++)
        {
            _partButtons[part].Visible = (parts & (1 << part)) != 0;
        }

        global::System.Collections.Generic.List<global::Godot.TextureButton> computedButtons = _partButtons;
        int computedIndex5 = (int)_part;
        UpdateChoice(computedButtons, computedIndex5);

        _patternPanel.Visible = Member.Gender == 1 && (_part == WardrobePart.Underwear || _part == WardrobePart.BottomOne && style?.Skirt == true);
        int selected = 0;
        if (_patternPanel.Visible)
        {
            bool skirt = _part == WardrobePart.BottomOne;
            selected = WardrobePatterns.Read(record, skirt).Id;
        }
        if (_patternPanel.Visible && (_patternStyle != styleId || _patternPart != _part))
        {
            _patternStyle = styleId;
            _patternPart = _part;
            _adjustShadow = false;
            bool skirt = _part == WardrobePart.BottomOne;
            _patterns = WardrobePatterns.List(styleId, skirt);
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
        _colorPanel.Visible = (int)_part >= 0 && !patternSelected;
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
        if (offset == WardrobeSkirtLengthOffset)
        {
            _preview.ChangeSkirtLength();
        }
        else
        {
            global::CharacterPreview receiverPreview = _preview;
            bool computedOutdoorShoes = _part == WardrobePart.OutdoorShoes;
            receiverPreview.ChangeLegwear(computedOutdoorShoes);
        }

        _preview.ChangeWardrobePose();
        SelectionChanged?.Invoke();
    }

    private void SelectPart(WardrobePart part)
    {
        if (_part == part)
        {
            return;
        }

        bool shoeChanged = (_part == WardrobePart.OutdoorShoes) != (part == WardrobePart.OutdoorShoes);
        _part = part;
        _adjustShadow = false;
        RefreshEditingPanels();
        if (shoeChanged)
        {
            global::CharacterPreview receiverPreview2 = _preview;
            bool computedOutdoorShoes2 = _part == WardrobePart.OutdoorShoes;
            receiverPreview2.ChangeLegwear(computedOutdoorShoes2);
        }

        global::CharacterPreview receiverPreview3 = _preview;
        bool computedUnderwear = part == WardrobePart.Underwear;
        receiverPreview3.ChangeWardrobePose(underwear: computedUnderwear);
        SelectionChanged?.Invoke();
    }

    private uint ReadPartColor()
    {
        var record = CurrentRecord();
        var color = record[(WardrobePaletteOffset + (int)_part * sizeof(uint))..];

        return BinaryPrimitives.ReadUInt32LittleEndian(color);
    }

    private void WritePartColor(uint color)
    {
        var record = CurrentRecord();
        var target = record[(WardrobePaletteOffset + (int)_part * sizeof(uint))..];
        BinaryPrimitives.WriteUInt32LittleEndian(target, color);
    }

    private void SetColor(Vector3 hsv)
    {
        _paletteHsv = hsv;
        var color = Color.FromHsv(hsv.X, hsv.Y, hsv.Z);
        uint rgb = ((uint)color.R8 << 16) | ((uint)color.G8 << 8) | (uint)color.B8;
        uint current = ReadPartColor();
        if ((current & 0xffffff) != rgb)
        {
            uint computedColor = (current & 0xff000000) | rgb;
            WritePartColor(computedColor);
            global::CharacterPreview receiverPreview7 = _preview;
            int computedPart2 = (int)_part;
            receiverPreview7.OutfitPartChanged(computedPart2);
        }
        RefreshColor();
    }

    private static Color RgbColor(uint color)
    {
        byte computedR8 = (byte)(color >> 16);
        byte computedG8 = (byte)(color >> 8);
        byte computedB8 = (byte)color;

        return Color.Color8(computedR8, computedG8, computedB8);
    }

    private void PickPaletteColor(Vector2 point)
    {
        float computedX7 = point.X;
        float computedY6 = 1 - point.Y;
        global::Godot.Vector3 computedHsv = new Vector3(computedX7, computedY6, _paletteHsv.Z);
        SetColor(computedHsv);
    }

    private void PickBrightness(Vector2 point)
    {
        float computedX8 = _paletteHsv.X;
        float computedY7 = _paletteHsv.Y;
        float computedZ4 = 1 - point.Y;
        global::Godot.Vector3 computedHsv2 = new Vector3(computedX8, computedY7, computedZ4);
        SetColor(computedHsv2);
    }

    private void LoadColor()
    {
        uint computedColor2 = ReadPartColor();
        var current = RgbColor(computedColor2);
        _paletteHsv = new Vector3(current.H, current.S, current.V);
        RefreshColor();
    }

    private void RefreshColor()
    {
        uint computedColor3 = ReadPartColor();
        var color = RgbColor(computedColor3);
        _currentColor.Color = color;
        var paletteCursor = _paletteCursor;
        var palettePosition = PaletteBounds.Position;
        var paletteSize = PaletteBounds.Size;
        float hue = _paletteHsv.X;
        float saturation = 1 - _paletteHsv.Y;
        var normalized = new Vector2(hue, saturation);
        paletteCursor.Position = palettePosition + paletteSize * normalized - _paletteCursor.Size / 2;
        var brightnessCursor = _brightnessCursor;
        float brightnessY = BrightnessBounds.Position.Y + BrightnessBounds.Size.Y * (1 - _paletteHsv.Z) - BrightnessCursorHalfHeight;
        brightnessCursor.Position = new Vector2(BrightnessCursorLeft, brightnessY);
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
        global::CharacterPreview receiverPreview8 = _preview;
        int computedPart3 = (int)_part;
        receiverPreview8.OutfitPartChanged(computedPart3);
        SelectionChanged?.Invoke();
    }

    private void RefreshPatterns()
    {
        var record = CurrentRecord();
        bool skirt = _part == WardrobePart.BottomOne;
        int selected = WardrobePatterns.Read(record, skirt).Id;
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
        int requestedOffset = _patternOffset + step;
        int maximumOffset = _patterns.Count - PatternRows;
        int maximum = Math.Max(0, maximumOffset);
        _patternOffset = Math.Clamp(requestedOffset, 0, maximum);
        RefreshPatterns();
    }

    private void SelectPattern(int row)
    {
        int index = _patternOffset + row;
        if (index >= _patterns.Count)
        {
            return;
        }

        bool skirt = _part == WardrobePart.BottomOne;
        var record = CurrentRecord();
        var settings = WardrobePatterns.Read(record, skirt);
        int id = _patterns[index].Id;
        if (settings.Id == id)
        {
            return;
        }

        var target = CurrentRecord();
        var edited = settings with
        {
            Id = id
        };
        WardrobePatterns.Write(target, skirt, edited);
        RefreshEditingPanels();
        global::CharacterPreview receiverPreview9 = _preview;
        int computedPart4 = (int)_part;
        receiverPreview9.OutfitPartChanged(computedPart4);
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
        var record = CurrentRecord();
        bool skirt = _part == WardrobePart.BottomOne;
        var settings = WardrobePatterns.Read(record, skirt);
        int hue = _adjustShadow ? settings.ShadowHue : settings.Hue;
        int lightness = _adjustShadow ? settings.ShadowLightness : settings.Lightness;
        float normalizedHue = (hue + WardrobePatterns.MaxHue) / HueAdjustmentRange;
        float huePosition = Mathf.Clamp(normalizedHue, 0, 1);
        float hueX = AdjustmentCursorLeft + AdjustmentCursorTravel * huePosition;
        _hueCursor.Position = new Vector2(hueX, HueCursorTop);
        float normalizedLightness = (lightness + WardrobePatterns.MaxLightness) / LightnessAdjustmentRange;
        float lightnessPosition = Mathf.Clamp(normalizedLightness, 0, 1);
        float lightnessX = AdjustmentCursorLeft + AdjustmentCursorTravel * lightnessPosition;
        _lightnessCursor.Position = new Vector2(lightnessX, LightnessCursorTop);
        _textureTab.GetNode<Panel>("Selection").Visible = !_adjustShadow;
        _shadowTab.GetNode<Panel>("Selection").Visible = _adjustShadow;
    }

    private void SetAdjustment(float position, bool hue)
    {
        bool skirt = _part == WardrobePart.BottomOne;
        var record = CurrentRecord();
        var settings = WardrobePatterns.Read(record, skirt);
        float interpolated = hue
            ? Mathf.Lerp(WardrobePatterns.MinHue, WardrobePatterns.MaxHue, position)
            : Mathf.Lerp(WardrobePatterns.MinLightness, WardrobePatterns.MaxLightness, position);
        int value = Mathf.RoundToInt(interpolated);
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
            (false, false) => settings with
            {
                Lightness = value
            },
        };
        if (edited != settings)
        {
            var target = CurrentRecord();
            WardrobePatterns.Write(target, skirt, edited);
            RefreshAdjustment();
            global::CharacterPreview receiverPreview10 = _preview;
            int computedPart5 = (int)_part;
            receiverPreview10.OutfitPartChanged(computedPart5);
        }
    }

    private void ResetAdjustment()
    {
        bool skirt = _part == WardrobePart.BottomOne;
        var record = CurrentRecord();
        var settings = WardrobePatterns.Read(record, skirt);
        settings = _adjustShadow ? settings with
        {
            ShadowHue = 0,
            ShadowLightness = 0
        } : settings with
        {
            Hue = 0,
            Lightness = 0
        };
        var target = CurrentRecord();
        WardrobePatterns.Write(target, skirt, settings);
        RefreshAdjustment();
        global::CharacterPreview receiverPreview11 = _preview;
        int computedPart6 = (int)_part;
        receiverPreview11.OutfitPartChanged(computedPart6);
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
        global::Godot.Rect2 computedBounds5 = new Rect2(Vector2.Zero, bounds.Size);
        global::Godot.Texture2D? computedTexture = Texture(art);
        AddArt(computedBounds5, computedTexture, panel);

        return panel;
    }

    private static ColorRect AddSwatch(Control parent, Vector2 position)
    {
        var swatch = new ColorRect
        {
            Position = position,
            Size = new Vector2(SwatchSize, SwatchSize),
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

                global::System.Action<global::Godot.Vector2> callbackChange = change;
                global::Godot.Vector2 computedObj = (button.Position / bounds.Size).Clamp(Vector2.Zero, Vector2.One);
                callbackChange(computedObj);
                target.AcceptEvent();
            }
            else if (dragging && input is InputEventMouseMotion motion)
            {
                global::System.Action<global::Godot.Vector2> callbackChange2 = change;
                global::Godot.Vector2 computedObj2 = (motion.Position / bounds.Size).Clamp(Vector2.Zero, Vector2.One);
                callbackChange2(computedObj2);
                target.AcceptEvent();
            }
        };
        panel.AddChild(target);
    }
}
