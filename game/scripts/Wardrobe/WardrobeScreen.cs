using Godot;

public partial class WardrobeScreen : ClassMenuScreen
{
    private static readonly (WardrobeSlot Slot, string Label)[] UseCases =
    [
        (WardrobeSlot.Uniform, "Uniform"),
        (WardrobeSlot.Sports, "Sports"),
        (WardrobeSlot.Swimsuit, "Swimsuit"),
        (WardrobeSlot.Club, "Club"),
    ];
    private const int StylesPerPage = 12;
    private const int WardrobeFrameWidth = 1280;
    private const int WardrobeFrameHeight = 720;
    private const int SaveOutfitButtonX = 792;
    private const int LoadOutfitButtonX = 864;
    private const int ResetOutfitButtonX = 936;
    private const int ResetCameraButtonX = 1008;
    private const int ApplySingleButtonX = 1080;
    private const int ApplyAllButtonX = 1152;
    private const int EndWardrobeButtonX = 1224;
    private const int FooterWardrobeButtonY = 664;
    private const int FooterWardrobeButtonSize = 48;
    private const int MaleStyleIconGroup = 2;
    private const int FemaleStyleIconGroup = 1;
    private const int CompactMaleStyleCount = 3;
    private const int CompactFemaleStyleCount = 4;
    private const int ExpandedClothesPanelHeight = 296;
    private const int CompactClothesPanelHeight = 168;
    private const int ClothesPanelX = 8;
    private const int ClothesPanelY = 64;
    private const int ClothesPanelWidth = 256;
    private const int ClothesTabX = 26;
    private const int ClothesTabStep = 56;
    private const int ClothesTabY = 96;
    private const int ClothesTabWidth = 52;
    private const int ClothesTabHeight = 24;
    private const int StyleGridX = 32;
    private const int StyleGridY = 176;
    private const int StyleGridColumns = 4;
    private const int StyleGridColumnStep = 56;
    private const int StyleGridRowStep = 48;
    private const int StyleGridButtonSize = 40;
    private const int SelectionBorderWidth = 2;
    private static readonly Rect2 WardrobeFrameBounds = new(
        0,
        0,
        1280,
        720);
    private static readonly Rect2 WardrobeCameraBounds = new(
        272,
        64,
        736,
        592);
    private static readonly Rect2 WardrobeTopBounds = new(
        0,
        0,
        1280,
        64);
    private static readonly Rect2 WardrobeBottomBounds = new(
        0,
        656,
        1280,
        64);
    private static readonly Rect2 WardrobeNextBounds = new(
        120,
        328,
        64,
        24);
    private static readonly Rect2 WardrobePreviousBounds = new(
        192,
        328,
        64,
        24);

    internal RosterMember Member
    {
        get;
        init;
    } = null!;
    internal event Action? SelectionChanged;
    internal event Action<byte[], bool>? Applied;

    private readonly List<(WardrobeFile.Style Style, Texture2D? Icon)> _styles = [];
    private readonly List<TextureButton> _tabs = [];
    private readonly List<TextureButton> _styleButtons = [];
    private CharacterCard _card = null!;
    private byte[] _wardrobe = [];
    private CharacterPreview _preview = null!;
    private TextureButton _reset = null!;
    private TextureButton? _previous;
    private TextureButton? _next;
    private WardrobeSlot _useCase = WardrobeSlot.Uniform;
    private int _page;
    private bool _expandedClothes;

    public override void _Ready()
    {
        PrepareButtonArt();
        _wardrobe = WardrobeFile.Read(Member).ToArray();
        var previewMember = Member with
        {
            Wardrobe = _wardrobe
        };
        _card = RosterCard.PreviewMember(previewMember);

        var background = Member.Gender == 0 ? "sp_00_08_00_00.bmp" : "sp_00_08_00_01.bmp";
        global::Godot.Rect2 computedBounds = WardrobeFrameBounds;
        global::Godot.Texture2D? computedTexture = Texture(background);
        AddArt(computedBounds, computedTexture);
        var marker = new TextureRect
        {
            Name = "CameraCenter",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false,
        };
        _preview = new CharacterPreview
        {
            Name = "CharacterPreview",
            LightingProfile = 0,
            Size = new Vector2(WardrobeFrameWidth, WardrobeFrameHeight),
            RenderSize = new Vector2I(WardrobeFrameWidth, WardrobeFrameHeight),
            CameraInputArea = WardrobeCameraBounds,
            CameraCenterMarker = marker,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        };
        global::Godot.Rect2 computedBounds2 = WardrobeTopBounds;
        global::Godot.Texture2D? computedTexture2 = Texture("sp_00_08_00_02.bmp");
        AddArt(computedBounds2, computedTexture2);
        global::Godot.Rect2 computedBounds3 = WardrobeBottomBounds;
        global::Godot.Texture2D? computedTexture3 = Texture("sp_00_08_00_03.bmp");
        AddArt(computedBounds3, computedTexture3);
        AddChild(marker);
        AddChild(_preview);

        BuildClothesPanel();
        BuildEditingPanels();
        AddFooter(
            "SaveOutfit",
            "sp_07_01_02.tga",
            SaveOutfitButtonX,
            OpenPresetSave);
        AddFooter(
            "LoadOutfit",
            "sp_07_01_03.tga",
            LoadOutfitButtonX,
            OpenPresetLoad);
        _reset = AddFooter(
            "Reset",
            "sp_07_01_04.tga",
            ResetOutfitButtonX,
            ResetPalette);
        AddFooter(
            "CameraReset",
            "sp_07_01_05.tga",
            ResetCameraButtonX,
            () =>
        {
            _preview.ResetCamera();
            SelectionChanged?.Invoke();
        });
        AddFooter(
            "Single",
            "sp_07_01_06.tga",
            ApplySingleButtonX,
            () => Applied?.Invoke(_wardrobe, false));
        AddFooter(
            "All",
            "sp_07_01_07.tga",
            ApplyAllButtonX,
            () => Applied?.Invoke(_wardrobe, true));
        AddFooter(
            "End",
            "sp_07_01_09.tga",
            EndWardrobeButtonX,
            Back);
        RefreshOutfit(resetCamera: true);
    }

    private void BuildClothesPanel()
    {
        int iconGroup = Member.Gender == 0 ? MaleStyleIconGroup : FemaleStyleIconGroup;
        foreach (var style in WardrobeFile.Styles(Member))
        {
            global::System.FormattableString computedFormattable = $"sp_00_00_{iconGroup:D2}_{style.Id:D2}.tga";
            string name = FormattableString.Invariant(computedFormattable);
            var choice = (style, Assets.Instance.Texture(style.Pack, name));
            _styles.Add(choice);
        }

        _expandedClothes = _styles.Count > (Member.Gender == 0 ? CompactMaleStyleCount : CompactFemaleStyleCount);
        string computedFile = _expandedClothes ? "sp_00_00_00_01.tga" : "sp_00_00_00_00.tga";
        var panel = Texture(computedFile);
        float computedHeight4 = _expandedClothes ? ExpandedClothesPanelHeight : CompactClothesPanelHeight;
        global::Godot.Rect2 computedBounds4 = new Rect2(
            ClothesPanelX,
            ClothesPanelY,
            ClothesPanelWidth,
            computedHeight4);
        AddArt(computedBounds4, panel);
        for (int index = 0; index < UseCases.Length; index++)
        {
            var use = UseCases[index];
            WardrobeSlot useCase = use.Slot;
            float computedX = ClothesTabX + ClothesTabStep * index;
            var bounds = new Rect2(
                computedX,
                ClothesTabY,
                ClothesTabWidth,
                ClothesTabHeight);
            var button = AddButton(
                use.Label,
                bounds,
                () => SelectUseCase(useCase));
            AddSelection(button);
            _tabs.Add(button);
        }

        for (int index = 0; index < Math.Min(_styles.Count, StylesPerPage); index++)
        {
            int row = index;
            string computedName = $"Style{index}";
            float computedX4 = StyleGridX + index % StyleGridColumns * StyleGridColumnStep;
            float computedY4 = StyleGridY + index / StyleGridColumns * StyleGridRowStep;
            global::Godot.Rect2 computedBounds5 = new Rect2(
                computedX4,
                computedY4,
                StyleGridButtonSize,
                StyleGridButtonSize);
            var button = AddButton(
                computedName,
                computedBounds5,
                () => SelectStyle(row));
            AddSelection(button);
            _styleButtons.Add(button);
        }

        if (_expandedClothes)
        {
            _next = AddButton(
                "Next",
                WardrobeNextBounds,
                () => ChangePage(1));
            _previous = AddButton(
                "Previous",
                WardrobePreviousBounds,
                () => ChangePage(-1));
        }
    }

    private void SelectUseCase(WardrobeSlot useCase)
    {
        if (_useCase == useCase)
        {
            return;
        }

        _useCase = useCase;
        _part = WardrobePart.None;
        int index = _styles.FindIndex(
            choice =>
            {
                int id = choice.Style.Id;
                int useCase = (int)_useCase;

                return id == WardrobeFile.StyleId(_wardrobe, useCase);
            });
        _page = Math.Max(0, index) / StylesPerPage;
        RefreshOutfit();
        SelectionChanged?.Invoke();
    }

    private void SelectStyle(int row)
    {
        var (style, _) = _styles[_page * StylesPerPage + row];
        int styleId = style.Id;
        int useCase = (int)_useCase;
        if (styleId == WardrobeFile.StyleId(_wardrobe, useCase))
        {
            return;
        }

        var record = CurrentRecord();
        WardrobeFile.SetStyle(record, style);
        _part = WardrobePart.None;
        RefreshOutfit();
        SelectionChanged?.Invoke();
    }

    private void ResetPalette()
    {
        bool male = Member.Gender == 0;
        int useCase = (int)_useCase;
        int style = WardrobeFile.StyleId(_wardrobe, useCase);
        byte[]? palette = WardrobeFile.DefaultPalette(male, style);
        if (palette is null)
        {
            return;
        }

        var record = CurrentRecord();
        WardrobeFile.ResetPalette(record, palette);
        RefreshEditingPanels();
        for (int part = 0; part < PartNames.Length; part++)
        {
            _preview.OutfitPartChanged(part);
        }

        SelectionChanged?.Invoke();
    }

    private Span<byte> CurrentRecord()
    {
        int offset = (int)_useCase * WardrobeFile.RecordSize;

        return _wardrobe.AsSpan(offset, WardrobeFile.RecordSize);
    }

    private void RefreshOutfit(bool resetCamera = false)
    {
        RefreshSelection();
        RefreshEditingPanels();
        global::CharacterPreview receiverPreview = _preview;
        global::CharacterCard computedSelected = _card;
        int computedUseCase = (int)_useCase;
        bool computedResetCamera = resetCamera;
        bool computedOutdoorShoes = _part == WardrobePart.OutdoorShoes;
        receiverPreview.Display(
            computedSelected,
            computedUseCase,
            computedResetCamera,
            computedOutdoorShoes);
        bool male = Member.Gender == 0;
        int useCase = (int)_useCase;
        int style = WardrobeFile.StyleId(_wardrobe, useCase);
        _reset.Disabled = WardrobeFile.DefaultPalette(male, style) is null;
        RefreshButtonArt(_reset);
    }

    private void ChangePage(int step)
    {
        _page += step;
        RefreshSelection();
        SelectionChanged?.Invoke();
    }

    private void RefreshSelection()
    {
        for (int index = 0; index < _tabs.Count; index++)
        {
            _tabs[index].GetNode<Panel>("Selection").Visible = index == (int)_useCase;
        }

        int useCase = (int)_useCase;
        int style = WardrobeFile.StyleId(_wardrobe, useCase);
        for (int row = 0; row < _styleButtons.Count; row++)
        {
            var button = _styleButtons[row];
            int index = _page * StylesPerPage + row;
            button.Visible = index < _styles.Count;
            if (!button.Visible)
            {
                continue;
            }

            var choice = _styles[index];
            button.TextureNormal = choice.Icon;
            button.AccessibilityName = $"Clothing style {choice.Style.Id + 1}";
            button.GetNode<Panel>("Selection").Visible = style == choice.Style.Id;
        }
        if (_next is not null && _previous is not null)
        {
            _next.Disabled = (_page + 1) * StylesPerPage >= _styles.Count;
            _previous.Disabled = _page == 0;
        }
    }

    private static void AddSelection(TextureButton button)
    {
        var highlight = new Panel
        {
            Name = "Selection",
            MouseFilter = MouseFilterEnum.Ignore
        };
        highlight.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var outline = new StyleBoxFlat
        {
            DrawCenter = false,
            BorderColor = new Color("#fcdf53")
        };
        outline.SetBorderWidthAll(SelectionBorderWidth);
        highlight.AddThemeStyleboxOverride("panel", outline);
        button.AddChild(highlight);
    }

    private TextureRect AddArt(Rect2 bounds, Texture2D? texture, Control? parent = null)
    {
        var art = new TextureRect
        {
            Position = bounds.Position,
            Size = bounds.Size,
            Texture = texture,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        (parent ?? this).AddChild(art);

        return art;
    }

    private TextureButton AddFooter(
        string name,
        string asset,
        int x,
        Action action)
    {
        var bounds = new Rect2(
            x,
            FooterWardrobeButtonY,
            FooterWardrobeButtonSize,
            FooterWardrobeButtonSize);
        var button = AddButton(
            name,
            bounds,
            action);
        button.TextureNormal = Texture(asset);
        StyleButton(button);

        return button;
    }

    private TextureButton AddButton(
        string name,
        Rect2 bounds,
        Action? action,
        Control? parent = null)
    {
        var button = new TextureButton
        {
            Name = name,
            AccessibilityName = name,
            Position = bounds.Position,
            Size = bounds.Size,
            IgnoreTextureSize = true,
            StretchMode = TextureButton.StretchModeEnum.Scale,
        };
        if (action is not null)
        {
            button.Pressed += action;
        }

        (parent ?? this).AddChild(button);

        return button;
    }

    public override void Back()
    {
        if (_presetBack is { } back)
        {
            back();
        }
        else
        {
            base.Back();
        }
    }

    public override void _Input(InputEvent input)
    {
        if (Title.IsQuitShortcut(input))
        {
            return;
        }

        if (_presetBack is null || !input.IsActionPressed("ui_cancel"))
        {
            return;
        }

        GetViewport().SetInputAsHandled();
        Back();
    }

    internal bool HandlesCameraButton(InputEvent input)
    {
        return _presetBack is null && _preview.HandlesCameraButton(input);
    }
}
