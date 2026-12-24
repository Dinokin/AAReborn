using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Content.Original;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Modules;
using AAReborn.Ui.Menus;
using Godot;
using OutfitView = AAReborn.Characters.Rendering.HighDetail.CharacterPreview.OutfitView;

namespace AAReborn.Ui.Wardrobe;

public partial class WardrobeScreen : ClassSetupScreen
{
    private const int PanelWidth = 444;
    private const int PanelHeight = 606;
    private const int TabHeight = 52;
    private static readonly Color Paper = new("fafdff");
    private static readonly Color Soft = new("e4effc");

    private readonly List<WardrobeStyle> _looks = [];
    private readonly Button[] _slots = new Button[WardrobeFile.SlotCount];
    private readonly Button[] _tabs = new Button[4];
    private Button _all = null!;
    private List<OriginalWardrobeCatalog.Style> _catalog = [];
    private Control _content = null!;
    private Panel _editor = null!;
    private Button _framing = null!;
    private int _gender;
    private int _look;
    private AauModuleSession? _modulePreview;
    private OutfitView _nextView;
    private bool _outdoor;
    private Page _page;
    private CharacterPreview _preview = null!;
    private Label _slotMarker = null!;
    private IReadOnlyList<AauCardStyle> _sources = [];
    private Button _style = null!;
    private ColorRect _underline = null!;
    private WardrobeSlot _useCase;
    private WardrobeOutfit[] Outfits => _looks[_look].Outfits;

    private WardrobeOutfit CurrentOutfit
    {
        get => Outfits[(int)_useCase];
        set => Outfits[(int)_useCase] = value;
    }

    internal RosterMember Member { get; init; } = null!;
    internal int Seat { get; init; }
    internal event Action? SelectionChanged;
    internal event Action<RosterMember, bool>? Applied;
    internal event Action<MenuSound>? PresetCue;

    private static string W(string key, string fallback) => TextFor("wardrobe." + key, fallback);

    public override void _Ready()
    {
        ApplyControlTheme();
        _sources = AauCardMetadata.ReadStyles(Member.ImportedCardData ?? Member.NativeCard!);
        _looks.Add(new WardrobeStyle(W("default", "Default"), 0, WardrobeFile.Read(Member)));

        for (var index = 1; index < _sources.Count; index++)
        {
            AauCardStyle style = _sources[index];
            ReadOnlySpan<byte> fields = RosterCard.NativeFields(style.ProjectAppearance(Member.NativeCard!));
            _looks.Add(new WardrobeStyle(style.Name, index, WardrobeFile.Decode(fields.Slice(WardrobeFile.Offset, WardrobeFile.Size))));
        }

        Theme.SetStylebox("normal", "Button", Box(Soft, 10));
        Theme.SetStylebox("hover", "Button", Box(Primary.Lightened(.75f), 10));
        Theme.SetStylebox("pressed", "Button", Box(Primary, 10));
        Theme.SetStylebox("hover_pressed", "Button", Box(Primary, 10));
        Theme.SetStylebox("disabled", "Button", Box(Soft, 10));
        Theme.SetStylebox("focus", "Button", Box(Colors.Transparent, 10, Primary));
        Theme.SetColor("font_pressed_color", "Button", Colors.White);
        Theme.SetColor("font_hover_pressed_color", "Button", Colors.White);
        StyleBoxFlat track = Box(new Color("cddff5"), 3);
        StyleBoxFlat fill = Box(Primary, 3);
        track.ContentMarginTop = track.ContentMarginBottom = 3;
        fill.ContentMarginTop = fill.ContentMarginBottom = 3;
        Theme.SetStylebox("slider", "HSlider", track);
        Theme.SetStylebox("grabber_area", "HSlider", fill);
        Theme.SetStylebox("grabber_area_highlight", "HSlider", fill);

        var sky = new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://game/shaders/ui/wardrobe.gdshader")
        };

        var backdrop = new ColorRect
        {
            Material = sky,
            MouseFilter = MouseFilterEnum.Ignore
        };

        backdrop.Resized += () => sky.SetShaderParameter("frame_size", backdrop.Size);
        AddChild(backdrop);
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var stage = new Control
        {
            Name = "Stage"
        };

        Place(this, stage, new Rect2(91, RosterBars.HeaderHeight, 710, 630));
        UiLayout.Anchor(stage, LayoutPreset.FullRect);

        _preview = new CharacterPreview
        {
            Name = "CharacterPreview",
            WardrobeEditor = true,
            LightingProfile = 0,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize
        };

        stage.AddChild(_preview);
        _preview.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var close = new TextureButton
        {
            Name = "Cancel",
            AccessibilityName = TextFor("common.close", "Close"),
            IgnoreTextureSize = true
        };

        AddChild(close);
        close.Pressed += Back;
        new RosterBars(this, close, false).Refresh(TextFor("roster.wardrobe", "Wardrobe"));

        _style = Command(this, "Style", "", new Rect2(32, 94, 196, 42));
        _style.Pressed += ChooseStyle;
        _style.Disabled = _looks.Count == 1;
        _style.SetMeta(DisabledButtons.KeepColor, true);
        StyleBoxFlat pill = Surface(21);
        _style.AddThemeStyleboxOverride("normal", pill);
        _style.AddThemeStyleboxOverride("disabled", pill);
        _style.AddThemeStyleboxOverride("hover", Box(Paper, 21, Gold));
        PressedStyle(_style, Box(Primary.Lightened(.65f), 21, Primary));
        Caption(_style, W("style", "Style"), new Rect2(17, 0, 58, 42), 14).AddThemeColorOverride("font_color", Muted);
        Caption(_style, "", new Rect2(77, 0, 92, 42), 16).Name = "Selection";

        if (!_style.Disabled)
            Caption(_style, "▾", new Rect2(168, 0, 22, 42));

        ToolButton("SavePreset", "disk", W("save", "Save preset"), 178).Pressed += OpenPresetSave;
        ToolButton("LoadPreset", "folder", W("load", "Load preset"), 236).Pressed += OpenPresetLoad;
        ToolButton("Copy", "copy_2", W("copyTo", "Copy outfit to") + "…", 294).Pressed += CopyOutfit;

        Place(this, new ColorRect
        {
            Color = new Color("ffffffcf")
        }, new Rect2(44, 359, 30, 1));

        ToolButton("CameraReset", "reset", W("camera", "Reset camera"), 380).Pressed += ResetCamera;
        _framing = ToolButton("Framing", "Face", W("face", "Face"), 438);
        _framing.Pressed += ChangeView;

        _all = Command(this, "ApplyAll", W("all", "Apply to all"), new Rect2(32, 581, 171, 43));
        SetIcon(_all, "people", 24);
        ActionStyle(_all, Surface(21), Box(Soft, 21, Gold), Box(Primary.Darkened(.25f), 21, Colors.White));
        UiLayout.Anchor(_all, LayoutPreset.BottomLeft);
        _all.Pressed += ConfirmAll;
        Button apply = Command(this, "Apply", W("apply", "Apply"), new Rect2(31, 636, 173, 54));
        SetIcon(apply, "shirt", 27);
        apply.AddThemeFontSizeOverride("font_size", 19);
        ActionStyle(apply, Box(Primary.Darkened(.2f), 27, Colors.White), Box(Primary, 27, Colors.White), Box(Ink, 27, Gold));
        WhiteText(apply);
        UiLayout.Anchor(apply, LayoutPreset.BottomLeft);
        apply.Pressed += ApplySingle;

        _editor = Section(this, "Editor", new Rect2(804, 88, PanelWidth, PanelHeight));
        UiLayout.Anchor(_editor, LayoutPreset.CenterRight);
        var paper = (StyleBoxFlat)_editor.GetThemeStylebox("panel");
        paper.BgColor = new Color("f2f8ffbb");
        var header = new Panel();
        StyleBoxFlat navy = Box(new Color("0a2b5eee"), 20);
        navy.CornerRadiusBottomLeft = navy.CornerRadiusBottomRight = 0;
        header.AddThemeStyleboxOverride("panel", navy);
        Place(_editor, header, new Rect2(0, 0, PanelWidth, TabHeight));

        var slots = new ButtonGroup();
        StyleBoxFlat idle = Surface(31);
        idle.BgColor = new Color("ffffff99");
        var shirt = (StyleBoxFlat)idle.Duplicate();
        StyleBoxFlat selected = Surface(31);
        selected.BorderColor = Gold;
        const int slotBorder = 3;
        selected.SetBorderWidthAll(slotBorder);
        // The shirt artwork sits one pixel above the center of its canvas.
        shirt.ContentMarginTop = slotBorder + 2;
        StyleBoxFlat hover = Box(Paper, 31);

        foreach (WardrobeSlot slot in Enum.GetValues<WardrobeSlot>())
        {
            var index = (int)slot;
            var name = slot.ToString();
            Button button = Command(_editor, name, "", new Rect2(-82, 124 + index * 79, 62, 62));
            button.AccessibilityName = button.TooltipText = SlotName(slot);
            button.AddThemeConstantOverride("align_to_largest_stylebox", 1);
            button.AddThemeStyleboxOverride("normal", slot == WardrobeSlot.Swimsuit ? idle : shirt);
            button.AddThemeStyleboxOverride("hover", hover);
            PressedStyle(button, selected);
            button.AddThemeStyleboxOverride("focus", Box(Colors.Transparent, 31, Gold));
            SetIcon(button, name.ToLowerInvariant(), 42);
            button.ToggleMode = true;
            button.ButtonGroup = slots;
            button.Pressed += () => SelectSlot(slot);
            _slots[index] = button;
        }

        _slotMarker = Caption(_editor, "◀", new Rect2(-17, 0, 19, 26), 16);
        _slotMarker.AddThemeColorOverride("font_color", Gold);
        var tabs = new ButtonGroup();
        var clear = new StyleBoxEmpty();

        foreach (Page page in Enum.GetValues<Page>())
        {
            var name = page.ToString();
            Button tab = Command(_editor, name, W(name.ToLowerInvariant(), name), new Rect2(6 + (int)page * 108, 0, 108, TabHeight));
            tab.AddThemeStyleboxOverride("normal", clear);
            tab.AddThemeStyleboxOverride("hover", clear);
            tab.AddThemeStyleboxOverride("pressed", clear);
            tab.AddThemeStyleboxOverride("hover_pressed", clear);
            WhiteText(tab);
            tab.AddThemeColorOverride("font_pressed_color", Gold);
            tab.AddThemeColorOverride("font_hover_pressed_color", Gold);
            tab.AddThemeColorOverride("font_hover_color", Gold);
            tab.ToggleMode = true;
            tab.ButtonGroup = tabs;
            tab.Pressed += () => SelectPage(page);
            _tabs[(int)page] = tab;
        }

        _underline = new ColorRect
        {
            Color = Gold,
            MouseFilter = MouseFilterEnum.Ignore
        };

        Place(_editor, _underline, new Rect2(0, TabHeight - 5, 70, 4));
        SelectLook(0);
    }

    private Button ToolButton(string name, string icon, string title, int top)
    {
        Button button = Command(this, name, "", new Rect2(36, top, 46, 46));
        button.AccessibilityName = button.TooltipText = title;
        button.AddThemeStyleboxOverride("normal", Surface(23));
        button.AddThemeStyleboxOverride("hover", Box(Paper, 23, Gold));
        PressedStyle(button, Box(Primary.Darkened(.25f), 23, Colors.White));
        button.AddThemeStyleboxOverride("focus", Box(Colors.Transparent, 23, Gold));
        SetIcon(button, icon, 24);

        if (icon is "reset" or "Face")
        {
            button.AddThemeColorOverride("icon_normal_color", Ink);
            button.AddThemeColorOverride("icon_hover_color", Primary);
            button.AddThemeColorOverride("icon_focus_color", Ink);
            button.AddThemeColorOverride("icon_pressed_color", Colors.White);
            button.AddThemeColorOverride("icon_hover_pressed_color", Colors.White);
        }

        return button;
    }

    private static void ActionStyle(Button button, StyleBoxFlat normal, StyleBoxFlat hover, StyleBoxFlat pressed)
    {
        const int gap = 10;
        float width = button.GetThemeFont("font").GetStringSize(button.Text, fontSize: button.GetThemeFontSize("font_size")).X;
        float inset = Mathf.Max(2, Mathf.Round((button.Size.X - width - button.GetThemeConstant("icon_max_width") - gap) / 2));
        normal.ContentMarginLeft = hover.ContentMarginLeft = pressed.ContentMarginLeft = inset;
        button.Alignment = HorizontalAlignment.Left;
        button.AddThemeConstantOverride("h_separation", gap);
        button.AddThemeStyleboxOverride("normal", normal);
        button.AddThemeStyleboxOverride("hover", hover);
        PressedStyle(button, pressed);
        button.AddThemeStyleboxOverride("focus", Box(Colors.Transparent, normal.CornerRadiusTopLeft, Gold));
    }

    private static void PressedStyle(Button button, StyleBoxFlat pressed)
    {
        button.AddThemeStyleboxOverride("pressed", pressed);
        button.AddThemeStyleboxOverride("hover_pressed", pressed);
    }

    private static void SetIcon(Button button, string icon, int size)
    {
        button.Icon = GD.Load<Texture2D>($"res://game/textures/svgs/{icon}.svg");
        button.ExpandIcon = true;
        button.IconAlignment = button.Text.Length == 0 ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        button.AddThemeConstantOverride("icon_max_width", size);
    }

    private static StyleBoxFlat Surface(int radius)
    {
        StyleBoxFlat surface = Box(Paper, radius);
        surface.ShadowColor = new Color("0e356426");
        surface.ShadowSize = 9;
        surface.ShadowOffset = new Vector2(0, 3);

        return surface;
    }

    private static Panel Section(Control parent, string name, Rect2 bounds)
    {
        var panel = new Panel
        {
            Name = name
        };

        panel.AddThemeStyleboxOverride("panel", Surface(20));
        Place(parent, panel, bounds);

        return panel;
    }

    private void Highlight(Button button, StyleBoxFlat selected)
    {
        PressedStyle(button, selected);
        button.AddThemeColorOverride("font_pressed_color", Ink);
        button.AddThemeColorOverride("font_hover_pressed_color", Ink);
    }

    private void Emphasize(Button button)
    {
        button.AddThemeStyleboxOverride("normal", Box(Primary, 13));
        button.AddThemeStyleboxOverride("hover", Box(Primary.Lightened(.12f), 13));
        PressedStyle(button, Box(Ink, 13));
        WhiteText(button);
    }

    private static string SlotName(WardrobeSlot slot) => W(slot.ToString().ToLowerInvariant(), slot.ToString());

    private void SelectLook(int index)
    {
        _look = index;
        _style.GetNode<Label>("Selection").Text = _style.AccessibilityName = _looks[index].Name;
        _all.Disabled = index != 0;
        _all.Modulate = _all.Disabled ? UiAppearance.DisabledTint : Colors.White;
        int source = _looks[index].Source;
        _preview.WardrobeStyle = source > 0 ? new AauMemberAppearance(source, _sources[source].ProjectNative(Member.NativeCard!)) : null;
        int gender = _preview.WardrobeStyle is { } appearance ? RosterCard.CardGender(appearance.NativeCard) : Member.Gender;

        if (_catalog.Count == 0 || _gender != gender)
        {
            _gender = gender;
            _catalog = OriginalWardrobeCatalog.Styles(gender, Assets.Instance.ReadMember, Assets.Instance.MemberPacks);
            _catalog.Sort(static (left, right) => left.Id.CompareTo(right.Id));
        }

        _outdoor = false;
        RefreshOutfit(true);
    }

    private void SelectSlot(WardrobeSlot slot)
    {
        if (slot == _useCase)
            return;

        _useCase = slot;
        _outdoor = false;
        RefreshOutfit();
        SelectionChanged?.Invoke();
    }

    private void SelectPage(Page page)
    {
        if (_page == page)
            return;

        _page = page;
        RefreshPage();
        SelectionChanged?.Invoke();
    }

    private void ChangeView()
    {
        _preview.FrameOutfit(_nextView);

        SetNextView(_nextView switch
        {
            OutfitView.Upper => OutfitView.Lower,
            OutfitView.Lower => OutfitView.Legs,
            OutfitView.Legs => OutfitView.Full,
            OutfitView.Full => OutfitView.Face,
            OutfitView.Face => OutfitView.Upper,
            _ => throw new ArgumentOutOfRangeException(nameof(_nextView))
        });
    }

    private void SetNextView(OutfitView view)
    {
        _nextView = view;

        string icon = view switch
        {
            OutfitView.Upper => "Clothing",
            OutfitView.Lower => "LowerBody",
            OutfitView.Legs => "Legs",
            OutfitView.Full => "Body",
            OutfitView.Face => "Face",
            _ => throw new ArgumentOutOfRangeException(nameof(view))
        };

        _framing.Icon = GD.Load<Texture2D>($"res://game/textures/svgs/{icon}.svg");

        _framing.AccessibilityName = _framing.TooltipText = view switch
        {
            OutfitView.Upper => W("upperBody", "Upper body"),
            OutfitView.Lower => W("lowerBody", "Lower body"),
            OutfitView.Legs => W("legs", "Legs"),
            OutfitView.Full => W("fullBody", "Full body"),
            OutfitView.Face => W("face", "Face"),
            _ => throw new ArgumentOutOfRangeException(nameof(view))
        };
    }

    private void ResetCamera()
    {
        _preview.ResetCamera();
        SetNextView(OutfitView.Face);
    }

    private void RefreshOutfit(bool resetCamera = false, bool keepGrid = false)
    {
        Button slot = _slots[(int)_useCase];
        slot.ButtonPressed = true;
        _slotMarker.Position = new Vector2(-17, slot.Position.Y + 18);

        if (!keepGrid)
            RefreshPage();

        EndModulePreview();

        RosterMember previewMember = Member with
        {
            Wardrobe = Outfits
        };

        if (_preview.WardrobeStyle is { } projected && !ReferenceEquals(projected.NativeCard, Member.NativeCard))
            WardrobeFile.Encode(Outfits, projected.NativeCard.AsSpan(RosterCard.PreviewLength(projected.NativeCard) + WardrobeFile.Offset));

        CharacterModel.ConversationClothing? clothing = null;
        GameSession? game = GameSession.Instance;

        if (game?.Modules is { } modules && game.ModuleMemberAt(Seat)?.CharacterId == Member.CharacterId)
        {
            _modulePreview = modules;

            CharacterAppearanceState appearance = game.BeginModuleHighDetail(Seat, Member.CharacterId, CharacterAppearanceState.Uniform with
            {
                Outfit = _useCase
            });

            if (appearance.Clothing != ClothingPreviewState.Dressed || appearance.Skirt.HasValue)
                clothing = new CharacterModel.ConversationClothing(appearance.Clothing, _outdoor ? CampusFootwearMode.Outdoor : CampusFootwearMode.Indoor, null, appearance.Skirt);
        }

        _preview.Display(previewMember, (int)_useCase, resetCamera, _outdoor, conversationClothing: clothing);

        if (_modulePreview is not null && _preview.PreviewAvailable)
            game?.ModuleHighDetailLoaded(Seat, Member.CharacterId);

        _framing.Disabled = !_preview.PreviewAvailable;

        if (resetCamera)
            SetNextView(OutfitView.Face);
    }

    private void EndModulePreview()
    {
        if (_modulePreview is not null && GameSession.Instance is { } game && ReferenceEquals(game.Modules, _modulePreview))
            game.EndModuleHighDetail(Seat, Member.CharacterId);

        _modulePreview = null;
    }

    public override void _ExitTree()
    {
        ClearThumbnails();
        _worker?.ReleaseCreatorResources();
        EndModulePreview();
        base._ExitTree();
    }

    public override void Back()
    {
        if (_modal is not null)
            Dismiss();
        else if (_revert is not null)
            _revert();
        else
            base.Back();
    }

    internal bool HandlesCameraButton(InputEvent input) => _modal is null && _preview.HandlesCameraButton(input);

    private enum Page
    {
        Outfits,
        Pieces,
        Colors,
        Patterns
    }
}