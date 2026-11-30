using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Content.Original;
using AAReborn.Formats.Original;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Modules;
using AAReborn.Ui.Menus;

namespace AAReborn.Ui.Wardrobe;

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
    internal int Seat { get; init; }
    internal event Action? SelectionChanged;
    internal event Action<WardrobeOutfit[], bool>? Applied;

    private readonly List<(OriginalWardrobeCatalog.Style Style, Texture2D? Icon)> _styles = [];
    private readonly List<TextureButton> _tabs = [];
    private readonly List<TextureButton> _styleButtons = [];
    private CharacterRenderCard _card = null!;
    private WardrobeOutfit[] _wardrobe = [];
    private CharacterPreview _preview = null!;
    private TextureButton _reset = null!;
    private TextureButton? _previousStylePage;
    private TextureButton? _nextStylePage;
    private WardrobeSlot _useCase = WardrobeSlot.Uniform;
    private int _page;
    private bool _expandedClothes;
    private AauModuleSession? _modulePreview;

    public override void _Ready()
    {
        PrepareButtonArt();
        _wardrobe = WardrobeFile.Read(Member);
        var previewMember = Member with
        {
            Wardrobe = _wardrobe
        };
        _card = new(previewMember);

        var background = Member.Gender == 0 ? "sp_00_08_00_00.bmp" : "sp_00_08_00_01.bmp";
        global::Godot.Rect2 frameBounds = WardrobeFrameBounds;
        global::Godot.Texture2D? frameTexture = Assets.Instance.Texture(background);
        AddArt(frameBounds, frameTexture);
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
            WardrobeEditor = true,
            LightingProfile = 0,
            Size = new Vector2(WardrobeFrameWidth, WardrobeFrameHeight),
            RenderSize = new Vector2I(WardrobeFrameWidth, WardrobeFrameHeight),
            CameraInputArea = WardrobeCameraBounds,
            CameraCenterMarker = marker,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        };
        global::Godot.Rect2 headerBounds = WardrobeTopBounds;
        global::Godot.Texture2D? headerTexture = Assets.Instance.Texture("sp_00_08_00_02.bmp");
        AddArt(headerBounds, headerTexture);
        global::Godot.Rect2 footerBounds = WardrobeBottomBounds;
        global::Godot.Texture2D? footerTexture = Assets.Instance.Texture("sp_00_08_00_03.bmp");
        AddArt(footerBounds, footerTexture);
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

    public override void _ExitTree()
    {
        EndModulePreview();
        base._ExitTree();
    }

    private void BuildClothesPanel()
    {
        int iconGroup = Member.Gender == 0 ? MaleStyleIconGroup : FemaleStyleIconGroup;
        foreach (var style in OriginalWardrobeCatalog.Styles(Member, Assets.Instance.ReadMember, Assets.Instance.MemberPacks))
        {
            global::System.FormattableString styleIconFormat = $"sp_00_00_{iconGroup:D2}_{style.Id:D2}.tga";
            string name = FormattableString.Invariant(styleIconFormat);
            var choice = (style, Assets.Instance.Texture(style.Pack, name));
            _styles.Add(choice);
        }

        _expandedClothes = _styles.Count > (Member.Gender == 0 ? CompactMaleStyleCount : CompactFemaleStyleCount);
        string panelArt = _expandedClothes ? "sp_00_00_00_01.tga" : "sp_00_00_00_00.tga";
        var panel = Assets.Instance.Texture(panelArt);
        float panelHeight = _expandedClothes ? ExpandedClothesPanelHeight : CompactClothesPanelHeight;
        global::Godot.Rect2 panelBounds = new Rect2(
            ClothesPanelX,
            ClothesPanelY,
            ClothesPanelWidth,
            panelHeight);
        AddArt(panelBounds, panel);
        for (int tabIndex = 0; tabIndex < UseCases.Length; tabIndex++)
        {
            var use = UseCases[tabIndex];
            WardrobeSlot useCase = use.Slot;
            float tabX = ClothesTabX + ClothesTabStep * tabIndex;
            var bounds = new Rect2(
                tabX,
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

        for (int buttonIndex = 0; buttonIndex < Math.Min(_styles.Count, StylesPerPage); buttonIndex++)
        {
            int visibleStyleRow = buttonIndex;
            string styleNodeName = $"Style{buttonIndex}";
            float styleX = StyleGridX + buttonIndex % StyleGridColumns * StyleGridColumnStep;
            float styleY = StyleGridY + buttonIndex / StyleGridColumns * StyleGridRowStep;
            global::Godot.Rect2 styleBounds = new Rect2(
                styleX,
                styleY,
                StyleGridButtonSize,
                StyleGridButtonSize);
            var button = AddButton(
                styleNodeName,
                styleBounds,
                () => SelectStyle(visibleStyleRow));
            AddSelection(button);
            _styleButtons.Add(button);
        }

        if (_expandedClothes)
        {
            _nextStylePage = AddButton(
                "Next",
                WardrobeNextBounds,
                () => ChangePage(1));
            _previousStylePage = AddButton(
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
        int styleIndex = _styles.FindIndex(
            choice => choice.Style.Id == CurrentOutfit.Style);
        _page = Math.Max(0, styleIndex) / StylesPerPage;
        RefreshOutfit();
        SelectionChanged?.Invoke();
    }

    private void SelectStyle(int rowIndex)
    {
        var (style, _) = _styles[_page * StylesPerPage + rowIndex];
        int styleId = style.Id;
        if (styleId == CurrentOutfit.Style)
        {
            return;
        }

        CurrentOutfit = CurrentOutfit.SelectStyle(style);
        _part = WardrobePart.None;
        RefreshOutfit();
        SelectionChanged?.Invoke();
    }

    private void ResetPalette()
    {
        bool male = Member.Gender == 0;
        int style = CurrentOutfit.Style;
        if (OriginalWardrobeCatalog.DefaultPalette(male, style, Assets.Instance.ReadMember, Assets.Instance.ReadRegisteredMember) is not { } palette)
        {
            return;
        }

        CurrentOutfit = CurrentOutfit.ResetPalette(palette);
        RefreshEditingPanels();
        for (int part = 0; part < PartNames.Length; part++)
        {
            _preview.OutfitPartChanged(part);
        }

        SelectionChanged?.Invoke();
    }

    private WardrobeOutfit CurrentOutfit
    {
        get => _wardrobe[(int)_useCase];
        set => _wardrobe[(int)_useCase] = value;
    }

    private void RefreshOutfit(bool resetCamera = false)
    {
        RefreshSelection();
        RefreshEditingPanels();
        EndModulePreview();
        var previewCard = _card;
        bool showOutdoorShoes = _part == WardrobePart.OutdoorShoes;
        CharacterModel.ConversationClothing? clothing = null;
        var game = GameSession.Instance;
        if (game?.Modules is { } modules && game.ModuleMemberAt(Seat)?.CharacterId == Member.CharacterId)
        {
            _modulePreview = modules;
            var appearance = game.BeginModuleHighDetail(Seat, Member.CharacterId, CharacterAppearanceState.Uniform with { Outfit = _useCase });
            if (game.ModuleMemberAt(Seat) is { } member && member.CharacterId == Member.CharacterId && !ReferenceEquals(member, Member))
                previewCard = new(member with { Wardrobe = _wardrobe });
            if (appearance.Clothing != ClothingPreviewState.Dressed || appearance.Skirt.HasValue)
                clothing = new(appearance.Clothing, showOutdoorShoes ? CampusFootwearMode.Outdoor : CampusFootwearMode.Indoor, null, appearance.Skirt);
        }

        _preview.Display(previewCard, (int)_useCase, resetCamera, showOutdoorShoes, conversationClothing: clothing);
        if (_modulePreview is not null && _preview.PreviewAvailable)
            game?.ModuleHighDetailLoaded(Seat, Member.CharacterId);
        bool male = Member.Gender == 0;
        int style = CurrentOutfit.Style;
        _reset.Disabled = OriginalWardrobeCatalog.DefaultPalette(male, style, Assets.Instance.ReadMember, Assets.Instance.ReadRegisteredMember) is null;
        RefreshButtonArt(_reset);
    }

    private void EndModulePreview()
    {
        if (_modulePreview is not null && GameSession.Instance is { } game && ReferenceEquals(game.Modules, _modulePreview))
            game.EndModuleHighDetail(Seat, Member.CharacterId);

        _modulePreview = null;
    }

    private void ChangePage(int step)
    {
        _page += step;
        RefreshSelection();
        SelectionChanged?.Invoke();
    }

    private void RefreshSelection()
    {
        for (int tabIndex = 0; tabIndex < _tabs.Count; tabIndex++)
        {
            _tabs[tabIndex].GetNode<Panel>("Selection").Visible = tabIndex == (int)_useCase;
        }

        int style = CurrentOutfit.Style;
        for (int rowIndex = 0; rowIndex < _styleButtons.Count; rowIndex++)
        {
            var button = _styleButtons[rowIndex];
            int styleIndex = _page * StylesPerPage + rowIndex;
            button.Visible = styleIndex < _styles.Count;
            if (!button.Visible)
            {
                continue;
            }

            var choice = _styles[styleIndex];
            button.TextureNormal = choice.Icon;
            button.AccessibilityName = $"Clothing style {choice.Style.Id + 1}";
            button.GetNode<Panel>("Selection").Visible = style == choice.Style.Id;
        }
        if (_nextStylePage is not null && _previousStylePage is not null)
        {
            _nextStylePage.Disabled = (_page + 1) * StylesPerPage >= _styles.Count;
            _previousStylePage.Disabled = _page == 0;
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
        Action pressed)
    {
        var bounds = new Rect2(
            x,
            FooterWardrobeButtonY,
            FooterWardrobeButtonSize,
            FooterWardrobeButtonSize);
        var button = AddButton(
            name,
            bounds,
            pressed);
        button.TextureNormal = Assets.Instance.Texture(asset);
        StyleButton(button);

        return button;
    }

    private TextureButton AddButton(
        string name,
        Rect2 bounds,
        Action? pressed,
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
        if (pressed is not null)
        {
            button.Pressed += pressed;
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
        if (MenuShortcuts.IsQuitShortcut(input))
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
