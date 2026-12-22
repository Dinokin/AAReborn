using AAReborn.AssetLoading;
using Godot;

namespace AAReborn.Ui.Menus;

public partial class CardDownloadScreen : Control
{
    private const int AnyPersonality = -1;

    private const int DetailsWidth = 360;
    private const int ScrollbarRadius = 7;
    private const int ActionGap = 12;
    private const int ActionIconSize = 18;

    private static readonly Dictionary<int, string> Personalities = new()
    {
        [0] = "Lively",
        [1] = "Delicate",
        [2] = "Cheerful",
        [3] = "Quiet",
        [4] = "Playful",
        [5] = "Frisky",
        [6] = "Kind",
        [7] = "Joyful",
        [8] = "Ordinary",
        [9] = "Irritated",
        [10] = "Harsh",
        [11] = "Sweet",
        [12] = "Creepy",
        [13] = "Reserved",
        [14] = "Dignified",
        [15] = "Aloof",
        [16] = "Smart",
        [17] = "Genuine",
        [18] = "Mature",
        [19] = "Lazy",
        [20] = "Manly",
        [21] = "Gentle",
        [22] = "Positive",
        [23] = "Otaku",
        [24] = "Savage",
        [25] = "Cadet",
        [26] = "Caring",
        [27] = "Schemer",
        [28] = "Carefree",
        [29] = "Warm",
        [30] = "Cold (Male Aloof)",
        [31] = "AA1 Quiet",
        [32] = "Methodical",
        [33] = "AA1 Empress (HF)",
        [34] = "AA1 Big Sister",
        [35] = "Silent",
        [36] = "AA1 Empress (aa2g)",
        [37] = "AA1 Brave",
        [38] = "AA1 Pure",
        [39] = "Composed (Male)",
        [40] = "Robot",
        [41] = "Sly",
        [42] = "Russian",
        [43] = "Timid",
        [44] = "Whimsical",
        [45] = "Salamanderman",
        [46] = "Callous",
        [47] = "Refined (Male)",
        [48] = "Volatile (Male)",
        [49] = "Vigilant (Male)",
        [50] = "Servent",
        [51] = "OuterSpace",
        [52] = "Apricot",
        [53] = "Wise",
        [54] = "Graceful",
        [55] = "Trendy",
        [56] = "Mischevious (Male)",
        [58] = "AA1 Ditzy",
        [59] = "AA1 Aloof",
        [60] = "AA1 Affable",
        [61] = "AA1 Calm",
        [62] = "AA1 Tense",
        [63] = "AA1 Rough",
        [64] = "AA1 Sweet",
        [65] = "AA1 Mistress",
        [66] = "AA1 Selfish",
        [67] = "Bekloppt",
        [68] = "AA1 Casual",
        [69] = "Open-eye Joyful",
        [70] = "AA1 Pleasant",
        [71] = "Gynoid (Sweet)",
        [72] = "Open-eye Quiet",
        [73] = "Scholarly",
        [74] = "Wry (Male)",
        [75] = "Cynical",
        [76] = "AA1 Manly",
        [77] = "AA1 Humble",
        [78] = "Succubus (Mature)",
        [79] = "AA1 Violent",
        [80] = "Analytical",
        [81] = "Despair",
        [82] = "Future",
        [83] = "Kuma",
        [84] = "Liar",
        [85] = "Robot (Male)",
        [86] = "Honorable (Male)",
        [87] = "Rowdy (Male)",
        [88] = "Airhead (Male)",
        [89] = "Silent (Male)",
        [90] = "Big Brother",
        [91] = "Snooty (Male)",
        [92] = "Excitable (Male)",
        [93] = "Relaxed (Male)",
        [94] = "Prickly (Male)",
        [95] = "Polite",
        [96] = "Energetic",
        [97] = "Eccentric",
        [98] = "AA1 Cold",
        [99] = "AA1 Soft",
        [100] = "AA1 Eloquent",
        [101] = "AA1 Obscene",
        [102] = "AA1 Faithful",
        [103] = "Professor",
        [104] = "AA1 Handsome",
        [105] = "AA1 Dark",
        [106] = "Twisted",
        [107] = "Cowardly",
        [108] = "Haughty",
        [110] = "Ice",
        [111] = "Hero",
        [112] = "Artsy",
        [113] = "Silent (Male)",
        [114] = "Mute",
        [115] = "Mute+",
        [116] = "Arrogant",
        [117] = "Frank (Male)",
        [118] = "Clingy (Male)",
        [119] = "Flippant (Male)",
        [120] = "Courteous (Male)",
        [130] = "Returnee (Female)",
        [131] = "Bael",
        [132] = "Fumi",
        [133] = "Space Case",
        [134] = "Wild",
        [135] = "Delinquent",
        [136] = "Jinxed",
        [137] = "Chuuni",
        [138] = "Motherly",
        [139] = "Tomboy",
        [140] = "Yandere",
        [141] = "Gyaru",
        [142] = "Bookish",
        [143] = "Archaic",
        [144] = "Enigma",
        [145] = "Kouhai",
        [146] = "Emotionless",
        [147] = "Bashful",
        [148] = "Sadistic",
        [149] = "Geek",
        [150] = "Friendly (Female)",
        [151] = "Traditional (Female)",
        [152] = "Willful (Female)",
        [200] = "Phantom (Male)"
    };

    private readonly HBoxContainer _browser = new();

    private readonly HFlowContainer _cards = new()
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill,
        Alignment = FlowContainer.AlignmentMode.Center,
        LastWrapAlignment = FlowContainer.LastWrapAlignmentMode.Begin
    };

    private readonly ColorRect _confirmation = new()
    {
        Visible = false,
        Color = new Color(0, 0, 0, .52f),
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Enabled
    };

    private readonly TextureRect _cover = Cover(176);
    private readonly CardBadge _detailBadge = new();

    private readonly HFlowContainer _detailTags = new()
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill
    };

    private readonly PanelContainer _details = new()
    {
        CustomMinimumSize = new Vector2(DetailsWidth, 0)
    };

    private readonly ColorRect _drawer = new()
    {
        Color = new Color(0, 0, 0, .52f),
        Visible = false,
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Enabled
    };

    private readonly CheckBox _featured = new()
    {
        Text = "Currently featured"
    };

    private readonly HBoxContainer _footer = new();
    private readonly OptionButton _gender = new();

    private readonly CheckBox _hidden = new()
    {
        Text = "Show hidden cards"
    };

    private readonly VBoxContainer _info = new()
    {
        Visible = false
    };

    private readonly Label _metadata = new()
    {
        ClipText = true
    };

    private readonly LineEdit _name = new()
    {
        PlaceholderText = "Character name",
        MaxLength = 100
    };

    private readonly Label _notice = new()
    {
        Text = "Overwrite existing card?",
        HorizontalAlignment = HorizontalAlignment.Center
    };

    private readonly OptionButton _order = new();

    private readonly Label _pageLabel = new()
    {
        CustomMinimumSize = new Vector2(100, 0),
        HorizontalAlignment = HorizontalAlignment.Center
    };

    private readonly OptionButton _personality = new()
    {
        FitToLongestItem = false
    };

    private readonly ScrollContainer _scroll = Scroller();

    private readonly Label _status = new()
    {
        AutowrapMode = TextServer.AutowrapMode.WordSmart,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
        MaxLinesVisible = 3
    };

    private readonly VBoxContainer _suggestions = new();

    private readonly Label _summary = new()
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill,
        ClipText = true
    };

    private readonly LineEdit _tag = new()
    {
        PlaceholderText = "Type to find tags…",
        MaxLength = 80
    };

    private readonly ScrollContainer _tagScroll = Scroller();
    private readonly HFlowContainer _tags = new();

    private readonly Label _title = new()
    {
        AutowrapMode = TextServer.AutowrapMode.WordSmart
    };

    private readonly CheckBox _unmodded = new()
    {
        Text = "Unmodded only"
    };

    private ShaderMaterial _accentFill = null!;
    private ShaderMaterial _actionFill = null!;
    private Button _cancel = null!;
    private Button _cancelTransfer = null!;
    private Button _download = null!;
    private Button _next = null!;
    private Button _openFilters = null!;
    private Button _previous = null!;
    private Button _retry = null!;
    private Button _search = null!;

    internal event Action? Closed;
    internal event Action<MenuSound>? Cue;
    internal event Action<string, bool>? NoticeRequested;

    public override void _Ready()
    {
        UiAppearance colors = Assets.Instance.Appearance;

        Theme = new Theme
        {
            DefaultFont = GetThemeDefaultFont(),
            DefaultFontSize = 16
        };

        StyleBoxFlat field = Box(colors.Header);
        StyleBoxFlat hover = Box(colors.Primary);
        StyleBoxFlat active = Box(colors.Primary.Darkened(.44f));
        StyleBoxFlat focus = Box(new Color(1, 1, 1, .16f));
        focus.SetBorderWidthAll(0);
        Theme.SetStylebox("normal", "Button", active);
        Theme.SetStylebox("hover", "Button", hover);
        Theme.SetStylebox("pressed", "Button", field);
        Theme.SetStylebox("disabled", "Button", Box(colors.Sidebar));
        Theme.SetColor("font_disabled_color", "Button", new Color("a2b8d5"));
        Theme.SetStylebox("focus", "Button", focus);
        Theme.SetStylebox("panel", "TooltipPanel", field);
        Theme.SetStylebox("focus", "ScrollContainer", new StyleBoxEmpty());

        Texture2D check = GD.Load<Texture2D>("res://game/textures/svgs/checked.svg");
        Theme.SetIcon("checked", "CheckBox", check);
        Theme.SetIcon("unchecked", "CheckBox", GD.Load<Texture2D>("res://game/textures/svgs/unchecked.svg"));
        Theme.SetConstant("h_separation", "CheckBox", 8);
        Theme.SetStylebox("focus", "CheckBox", focus);
        Theme.SetStylebox("hover_pressed", "CheckBox", hover);
        Theme.SetStylebox("normal", "LineEdit", field);
        Theme.SetStylebox("focus", "LineEdit", focus);
        Theme.SetColor("caret_color", "LineEdit", UiAppearance.Highlight);
        Theme.SetColor("selection_color", "LineEdit", colors.Primary);
        Theme.SetColor("font_placeholder_color", "LineEdit", new Color("bad0ed"));
        Theme.SetIcon("arrow", "OptionButton", GD.Load<Texture2D>("res://game/textures/svgs/dropdown_2.svg"));
        Theme.SetStylebox("normal", "OptionButton", field);
        Theme.SetStylebox("hover", "OptionButton", hover);
        Theme.SetStylebox("pressed", "OptionButton", active);
        Theme.SetStylebox("hover_pressed", "OptionButton", active);
        Theme.SetStylebox("focus", "OptionButton", focus);
        Theme.SetConstant("arrow_margin", "OptionButton", 10);
        Theme.SetIcon("radio_checked", "PopupMenu", check);
        Theme.SetIcon("radio_unchecked", "PopupMenu", GD.Load<Texture2D>("res://game/textures/svgs/empty_2.svg"));
        Theme.SetStylebox("panel", "PopupMenu", Box(colors.Sidebar));
        Theme.SetStylebox("hover", "PopupMenu", hover);
        Theme.SetColor("font_color", "PopupMenu", Colors.White);
        Theme.SetColor("font_hover_color", "PopupMenu", Colors.White);
        Theme.SetConstant("v_separation", "PopupMenu", 14);
        Theme.SetConstant("item_start_padding", "PopupMenu", 8);
        Theme.SetConstant("item_end_padding", "PopupMenu", 8);

        var track = new StyleBoxFlat
        {
            BgColor = new Color("ccdef2"),
            ContentMarginLeft = ScrollbarRadius,
            ContentMarginRight = ScrollbarRadius
        };

        track.SetCornerRadiusAll(ScrollbarRadius);
        Theme.SetStylebox("scroll", "VScrollBar", track);
        Theme.SetStylebox("scroll_focus", "VScrollBar", track);
        Theme.SetStylebox("grabber", "VScrollBar", ScrollThumb(colors.Primary.Lightened(.25f)));
        Theme.SetStylebox("grabber_highlight", "VScrollBar", ScrollThumb(colors.Primary));
        Theme.SetStylebox("grabber_pressed", "VScrollBar", ScrollThumb(UiAppearance.Highlight));

        Theme.SetTypeVariation("CardTile", "Button");
        Theme.SetStylebox("normal", "CardTile", Box(new Color("cce6ff")));
        Theme.SetStylebox("hover", "CardTile", Box(Colors.White));
        StyleBoxFlat selected = Box(new Color("fff3bc"), UiAppearance.Highlight);
        Theme.SetStylebox("pressed", "CardTile", selected);
        Theme.SetStylebox("hover_pressed", "CardTile", selected);

        var tileFocus = new StyleBoxFlat
        {
            BgColor = new Color(colors.Primary, .28f)
        };

        tileFocus.SetCornerRadiusAll(8);
        Theme.SetStylebox("focus", "CardTile", tileFocus);
        Theme.SetTypeVariation("CardCaption", "Label");
        Theme.SetColor("font_color", "CardCaption", new Color("0c2755"));

        _actionFill = RosterBars.FooterFill(colors.Primary);
        _accentFill = ClassSetupScreen.Fill(new Color("ffba27"));
        _accentFill.SetShaderParameter("half_span", 90f);
        Theme.SetTypeVariation("MenuAction", "Button");

        var clear = new StyleBoxEmpty
        {
            ContentMarginLeft = 18,
            ContentMarginRight = 18
        };

        Theme.SetStylebox("normal", "MenuAction", clear);
        Theme.SetStylebox("hover", "MenuAction", clear);
        Theme.SetStylebox("pressed", "MenuAction", clear);
        Theme.SetStylebox("focus", "MenuAction", clear);
        Theme.SetStylebox("disabled", "MenuAction", clear);

        Theme.SetFont("font", "MenuAction", new FontVariation
        {
            BaseFont = Theme.DefaultFont,
            VariationEmbolden = 1.1f
        });

        Theme.SetColor("font_color", "MenuAction", Colors.White);
        Theme.SetColor("font_outline_color", "MenuAction", colors.Header);
        Theme.SetConstant("outline_size", "MenuAction", 3);
        Theme.SetConstant("h_separation", "MenuAction", 7);
        Theme.SetConstant("icon_max_width", "MenuAction", 22);
        Theme.SetTypeVariation("GoldAction", "MenuAction");
        var ink = new Color("402608");
        Theme.SetColor("font_color", "GoldAction", ink);
        Theme.SetColor("font_hover_color", "GoldAction", ink);
        Theme.SetColor("font_focus_color", "GoldAction", ink);
        Theme.SetColor("font_pressed_color", "GoldAction", ink);
        Theme.SetColor("icon_normal_color", "GoldAction", ink);
        Theme.SetColor("icon_hover_color", "GoldAction", ink);
        Theme.SetColor("icon_focus_color", "GoldAction", ink);
        Theme.SetColor("icon_pressed_color", "GoldAction", ink);
        Theme.SetColor("font_outline_color", "GoldAction", new Color("ffec9faa"));
        Theme.SetConstant("outline_size", "GoldAction", 2);

        var background = new ColorRect
        {
            Color = colors.Board
        };

        AddChild(background);
        background.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var close = new TextureButton
        {
            IgnoreTextureSize = true,
            AccessibilityName = "Back"
        };

        AddChild(close);
        close.Pressed += Back;
        new RosterBars(this, close).Refresh("Download");

        AddChild(_browser);
        _browser.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _browser.OffsetTop = RosterBars.HeaderHeight;
        _browser.OffsetBottom = RosterBars.FooterTop - UiLayout.Frame.Y;
        _browser.OffsetLeft = 20;
        _browser.AddThemeConstantOverride("separation", 18);
        BuildResults();
        BuildDetails(colors);
        BuildFilters(colors);
        BuildConfirmation();
        _openFilters.GrabFocus();
        Search();
    }

    private static StyleBoxFlat ScrollThumb(Color color)
    {
        const int minimumHeight = 24;

        var thumb = new StyleBoxFlat
        {
            BgColor = color,
            ContentMarginTop = minimumHeight / 2,
            ContentMarginBottom = minimumHeight / 2
        };

        thumb.SetCornerRadiusAll(ScrollbarRadius);

        return thumb;
    }

    private static StyleBoxFlat Box(Color color, Color? border = null)
    {
        var box = new StyleBoxFlat
        {
            BgColor = color,
            BorderColor = border ?? new Color("659fd4"),
            ContentMarginLeft = 10,
            ContentMarginRight = 10,
            ContentMarginTop = 5,
            ContentMarginBottom = 5
        };

        box.SetCornerRadiusAll(8);
        box.SetBorderWidthAll(border.HasValue ? 3 : 1);

        return box;
    }

    private static ScrollContainer Scroller() => new()
    {
        FollowFocus = true,
        HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        SizeFlagsVertical = SizeFlags.ExpandFill
    };

    private Button ActionButton(Control parent, string caption, Action pressed, ShaderMaterial? fill = null)
    {
        bool gold = fill == _accentFill;

        var button = new Button
        {
            Text = caption,
            ThemeTypeVariation = gold ? "GoldAction" : "MenuAction",
            CustomMinimumSize = new Vector2(100, 46)
        };

        button.Pressed += pressed;
        parent.AddChild(button);

        HardlinkerScreen.AddFeedback(button, fill ?? _actionFill, gold ? 1.32f : 1.25f, gold ? 1.07f : 1);

        return button;
    }

    private static Button TagButton(Control parent, string caption, Action pressed)
    {
        var button = new Button
        {
            Text = caption,
            CustomMinimumSize = new Vector2(0, 38)
        };

        button.Pressed += pressed;
        parent.AddChild(button);

        return button;
    }

    private static CardCover Cover(int width) => new()
    {
        CustomMinimumSize = new Vector2(width, width * 1.5f),
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        MouseFilter = MouseFilterEnum.Ignore
    };

    private void BuildFilters(UiAppearance colors)
    {
        AddChild(_drawer);
        _drawer.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _drawer.GuiInput += DismissDrawer;

        var sidebar = new PanelContainer
        {
            MouseFilter = MouseFilterEnum.Stop
        };

        _drawer.AddChild(sidebar);
        sidebar.SetAnchorsAndOffsetsPreset(LayoutPreset.LeftWide);
        sidebar.OffsetTop = RosterBars.HeaderHeight;
        sidebar.OffsetBottom = RosterBars.FooterTop - UiLayout.Frame.Y;
        sidebar.OffsetRight = 320;
        sidebar.AddThemeStyleboxOverride("panel", Box(colors.Sidebar));
        var column = new VBoxContainer();
        sidebar.AddChild(column);
        ScrollContainer scroll = Scroller();
        column.AddChild(scroll);

        var fields = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        fields.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(fields);
        var heading = new HBoxContainer();
        fields.AddChild(heading);

        heading.AddChild(new Label
        {
            Text = "Search filters",
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        });

        ActionButton(heading, "Close", CloseFilters).Icon = GD.Load<Texture2D>("res://game/textures/svgs/close_2.svg");
        fields.AddChild(_name);
        _name.TextSubmitted += _ => Search();

        fields.AddChild(new Label
        {
            Text = "Tags"
        });

        fields.AddChild(_tag);
        fields.AddChild(_suggestions);
        fields.AddChild(_tags);
        _tag.TextChanged += Suggest;
        _tag.TextSubmitted += SubmitTag;

        fields.AddChild(new Label
        {
            Text = "Gender"
        });

        fields.AddChild(_gender);
        _gender.AddItem("Any");
        _gender.AddItem("Male");
        _gender.AddItem("Female");

        fields.AddChild(new Label
        {
            Text = "Personality"
        });

        fields.AddChild(_personality);
        _personality.AddItem("Any");

        foreach (KeyValuePair<int, string> personality in Personalities)
            _personality.AddItem(personality.Value, personality.Key);

        _gender.ItemSelected += _ => SelectFilter();
        _personality.ItemSelected += _ => SelectFilter();
        _unmodded.Pressed += SelectFilter;
        _featured.Pressed += SelectFilter;
        _hidden.Pressed += SelectFilter;
        fields.AddChild(_unmodded);
        fields.AddChild(_featured);
        fields.AddChild(_hidden);
        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", ActionGap);
        column.AddChild(actions);
        _search = ActionButton(actions, "Search", Search, _accentFill);
        _search.Icon = GD.Load<Texture2D>("res://game/textures/svgs/search.svg");
        _search.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        Button reset = ActionButton(actions, "Reset", () => Reset(null));
        reset.Icon = GD.Load<Texture2D>("res://game/textures/svgs/refresh.svg");
        reset.AddThemeConstantOverride("icon_max_width", ActionIconSize);
        reset.SizeFlagsHorizontal = SizeFlags.ExpandFill;
    }

    private void SelectFilter()
    {
        Cue?.Invoke(MenuSound.Select);
    }

    private void BuildResults()
    {
        var results = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        results.AddThemeConstantOverride("separation", 10);
        _browser.AddChild(results);

        var toolbar = new HBoxContainer
        {
            CustomMinimumSize = new Vector2(0, 56)
        };

        results.AddChild(toolbar);
        toolbar.AddThemeConstantOverride("separation", 14);
        _openFilters = ActionButton(toolbar, "Filters", OpenFilters);
        _openFilters.Icon = GD.Load<Texture2D>("res://game/textures/svgs/filter.svg");
        _openFilters.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        toolbar.AddChild(_summary);
        _retry = ActionButton(toolbar, "Retry", Retry);
        toolbar.AddChild(_order);
        _order.SizeFlagsVertical = SizeFlags.ShrinkCenter;

        foreach (string label in new[]
        {
            "Most recent", "Least recent", "Most popular", "Most popular (month)", "Most popular (week)", "Highest voted", "Lowest voted", "Random"
        })
            _order.AddItem(label);

        _order.ItemSelected += ChangeOrder;
        results.AddChild(_scroll);
        _scroll.ScrollDeadzone = SwipeDeadzone;
        _scroll.GuiInput += HandleGridTouch;
        _scroll.AddChild(_cards);
        _cards.AddThemeConstantOverride("h_separation", 10);
        _cards.AddThemeConstantOverride("v_separation", 12);
        AddChild(_footer);
        _footer.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomWide);
        _footer.OffsetTop = -64;
        _footer.OffsetBottom = -20;
        _footer.OffsetLeft = 32;
        _footer.OffsetRight = -32;
        ActionButton(_footer, "Back", Back).Icon = GD.Load<Texture2D>("res://game/textures/svgs/return.svg");
        _footer.AddSpacer(false);
        _previous = ActionButton(_footer, "Previous", () => LoadPage(_page - 1));
        _previous.Icon = GD.Load<Texture2D>("res://game/textures/svgs/previous.svg");
        _footer.AddChild(_pageLabel);
        _next = ActionButton(_footer, "Next", () => LoadPage(_page + 1));
        _next.Icon = GD.Load<Texture2D>("res://game/textures/svgs/next.svg");
        _next.IconAlignment = HorizontalAlignment.Right;
        _footer.AddSpacer(false);

        _footer.AddChild(new Label
        {
            Text = "BepisDB · AA2",
            CustomMinimumSize = new Vector2(124, 0)
        });
    }

    private void BuildDetails(UiAppearance colors)
    {
        _browser.AddChild(_details);
        StyleBoxFlat panel = Box(colors.Sidebar);
        panel.ContentMarginTop = panel.ContentMarginBottom = 14;
        panel.ContentMarginLeft = panel.ContentMarginRight = 18;
        _details.AddThemeStyleboxOverride("panel", panel);
        _details.AddChild(_info);
        _info.AddThemeConstantOverride("separation", 8);
        _cover.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        _info.AddChild(_cover);
        _detailBadge.Attach(_cover);
        _title.AddThemeFontSizeOverride("font_size", 23);
        _title.MaxLinesVisible = 2;
        _title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _info.AddChild(_title);
        _info.AddChild(_metadata);

        _info.AddChild(new Label
        {
            Text = "Tags"
        });

        _info.AddChild(_tagScroll);
        _tagScroll.AddChild(_detailTags);
        _download = ActionButton(_info, "Download", Download, _accentFill);
        _download.Icon = GD.Load<Texture2D>("res://game/textures/svgs/download.svg");
        _download.AddThemeConstantOverride("icon_max_width", ActionIconSize);
        _cancelTransfer = ActionButton(_info, "Cancel", Back);
        _cancelTransfer.MouseBehaviorRecursive = MouseBehaviorRecursiveEnum.Enabled;
        _cancelTransfer.FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Enabled;
        _cancelTransfer.Hide();
        _download.SizeFlagsHorizontal = _cancelTransfer.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        _download.CustomMinimumSize = _cancelTransfer.CustomMinimumSize = new Vector2(158, 54);
    }

    private void BuildConfirmation()
    {
        AddChild(_confirmation);
        _confirmation.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var panel = new ColorRect
        {
            Size = new Vector2(580, 252)
        };

        _confirmation.AddChild(panel);
        panel.SetAnchorsAndOffsetsPreset(LayoutPreset.Center, LayoutPresetMode.KeepSize);
        TitlePrompt.StyleMessage(panel);
        _notice.AddThemeFontSizeOverride("font_size", 28);
        _notice.AddThemeFontOverride("font", Theme.GetFont("font", "MenuAction"));
        _notice.AddThemeColorOverride("font_color", UiAppearance.Highlight);
        ClassSetupScreen.Place(panel, _notice, new Rect2(56, 28, 468, 42));
        _status.AddThemeFontSizeOverride("font_size", 21);
        ClassSetupScreen.Place(panel, _status, new Rect2(36, 70, 508, 94));

        var actions = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center
        };

        actions.AddThemeConstantOverride("separation", ActionGap);
        ClassSetupScreen.Place(panel, actions, new Rect2(36, 166, 508, 64));
        _cancel = ActionButton(actions, "Cancel", Back);
        Button overwrite = ActionButton(actions, "Overwrite", Overwrite, _accentFill);
        _cancel.CustomMinimumSize = overwrite.CustomMinimumSize = new Vector2(190, 62);
        _cancel.AddThemeFontSizeOverride("font_size", 22);
        overwrite.AddThemeFontSizeOverride("font_size", 22);
    }
}