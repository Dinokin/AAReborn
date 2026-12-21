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
    private const int PanelWidth = 512;
    private const int PanelLeft = 1280 - RosterBars.SideInset - PanelWidth;
    private const int StyleWidth = 176;
    private const int PanelTop = 108;
    private const int PanelHeight = RosterBars.FooterTop - PanelTop - 40;
    private const int SlotWidth = 142;
    private const int SlotGap = 6;
    private const int TabWidth = (PanelWidth - 24) / 4;

    private readonly List<WardrobeStyle> _looks = [];
    private readonly Button[] _slots = new Button[WardrobeFile.SlotCount];
    private readonly Button[] _tabs = new Button[4];
    private TextureButton _all = null!;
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
    private ScrollContainer _scroll = null!;
    private IReadOnlyList<AauCardStyle> _sources = [];
    private Button _style = null!;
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

        var gradient = new Gradient
        {
            Offsets = [0, .46f, 1],
            Colors = [new Color("a4d9ff"), new Color("f3faff"), new Color("90caff")]
        };

        var shade = new TextureRect
        {
            Texture = new GradientTexture2D
            {
                Gradient = gradient,
                Width = 1,
                Height = 256,
                FillTo = Vector2.Down
            },
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize
        };

        AddChild(shade);
        shade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var close = new TextureButton
        {
            Name = "Cancel",
            AccessibilityName = TextFor("common.close", "Close"),
            IgnoreTextureSize = true
        };

        AddChild(close);
        close.Pressed += Back;
        var bars = new RosterBars(this, close);
        bars.Refresh(TextFor("roster.wardrobe", "Wardrobe"));
        GetNode<Label>("Heading").Size = new Vector2(222, RosterBars.HeaderHeight);
        Label styleLabel = bars.RoomLabel(this, "StyleLabel", new Rect2(262, 0, 70, RosterBars.HeaderHeight), 16);
        styleLabel.Text = W("style", "Style");
        _style = Command(this, "Style", "", new Rect2(332, 12, StyleWidth, 44));
        _style.Pressed += ChooseStyle;
        _style.Disabled = _looks.Count == 1;
        Caption(_style, "", new Rect2(14, 0, StyleWidth - 52, 44), 16).Name = "Selection";

        if (!_style.Disabled)
            Caption(_style, "▾", new Rect2(StyleWidth - 32, 0, 28, 44), 18);

        var slots = new ButtonGroup();
        var slotTheme = new Theme();

        foreach (string state in new[]
        {
            "normal", "hover", "pressed", "hover_pressed"
        })
        {
            var style = (StyleBoxFlat)Theme.GetStylebox(state, "Button").Duplicate();
            style.ContentMarginLeft = style.ContentMarginRight = 12;
            slotTheme.SetStylebox(state, "Button", style);
        }

        foreach (WardrobeSlot slot in Enum.GetValues<WardrobeSlot>())
        {
            int left = RosterBars.RightColumn + RosterBars.MenuWidth - (_slots.Length - (int)slot) * (SlotWidth + SlotGap) + SlotGap;
            var name = slot.ToString();
            string id = name.ToLowerInvariant();
            Button button = Command(this, name, W(id, name), new Rect2(left, 12, SlotWidth, 44));
            button.Theme = slotTheme;
            button.Icon = RosterBars.Icon(id, "campus");
            button.ExpandIcon = true;
            button.AddThemeConstantOverride("icon_max_width", 32);
            button.AddThemeConstantOverride("h_separation", 6);
            UiLayout.Anchor(button, LayoutPreset.TopRight);
            button.ToggleMode = true;
            button.ButtonGroup = slots;
            button.Pressed += () => SelectSlot(slot);
            _slots[(int)slot] = button;
        }

        var stage = new Control
        {
            Name = "Stage"
        };

        AddChild(stage);
        stage.SetAnchorsPreset(LayoutPreset.FullRect);
        stage.OffsetRight = -RosterBars.SideInset - PanelWidth;
        stage.OffsetTop = RosterBars.HeaderHeight;
        stage.OffsetBottom = RosterBars.FooterTop - UiLayout.Frame.Y;

        var marker = new TextureRect
        {
            Name = "CameraCenter",
            Visible = false,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore
        };

        _preview = new CharacterPreview
        {
            Name = "CharacterPreview",
            CameraCenterMarker = marker,
            WardrobeEditor = true,
            LightingProfile = 0,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize
        };

        stage.AddChild(_preview);
        _preview.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        stage.AddChild(marker);
        const int cameraButtonWidth = 152;
        const int cameraButtonOffset = 244;
        _framing = Command(stage, "Framing", "", new Rect2(cameraButtonOffset - cameraButtonWidth, -58, cameraButtonWidth, 42));
        _framing.SetAnchorsPreset(LayoutPreset.CenterBottom, true);
        _framing.Pressed += ChangeView;
        Button reset = Command(stage, "CameraReset", W("camera", "Reset camera"), new Rect2(-cameraButtonOffset, -58, cameraButtonWidth, 42));
        reset.SetAnchorsPreset(LayoutPreset.CenterBottom, true);
        reset.Pressed += ResetCamera;
        _editor = Card(this, "", new Rect2(PanelLeft, PanelTop, PanelWidth, PanelHeight));
        UiLayout.Anchor(_editor, LayoutPreset.CenterRight);
        _editor.Name = "Editor";
        var tabs = new ButtonGroup();

        foreach (Page page in Enum.GetValues<Page>())
        {
            Button tab = Command(_editor, page.ToString(), W(page.ToString().ToLowerInvariant(), page.ToString()), new Rect2(6 + (int)page * (TabWidth + 4), 6, TabWidth, 44));
            tab.ToggleMode = true;
            tab.ButtonGroup = tabs;
            tab.Pressed += () => SelectPage(page);
            _tabs[(int)page] = tab;
        }

        _scroll = new ScrollContainer
        {
            Name = "Scroll",
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true
        };

        VScrollBar scrollBar = _scroll.GetVScrollBar();
        scrollBar.CustomMinimumSize = new Vector2(13, 0);
        scrollBar.AddThemeStyleboxOverride("grabber", Box(Primary.Lightened(.48f), 5));
        scrollBar.AddThemeStyleboxOverride("scroll", Box(new Color("e0ecfd"), 5));
        Place(_editor, _scroll, new Rect2(14, 68, PanelWidth - 24, OutfitRows * OutfitHeight));
        Footer(FooterAction.SaveOutfit, W("save", "Save preset"), "disk", OpenPresetSave);
        Footer(FooterAction.LoadOutfit, W("load", "Load preset"), "folder", OpenPresetLoad);
        Footer(FooterAction.Copy, W("copyTo", "Copy outfit to") + "…", "copy", CopyOutfit);
        _all = Footer(FooterAction.All, W("all", "Apply to all"), "people", ConfirmAll);
        Footer(FooterAction.Single, W("apply", "Apply"), "shirt", ApplySingle);
        SelectLook(0);

        TextureButton Footer(FooterAction command, string text, string icon, Action action)
        {
            var button = new TextureButton
            {
                Name = command.ToString(),
                IgnoreTextureSize = true
            };

            AddChild(button);

            int left = command switch
            {
                FooterAction.SaveOutfit => RosterBars.SideInset,
                FooterAction.LoadOutfit => RosterBars.SideInset + RosterBars.FooterButtonWidth + RosterBars.ButtonGap,
                FooterAction.Copy => RosterBars.SideInset + 2 * (RosterBars.FooterButtonWidth + RosterBars.ButtonGap),
                FooterAction.All => RosterBars.RightColumn - RosterBars.FooterButtonWidth - RosterBars.ButtonGap,
                FooterAction.Single => RosterBars.RightColumn,
                _ => throw new ArgumentOutOfRangeException(nameof(command))
            };

            bars.SetupFooter(button, left, command is FooterAction.All or FooterAction.Single ? LayoutPreset.BottomRight : LayoutPreset.BottomLeft);
            button.GetNode<ColorRect>("Fill").Material = RosterBars.FooterFill(command == FooterAction.Single ? Primary : Primary.Darkened(.47f));
            RosterBars.SetFooterCaption(button, text);
            button.GetNode<TextureRect>("Icon").Texture = RosterBars.Icon(icon, command is FooterAction.Single or FooterAction.Copy ? "roster" : "bedroom");
            button.Pressed += action;

            return button;
        }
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

        _framing.Text = view switch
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
        _slots[(int)_useCase].ButtonPressed = true;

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
        else
            base.Back();
    }

    internal bool HandlesCameraButton(InputEvent input) => _modal is null && _preview.HandlesCameraButton(input);

    private enum FooterAction
    {
        SaveOutfit,
        LoadOutfit,
        Copy,
        All,
        Single
    }

    private enum Page
    {
        Outfits,
        Pieces,
        Colors,
        Patterns
    }
}