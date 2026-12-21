using System.Globalization;
using AAReborn.AssetLoading;
using Godot;

namespace AAReborn.Ui.Menus;

public partial class SettingsScreen
{
    private const int SidebarWidth = 294;
    private const int BoardPadding = 10;
    private const int ContentLeft = SidebarWidth + 41;
    private const int FieldWidth = 278;
    private const int RowHeight = 71;
    private static readonly Color Gold = new("ffe596");
    private static readonly Color Border = new("9cc0ba");
    private static readonly Color Ink = new("10312f");
    private readonly StyleBoxFlat _actionHover = Box(Colors.Transparent, 22, Colors.White);
    private readonly StyleBoxFlat _actionStyle = Box(Colors.Transparent, 22, new Color("86ccff"));
    private readonly StyleBoxFlat _tabHover = Box(Colors.Transparent, 0);

    private RosterBars _bars = null!;

    private void BuildLayout()
    {
        // DEVIATION: replace bitmap pages with category navigation and native controls so text, icons and values scale independently.
        if (_layout is not null)
        {
            RemoveChild(_layout);
            _layout.QueueFree();
            _tabs.Clear();
        }

        _layout = new Control
        {
            Name = "Layout"
        };

        AddChild(_layout);
        _layout.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _layout.Resized += ResizeBoard;
        ResizeBoard();
        _backdrop.SetShaderParameter("board_origin", new Vector2(SidebarWidth, RosterBars.HeaderHeight));

        var background = new ColorRect
        {
            Material = _backdrop,
            MouseFilter = MouseFilterEnum.Ignore
        };

        _layout.AddChild(background);
        background.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var close = new TextureButton
        {
            Name = "Close",
            IgnoreTextureSize = true,
            AccessibilityName = TextFor("close", Assets.Instance.Strings.Get("common.close", "Close"))
        };

        _layout.AddChild(close);
        close.Pressed += () => CloseSettings();
        _bars = new RosterBars(_layout, close, false);
        _bars.Refresh(TextFor("heading", "Settings"));

        Button reset = ActionButton("Reset", TextFor("reset", "Reset all settings"));
        reset.Icon = Svg("""<svg width="24" height="24" xmlns="http://www.w3.org/2000/svg"><path d="M4 10A8 8 0 1 1 5 17 M4 4V10H10" fill="none" stroke="white" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"/></svg>""", 3);
        reset.ExpandIcon = true;
        reset.AddThemeConstantOverride("icon_max_width", 21);
        reset.AddThemeConstantOverride("h_separation", 10);
        reset.Pressed += ResetSettings;
        Place(reset, new Rect2(25, 646, 244, 46));
        UiLayout.Anchor(reset, LayoutPreset.BottomLeft);

        ApplyPalette();

        foreach (Category category in Enum.GetValues<Category>())
            AddTab(category);

        _scroll = new ScrollContainer
        {
            Name = "Content",
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true
        };

        Place(_scroll, new Rect2(ContentLeft, RosterBars.HeaderHeight + BoardPadding, 1280 - ContentLeft - BoardPadding, 720 - RosterBars.HeaderHeight - 2 * BoardPadding));
        UiLayout.Anchor(_scroll, LayoutPreset.FullRect);
        _scroll.GetVScrollBar().AddThemeStyleboxOverride("grabber", Box(new Color("75aca8"), 4));

        _inset = new MarginContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        _inset.AddThemeConstantOverride("margin_right", 34);
        _scroll.AddChild(_inset);
        _rows = null!;
        BuildPage();
        AppearanceChanged?.Invoke();
    }

    private void ResizeBoard()
    {
        _backdrop.SetShaderParameter("canvas", _layout.Size);
    }

    private void ApplyPalette()
    {
        _backdrop.SetShaderParameter("board", _appearance.Board);
        _backdrop.SetShaderParameter("sidebar", _appearance.Sidebar);
        _actionStyle.BgColor = _appearance.Sidebar.Lightened(.07f);
        _actionHover.BgColor = _appearance.Primary.Darkened(.22f);
        _tabHover.BgColor = _appearance.Sidebar.Lightened(.18f);

        _selection.BgColor = _appearance.Primary.Darkened(.32f) with
        {
            A = .66f
        };

        _selection.BorderColor = UiAppearance.Highlight;
    }

    private void Place(Control control, Rect2 bounds)
    {
        _layout.AddChild(control);
        control.Position = bounds.Position;
        control.Size = bounds.Size;
    }

    private void AddTab(Category category)
    {
        var name = category.ToString();
        string id = name.ToLowerInvariant();

        var tab = new Button
        {
            Name = "Tab" + name,
            Text = TextFor(id, name),
            ToggleMode = true,
            Alignment = HorizontalAlignment.Left,
            Icon = CategoryIcon(category, id),
            ExpandIcon = true,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };

        var normal = new StyleBoxEmpty
        {
            ContentMarginLeft = 32,
            ContentMarginRight = 24
        };

        _tabHover.ContentMarginLeft = _selection.ContentMarginLeft = 32;
        _tabHover.ContentMarginRight = _selection.ContentMarginRight = 24;
        tab.AddThemeConstantOverride("icon_max_width", 24);
        tab.AddThemeConstantOverride("h_separation", 16);
        tab.AddThemeStyleboxOverride("normal", normal);
        tab.AddThemeStyleboxOverride("hover", _tabHover);
        tab.AddThemeStyleboxOverride("pressed", _selection);
        tab.AddThemeStyleboxOverride("hover_pressed", _selection);
        tab.AddThemeColorOverride("font_color", new Color("c3dfff"));
        tab.AddThemeFontSizeOverride("font_size", 18);
        tab.Pressed += Select;
        _tabs.Add(category, tab);
        Place(tab, new Rect2(0, 103 + (int)category * 72, SidebarWidth, 71));

        void Select()
        {
            tab.SetPressedNoSignal(true);
            Navigate(category);
        }
    }

    private static Button ActionButton(string name, string text) => new()
    {
        Name = name,
        Text = text,
        ClipText = true,
        TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
    };

    private static Label Caption(string text, int size = 17)
    {
        var label = new Label
        {
            Text = text,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };

        label.AddThemeFontSizeOverride("font_size", size);

        return label;
    }

    private static StyleBoxFlat Box(Color color, int radius, Color? border = null)
    {
        var style = new StyleBoxFlat
        {
            BgColor = color
        };

        style.SetCornerRadiusAll(radius);

        if (border.HasValue)
        {
            style.BorderColor = border.Value;
            style.SetBorderWidthAll(1);
        }

        return style;
    }

    private Theme MakeTheme()
    {
        var theme = new Theme
        {
            DefaultFont = new FontVariation
            {
                BaseFont = GetThemeDefaultFont(),
                VariationEmbolden = .65f
            },
            DefaultFontSize = 16
        };

        StyleBoxFlat focus = Box(Colors.Transparent, 6, new Color("83ecff"));
        focus.SetBorderWidthAll(2);
        focus.DrawCenter = false;
        StyleBoxFlat field = Box(Ink, 6, Border);
        field.ContentMarginLeft = 15;
        field.ContentMarginRight = 12;
        StyleBoxFlat fieldHover = Box(new Color("205352"), 6, Colors.White);
        fieldHover.ContentMarginLeft = 15;
        fieldHover.ContentMarginRight = 12;

        foreach (string type in new[]
        {
            "OptionButton", "LineEdit"
        })
        {
            theme.SetStylebox("normal", type, field);
            theme.SetStylebox("hover", type, fieldHover);
            theme.SetStylebox("pressed", type, fieldHover);
            theme.SetStylebox("focus", type, focus);
            theme.SetColor("font_color", type, Colors.White);
        }

        StyleBoxFlat popup = Box(new Color("102840"), 9, Border);
        popup.SetContentMarginAll(10);
        theme.SetStylebox("panel", "PopupPanel", popup);
        theme.SetStylebox("panel", "PopupMenu", field);
        theme.SetStylebox("hover", "PopupMenu", Box(new Color("19639c"), 4));
        theme.SetConstant("v_separation", "PopupMenu", 13);
        StyleBoxFlat pressed = Box(new Color("084f91"), 22, Border);

        foreach (StyleBoxFlat style in new[]
        {
            _actionStyle, _actionHover, pressed
        })
        {
            style.ContentMarginLeft = 22;
            style.ContentMarginRight = 22;
        }

        theme.SetStylebox("normal", "Button", _actionStyle);
        theme.SetStylebox("hover", "Button", _actionHover);
        theme.SetStylebox("pressed", "Button", pressed);
        theme.SetStylebox("focus", "Button", focus);
        theme.SetColor("font_color", "Button", Colors.White);
        theme.SetColor("font_color", "Label", Colors.White);
        theme.SetStylebox("focus", "HSlider", focus);
        theme.SetStylebox("focus", "CheckButton", focus);

        var empty = new StyleBoxEmpty();

        foreach (string state in new[]
        {
            "normal", "pressed", "disabled"
        })
            theme.SetStylebox(state, "CheckButton", empty);

        StyleBoxFlat rollover = Box(new Color("5cd4ff55"), 19);
        theme.SetStylebox("hover", "CheckButton", rollover);
        theme.SetStylebox("hover_pressed", "CheckButton", rollover);
        StyleBoxFlat track = Box(new Color("0c2d2c"), 4);
        track.ContentMarginTop = track.ContentMarginBottom = 4;
        theme.SetStylebox("slider", "HSlider", track);
        theme.SetStylebox("grabber_area", "HSlider", Box(new Color("27baff"), 4));
        theme.SetStylebox("grabber_area_highlight", "HSlider", Box(new Color("a4efff"), 4));
        theme.SetIcon("checked", "CheckButton", SwitchIcon(true));
        theme.SetIcon("unchecked", "CheckButton", SwitchIcon(false));

        return theme;
    }

    private static ImageTexture SwitchIcon(bool enabled)
    {
        string top = enabled ? "#34cbff" : "#536d72";
        string bottom = enabled ? "#0064bd" : "#223f46";
        int x = enabled ? 44 : 16;

        return Svg($"""<svg width="60" height="32" xmlns="http://www.w3.org/2000/svg"><defs><linearGradient id="track" x2="0%" y2="100%"><stop stop-color="{top}"/><stop offset="1" stop-color="{bottom}"/></linearGradient></defs><rect x="1" y="1" width="58" height="30" rx="15" fill="url(#track)" stroke="#b7e5f1"/><circle cx="{x}" cy="17" r="12" fill="#06335a"/><circle cx="{x}" cy="15" r="11" fill="white"/></svg>""", 1);
    }

    private static ImageTexture Svg(string source, float scale)
    {
        using var image = new Image();
        image.LoadSvgFromString(source, scale);

        return ImageTexture.CreateFromImage(image);
    }

    private ImageTexture CategoryIcon(Category category, string id)
    {
        if (_appearance.Icon(id) is { } custom)
            return custom;

        string path = category switch
        {
            Category.Graphics => "M2 4H22V17H2Z M8 21H16M12 17V21",
            Category.Audio => "M3 9H7L12 4V20L7 15H3Z M16 8Q20 12 16 16 M19 5Q26 12 19 19",
            Category.Gameplay => "M7 6H17Q20 6 21 11L22 17Q21 21 17 17L15 15H9L7 17Q3 21 2 17L3 11Q4 6 7 6ZM6 11H10M8 9V13M15 12H15.1M18 10H18.1",
            Category.Camera => "M2 7H7L9 4H15L17 7H22V20H2ZM16 13A4 4 0 1 1 8 13A4 4 0 1 1 16 13",
            Category.Interactions => "M3 4H21V17H10L5 21V17H3ZM7 9H17M7 13H13",
            Category.Appearance => "M12 2A10 10 0 1 0 12 22Q16 22 14 18Q12 14 17 14Q23 14 22 10Q21 3 12 2ZM7 9H8M12 6H13M16 9H17M6 14H7",
            Category.Shortcuts => "M2 5H22V19H2ZM5 9H6M9 9H10M13 9H14M17 9H18M5 12H6M9 12H10M13 12H14M17 12H18M8 16H16",
            _ => throw new ArgumentOutOfRangeException(nameof(category))
        };

        return Svg($"""<svg width="24" height="24" xmlns="http://www.w3.org/2000/svg"><path d="{path}" fill="none" stroke="white" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"/></svg>""", 3);
    }

    private void Heading(string id, string title)
    {
        var line = new HBoxContainer
        {
            CustomMinimumSize = new Vector2(0, _category == Category.Appearance ? 46 : 52),
            Alignment = BoxContainer.AlignmentMode.Begin
        };

        line.AddThemeConstantOverride("separation", 13);
        _rows.AddChild(line);
        Label caption = Caption("✦  " + TextFor(id, title), 19);
        caption.AddThemeColorOverride("font_color", Gold);
        line.AddChild(caption);

        line.AddChild(new ColorRect
        {
            Color = new Color("f9e6ac66"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            CustomMinimumSize = new Vector2(0, 1)
        });
    }

    private HBoxContainer Row(string label)
    {
        var row = new HBoxContainer
        {
            CustomMinimumSize = new Vector2(0, RowHeight)
        };

        row.AddThemeConstantOverride("separation", 16);
        _rows.AddChild(row);
        Label title = Caption(label);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        row.AddChild(title);
        row.Draw += DrawDivider;

        void DrawDivider()
        {
            row.DrawLine(new Vector2(0, row.Size.Y - 1), row.Size - Vector2.One, new Color("ccffef26"));
        }

        return row;
    }

    private static void Field(HBoxContainer row, Control field, int width = FieldWidth)
    {
        field.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        field.CustomMinimumSize = new Vector2(width, 38);
        row.AddChild(field);
    }

    private Button Switch(string key, string caption, string group = Additional)
    {
        string label = TextFor(key, caption);

        return Toggle(Row(label), group, key, label);
    }

    private Button Toggle(HBoxContainer row, string group, string key, string label)
    {
        var toggle = new CheckButton
        {
            Name = key,
            AccessibilityName = label
        };

        Field(row, toggle, 64);
        Bind(group, key, Refresh);
        toggle.Toggled += Change;

        void Refresh()
        {
            toggle.SetPressedNoSignal(_settings.GetValue(group, key).AsBool());
        }

        void Change(bool enabled)
        {
            _settings.SetValue(group, key, enabled);
            PlayCue(enabled ? "dse_00_00.wav" : "dse_00_12.wav");
        }

        return toggle;
    }

    private HSlider Slider(HBoxContainer row, string group, string key, string label)
    {
        var slider = new HSlider
        {
            Name = key,
            AccessibilityName = label,
            Scrollable = false,
            MaxValue = 100,
            Step = 1
        };

        Field(row, slider, 228);
        Label percent = Caption("");
        percent.HorizontalAlignment = HorizontalAlignment.Right;
        Field(row, percent, 58);
        Bind(group, key, Refresh);
        slider.ValueChanged += amount => _settings.SetValue(group, key, amount);

        void Refresh()
        {
            int amount = _settings.GetValue(group, key).AsInt32();
            slider.SetValueNoSignal(amount);
            percent.Text = $"{amount}%";
        }

        return slider;
    }

    private void Number(HBoxContainer row, string key, string caption)
    {
        var input = new LineEdit
        {
            Name = key,
            AccessibilityName = caption,
            Alignment = HorizontalAlignment.Center,
            MaxLength = 10,
            SelectAllOnFocus = true
        };

        Field(row, input, 154);
        Bind(Additional, key, Refresh);
        input.FocusExited += Commit;
        input.TextSubmitted += _ => input.ReleaseFocus();

        void Refresh()
        {
            Variant setting = _settings.GetValue(Additional, key);
            input.Text = setting.VariantType == Variant.Type.Float ? setting.AsDouble().ToString("F1", CultureInfo.InvariantCulture) : setting.AsInt32().ToString(CultureInfo.InvariantCulture);
        }

        void Commit()
        {
            if (double.TryParse(input.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double amount))
                _settings.SetValue(Additional, key, amount);

            Refresh();
        }
    }

    private OptionButton Picker(string key, string caption)
    {
        string label = TextFor(key, caption);

        var picker = new OptionButton
        {
            Name = key,
            AccessibilityName = label,
            FitToLongestItem = false,
            ClipText = true
        };

        Field(Row(label), picker);

        return picker;
    }

    private void BindPicker(OptionButton picker, string key)
    {
        Bind(Additional, key, Refresh);
        picker.ItemSelected += Choose;

        void Refresh()
        {
            picker.Select(picker.GetItemIndex(_settings.GetValue(Additional, key).AsInt32()));
        }

        void Choose(long index)
        {
            _settings.SetValue(Additional, key, picker.GetItemId((int)index));
            PlayCue();
        }
    }
}