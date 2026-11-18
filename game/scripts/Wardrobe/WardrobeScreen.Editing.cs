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
        int panelOffsetY = _expandedClothes ? ExpandedEditingPanelOffset : 0;
        int socksY = SocksPanelTop + panelOffsetY;
        var socksBounds = new Rect2(
            ClothesPanelX,
            socksY,
            ClothesPanelWidth,
            SocksPanelHeight);
        _socksPanel = AddPanel("SocksPanel", socksBounds, "sp_00_01_00_00.tga");
        int sockOptions = Member.Gender == 0 ? MaleSockChoiceCount : FemaleSockChoiceCount;
        for (int socksIndex = 0; socksIndex < sockOptions; socksIndex++)
        {
            int choice = socksIndex;
            string socksNodeName = $"Socks{socksIndex}";
            float socksX = SocksGridLeft + socksIndex * SocksGridStep;
            global::Godot.Rect2 socksButtonBounds = new Rect2(
                socksX,
                EditingButtonTop,
                EditingIconSize,
                EditingIconSize);
            var button = AddButton(
                socksNodeName,
                socksButtonBounds,
                () => SetSelection(WardrobeSocksOffset, choice),
                _socksPanel);
            string socksArt = $"sp_00_01_{(Member.Gender == 0 ? MaleStyleIconGroup : FemaleStyleIconGroup):D2}_{socksIndex:D2}.tga";
            button.TextureNormal = Texture(socksArt);
            button.AccessibilityName = Member.Gender == 0 ? (socksIndex == 0 ? "No socks" : "Socks") : FemaleSocks[socksIndex];
            AddSelection(button);
            _socksButtons.Add(button);
        }

        int lengthY = SkirtLengthPanelTop + panelOffsetY;
        var lengthBounds = new Rect2(
            ClothesPanelX,
            lengthY,
            ClothesPanelWidth,
            SkirtLengthPanelHeight);
        _lengthPanel = AddPanel("SkirtLength", lengthBounds, "sp_00_02_00_00.tga");
        for (int lengthIndex = 0; lengthIndex < LengthChoiceCount; lengthIndex++)
        {
            int choice = lengthIndex;
            string lengthLabel = lengthIndex == 0 ? "Long" : "Short";
            float lengthX = LengthChoiceLeft + lengthIndex * LengthChoiceStep;
            global::Godot.Rect2 lengthButtonBounds = new Rect2(
                lengthX,
                EditingButtonTop,
                LengthChoiceWidth,
                LengthChoiceHeight);
            var button = AddButton(
                lengthLabel,
                lengthButtonBounds,
                () => SetSelection(WardrobeSkirtLengthOffset, choice),
                _lengthPanel);
            AddSelection(button);
            _lengthButtons.Add(button);
        }

        _partsPanel = AddPanel("Parts", WardrobePartsPanelBounds, "sp_00_04_00_00.tga");
        for (int partIndex = 0; partIndex < PartNames.Length; partIndex++)
        {
            var part = (WardrobePart)partIndex;
            string partNodeName = $"Part{(int)part}";
            float partX = PartGridLeft + partIndex % PartGridColumns * PartGridStep;
            float partY = PartGridTop + partIndex / PartGridColumns * PartGridStep;
            global::Godot.Rect2 partBounds = new Rect2(
                partX,
                partY,
                EditingIconSize,
                EditingIconSize);
            var button = AddButton(
                partNodeName,
                partBounds,
                () => SelectPart(part),
                _partsPanel);
            string partArt = $"sp_00_04_01_{partIndex:D2}.tga";
            button.TextureNormal = Texture(partArt);
            button.AccessibilityName = PartNames[partIndex];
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
        for (int rowIndex = 0; rowIndex < PatternRows; rowIndex++)
        {
            int visiblePatternRow = rowIndex;
            string patternNodeName = $"Pattern{rowIndex}";
            float patternRowY = PatternListTop + rowIndex * PatternListStep;
            global::Godot.Rect2 patternRowBounds = new Rect2(
                PatternListLeft,
                patternRowY,
                PatternButtonWidth,
                PatternButtonHeight);
            var button = AddButton(
                patternNodeName,
                patternRowBounds,
                () => SelectPattern(visiblePatternRow),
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
        var wardrobeRecord = CurrentRecord();
        int useCase = (int)_useCase;
        int styleId = WardrobeFile.StyleId(_wardrobe, useCase);
        var style = _styles.Find(
            choice => choice.Style.Id == styleId).Style;
        int parts = style?.EditableParts ?? 0;
        _socksPanel.Visible = style?.SelectableSocks == true;
        _lengthPanel.Visible = Member.Gender == 1 && style?.Skirt == true;
        UpdateChoice(_socksButtons, wardrobeRecord[WardrobeSocksOffset]);
        UpdateChoice(_lengthButtons, wardrobeRecord[WardrobeSkirtLengthOffset]);

        _partsPanel.Visible = parts != 0;
        if ((int)_part < 0 || (parts & (1 << (int)_part)) == 0)
        {
            _part = parts == 0 ? WardrobePart.None : (WardrobePart)System.Numerics.BitOperations.TrailingZeroCount(parts);
        }

        for (int part = 0; part < _partButtons.Count; part++)
        {
            _partButtons[part].Visible = (parts & (1 << part)) != 0;
        }

        global::System.Collections.Generic.List<global::Godot.TextureButton> partButtons = _partButtons;
        int selectedPartIndex = (int)_part;
        UpdateChoice(partButtons, selectedPartIndex);

        _patternPanel.Visible = Member.Gender == 1 && (_part == WardrobePart.Underwear || _part == WardrobePart.BottomOne && style?.Skirt == true);
        int selected = 0;
        if (_patternPanel.Visible)
        {
            bool skirt = _part == WardrobePart.BottomOne;
            selected = WardrobePatterns.Read(wardrobeRecord, skirt).Id;
        }
        if (_patternPanel.Visible && (_patternStyle != styleId || _patternPart != _part))
        {
            _patternStyle = styleId;
            _patternPart = _part;
            _adjustShadow = false;
            bool skirt = _part == WardrobePart.BottomOne;
            _patterns = WardrobePatterns.List(styleId, skirt);
            _patternOffset = 0;
            for (int patternIndex = 0; patternIndex < _patterns.Count; patternIndex++)
            {
                if (_patterns[patternIndex].Id == selected)
                {
                    _patternOffset = Math.Max(0, patternIndex - PatternRows + 1);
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

    private void SetSelection(int selectionOffset, int choice)
    {
        var wardrobeRecord = CurrentRecord();
        if (wardrobeRecord[selectionOffset] == choice)
        {
            return;
        }

        wardrobeRecord[selectionOffset] = (byte)choice;
        RefreshEditingPanels();
        if (selectionOffset == WardrobeSkirtLengthOffset)
        {
            _preview.ChangeSkirtLength();
        }
        else
        {
            global::CharacterPreview characterPreview = _preview;
            bool showOutdoorShoes = _part == WardrobePart.OutdoorShoes;
            characterPreview.ChangeLegwear(showOutdoorShoes);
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
            global::CharacterPreview legwearPreview = _preview;
            bool showOutdoorShoes = _part == WardrobePart.OutdoorShoes;
            legwearPreview.ChangeLegwear(showOutdoorShoes);
        }

        global::CharacterPreview posePreview = _preview;
        bool isUnderwearPart = part == WardrobePart.Underwear;
        posePreview.ChangeWardrobePose(underwear: isUnderwearPart);
        SelectionChanged?.Invoke();
    }

    private uint ReadPartColor()
    {
        var wardrobeRecord = CurrentRecord();
        var color = wardrobeRecord[(WardrobePaletteOffset + (int)_part * sizeof(uint))..];

        return BinaryPrimitives.ReadUInt32LittleEndian(color);
    }

    private void WritePartColor(uint color)
    {
        var wardrobeRecord = CurrentRecord();
        var colorBytes = wardrobeRecord[(WardrobePaletteOffset + (int)_part * sizeof(uint))..];
        BinaryPrimitives.WriteUInt32LittleEndian(colorBytes, color);
    }

    private void SetColor(Vector3 hsv)
    {
        _paletteHsv = hsv;
        var color = Color.FromHsv(hsv.X, hsv.Y, hsv.Z);
        uint rgb = ((uint)color.R8 << 16) | ((uint)color.G8 << 8) | (uint)color.B8;
        uint currentColor = ReadPartColor();
        if ((currentColor & 0xffffff) != rgb)
        {
            uint updatedColor = (currentColor & 0xff000000) | rgb;
            WritePartColor(updatedColor);
            global::CharacterPreview characterPreview = _preview;
            int partIndex = (int)_part;
            characterPreview.OutfitPartChanged(partIndex);
        }
        RefreshColor();
    }

    private static Color RgbColor(uint color)
    {
        byte red = (byte)(color >> 16);
        byte green = (byte)(color >> 8);
        byte blue = (byte)color;

        return Color.Color8(red, green, blue);
    }

    private void PickPaletteColor(Vector2 point)
    {
        float hue = point.X;
        float saturation = 1 - point.Y;
        global::Godot.Vector3 selectedHsv = new Vector3(hue, saturation, _paletteHsv.Z);
        SetColor(selectedHsv);
    }

    private void PickBrightness(Vector2 point)
    {
        float hue = _paletteHsv.X;
        float saturation = _paletteHsv.Y;
        float brightness = 1 - point.Y;
        global::Godot.Vector3 selectedHsv = new Vector3(hue, saturation, brightness);
        SetColor(selectedHsv);
    }

    private void LoadColor()
    {
        uint packedColor = ReadPartColor();
        var partColor = RgbColor(packedColor);
        _paletteHsv = new Vector3(partColor.H, partColor.S, partColor.V);
        RefreshColor();
    }

    private void RefreshColor()
    {
        uint packedColor = ReadPartColor();
        var color = RgbColor(packedColor);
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
        global::CharacterPreview characterPreview = _preview;
        int partIndex = (int)_part;
        characterPreview.OutfitPartChanged(partIndex);
        SelectionChanged?.Invoke();
    }

    private void RefreshPatterns()
    {
        var wardrobeRecord = CurrentRecord();
        bool skirt = _part == WardrobePart.BottomOne;
        int selected = WardrobePatterns.Read(wardrobeRecord, skirt).Id;
        for (int rowIndex = 0; rowIndex < _patternButtons.Count; rowIndex++)
        {
            var button = _patternButtons[rowIndex];
            int patternIndex = _patternOffset + rowIndex;
            button.Visible = patternIndex < _patterns.Count;
            if (!button.Visible)
            {
                continue;
            }

            var choice = _patterns[patternIndex];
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
        int maximumScrollOffset = Math.Max(0, maximumOffset);
        _patternOffset = Math.Clamp(requestedOffset, 0, maximumScrollOffset);
        RefreshPatterns();
    }

    private void SelectPattern(int rowIndex)
    {
        int patternIndex = _patternOffset + rowIndex;
        if (patternIndex >= _patterns.Count)
        {
            return;
        }

        bool skirt = _part == WardrobePart.BottomOne;
        var wardrobeRecord = CurrentRecord();
        var patternSettings = WardrobePatterns.Read(wardrobeRecord, skirt);
        int patternId = _patterns[patternIndex].Id;
        if (patternSettings.Id == patternId)
        {
            return;
        }

        var targetRecord = CurrentRecord();
        var edited = patternSettings with
        {
            Id = patternId
        };
        WardrobePatterns.Write(targetRecord, skirt, edited);
        RefreshEditingPanels();
        global::CharacterPreview characterPreview = _preview;
        int partIndex = (int)_part;
        characterPreview.OutfitPartChanged(partIndex);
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
        var wardrobeRecord = CurrentRecord();
        bool skirt = _part == WardrobePart.BottomOne;
        var patternSettings = WardrobePatterns.Read(wardrobeRecord, skirt);
        int hue = _adjustShadow ? patternSettings.ShadowHue : patternSettings.Hue;
        int lightness = _adjustShadow ? patternSettings.ShadowLightness : patternSettings.Lightness;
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
        var wardrobeRecord = CurrentRecord();
        var patternSettings = WardrobePatterns.Read(wardrobeRecord, skirt);
        float interpolated = hue
            ? Mathf.Lerp(WardrobePatterns.MinHue, WardrobePatterns.MaxHue, position)
            : Mathf.Lerp(WardrobePatterns.MinLightness, WardrobePatterns.MaxLightness, position);
        int adjustmentValue = Mathf.RoundToInt(interpolated);
        var edited = (hue, _adjustShadow) switch
        {
            (true, true) => patternSettings with
            {
                ShadowHue = adjustmentValue
            },
            (true, false) => patternSettings with
            {
                Hue = adjustmentValue
            },
            (false, true) => patternSettings with
            {
                ShadowLightness = adjustmentValue
            },
            (false, false) => patternSettings with
            {
                Lightness = adjustmentValue
            },
        };
        if (edited != patternSettings)
        {
            var targetRecord = CurrentRecord();
            WardrobePatterns.Write(targetRecord, skirt, edited);
            RefreshAdjustment();
            global::CharacterPreview characterPreview = _preview;
            int partIndex = (int)_part;
            characterPreview.OutfitPartChanged(partIndex);
        }
    }

    private void ResetAdjustment()
    {
        bool skirt = _part == WardrobePart.BottomOne;
        var wardrobeRecord = CurrentRecord();
        var patternSettings = WardrobePatterns.Read(wardrobeRecord, skirt);
        patternSettings = _adjustShadow ? patternSettings with
        {
            ShadowHue = 0,
            ShadowLightness = 0
        } : patternSettings with
        {
            Hue = 0,
            Lightness = 0
        };
        var targetRecord = CurrentRecord();
        WardrobePatterns.Write(targetRecord, skirt, patternSettings);
        RefreshAdjustment();
        global::CharacterPreview characterPreview = _preview;
        int partIndex = (int)_part;
        characterPreview.OutfitPartChanged(partIndex);
        SelectionChanged?.Invoke();
    }

    private static void UpdateChoice(List<TextureButton> buttons, int selectedIndex)
    {
        for (int i = 0; i < buttons.Count; i++)
        {
            buttons[i].GetNode<Panel>("Selection").Visible = i == selectedIndex;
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
        global::Godot.Rect2 artBounds = new Rect2(Vector2.Zero, bounds.Size);
        global::Godot.Texture2D? panelTexture = Texture(art);
        AddArt(artBounds, panelTexture, panel);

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
        var dragControl = new Control
        {
            Name = name,
            Position = bounds.Position,
            Size = bounds.Size
        };
        bool dragging = false;
        dragControl.GuiInput += input =>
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

                global::System.Action<global::Godot.Vector2> positionChanged = change;
                global::Godot.Vector2 normalizedPoint = (button.Position / bounds.Size).Clamp(Vector2.Zero, Vector2.One);
                positionChanged(normalizedPoint);
                dragControl.AcceptEvent();
            }
            else if (dragging && input is InputEventMouseMotion motion)
            {
                global::System.Action<global::Godot.Vector2> positionChanged = change;
                global::Godot.Vector2 normalizedPoint = (motion.Position / bounds.Size).Clamp(Vector2.Zero, Vector2.One);
                positionChanged(normalizedPoint);
                dragControl.AcceptEvent();
            }
        };
        panel.AddChild(dragControl);
    }
}
