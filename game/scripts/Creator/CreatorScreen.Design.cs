using Godot;

public partial class CreatorScreen
{
    private Label _heading = null!;
    private HBoxContainer _sectionTabs = null!;
    private ScrollContainer _propertyScroll = null!;
    private MarginContainer _propertyMargin = null!;
    private Control _cameraTools = null!;
    private readonly Dictionary<string, string> _sections = [];
    private string Section
    {
        get
        {
            return _sections.GetValueOrDefault(_category, "");
        }
    }

    private bool _previewPhysics = true;
    private const float NavigationWidth = 56, InspectorWidth = 344, HeaderHeight = 50, FooterHeight = 50;

    private void BuildChrome()
    {
        Theme = MakeTheme();
        var background = new ColorRect
        {
            Color = Surface,
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(background);
        background.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var gradient = new Gradient
        {
            Colors = [new Color("b5afb3"), new Color("928f98")]
        };
        _stage = new TextureRect
        {
            MouseFilter = MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            Texture = new GradientTexture2D
            {
                Gradient = gradient,
                Width = 512,
                Height = 512,
                Fill = GradientTexture2D.FillEnum.Radial,
                FillFrom = new(.5f, .38f),
                FillTo = new(1, 1)
            }
        };
        AddChild(_stage);
        _preview = new CharacterPreview
        {
            Name = "CreatorPreview",
            LightingProfile = 0,
            EditorInput = true,
            RenderSize = new(880, 620),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale
        };
        AddChild(_preview);
        _thumbnailPreview = new CharacterPreview
        {
            Name = "ThumbnailRenderer",
            LightingProfile = 0,
            EditorInput = true,
            RenderSize = new(160, 160),
            Size = new(160, 160),
            Position = new(-2000, -2000)
        };
        AddChild(_thumbnailPreview);
        _top = PanelAt();
        _nav = PanelAt();
        _right = PanelAt();
        _bottom = PanelAt();
        foreach (var panel in new[]
        {
            _top,
            _nav,
            _right,
            _bottom
        })
        {
            panel.AddThemeStyleboxOverride("panel", Chrome());
        }

        var role = Text(_top, "CHARACTER CREATOR", 11);
        role.Position = new(18, 19);
        role.Modulate = Muted;
        _name = Text(_top, "New character", 14);
        _name.Position = new(190, 16);
        _name.Size = new(400, 24);
        _name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        IconButton(
            _top,
            "New",
            "new",
            new(
                0,
                9,
                34,
                32),
            () => Guard(OpenNew));
        IconButton(
            _top,
            "Load Card",
            "load",
            new(
                0,
                9,
                34,
                32),
            () => Guard(OpenCards));
        IconButton(
            _top,
            "Save",
            "save",
            new(
                0,
                9,
                34,
                32),
            () => Save(false));
        IconButton(
            _top,
            "Save as New",
            "copy",
            new(
                0,
                9,
                34,
                32),
            () => Save(true));
        IconButton(
            _top,
            "Back to Title",
            "back",
            new(
                0,
                9,
                34,
                32),
            () => Guard(
                () => Closed?.Invoke()));
        int row = 0;
        foreach (string category in new[]
        {
            "Identity",
            "Face",
            "Hair",
            "Body",
            "Clothing",
            "Personality"
        })
        {
            var button = IconButton(
                _nav,
                category,
                category,
                new(
                    6,
                    8 + 48 * row++,
                    44,
                    40),
                () => SelectCategory(category));
            button.Alignment = HorizontalAlignment.Center;
            button.AddThemeFontSizeOverride("font_size", 17);
            button.AddThemeConstantOverride("h_separation", 14);
            _categories[category] = button;
        }
        _undo = ToolbarButton(
            _nav,
            "",
            "undo",
            new(
                9,
                0,
                38,
                32),
            Undo);
        _redo = ToolbarButton(
            _nav,
            "",
            "redo",
            new(
                9,
                0,
                38,
                32),
            Redo);
        _undo.AccessibilityName = "Undo";
        _redo.AccessibilityName = "Redo";
        _voicePreview = new AudioStreamPlayer
        {
            Name = "CreatorVoicePreview"
        };
        AddChild(_voicePreview);
        _heading = Text(_right, "Identity", 24);
        _heading.Position = new(18, 12);
        _sectionTabs = new HBoxContainer
        {
            Position = new(18, 55),
            Size = new(308, 30)
        };
        _sectionTabs.AddThemeConstantOverride("separation", 6);
        _right.AddChild(_sectionTabs);
        _propertyScroll = new ScrollContainer
        {
            Name = "PropertiesScroll",
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        _right.AddChild(_propertyScroll);
        _propertyScroll.GetVScrollBar().ValueChanged += _ => ScheduleCatalogThumbnails();
        _properties = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _properties.AddThemeConstantOverride("separation", 14);
        _propertyMargin = new MarginContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _propertyMargin.AddThemeConstantOverride("margin_right", 12);
        _propertyScroll.AddChild(_propertyMargin);
        _propertyMargin.AddChild(_properties);
        _cameraTools = new Control
        {
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(_cameraTools);
        ToolbarButton(
            _cameraTools,
            "Full body",
            "Body",
            new(
                0,
                0,
                102,
                28),
            () => { _headView = false; _preview.FrameCreator(); });
        ToolbarButton(
            _cameraTools,
            "Face",
            "Face",
            new(
                110,
                0,
                72,
                28),
            () => { _headView = true; _preview.FrameHead(); });
        ToolbarButton(
            _cameraTools,
            "Reset camera",
            "reset",
            new(
                190,
                0,
                122,
                28),
            () => { _headView = false; _preview.FrameCreator(); });
        var previewLabel = Text(_bottom, "Clothing", 11);
        previewLabel.Position = new(14, 19);
        previewLabel.Modulate = Muted;
        _clothingStatePicker = new OptionButton
        {
            Position = new(70, 10),
            Size = new(180, 30),
            FitToLongestItem = false,
            AccessibilityName = "Preview clothing state"
        };
        _bottom.AddChild(_clothingStatePicker);
        _clothingStatePicker.ItemSelected += index => { _clothingState = _clothingStatePicker.GetItemId((int)index); QueuePreview(); };
        var physics = new CheckButton
        {
            Text = "Physics",
            ButtonPressed = true,
            Position = new(266, 10),
            Size = new(106, 30)
        };
        _bottom.AddChild(physics);
        physics.Toggled += enabled => { _previewPhysics = enabled; _preview.SetEditorPhysics(enabled); };
        var help = Text(_bottom, "Drag to rotate   /   Scroll to zoom", 11);
        help.Position = new(392, 19);
        help.Modulate = Muted;
        _status = Text(_bottom, "", 11);
        _status.Position = new(625, 19);
        _status.Size = new(235, 20);
        _status.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _status.Modulate = Muted;
    }

    private void Layout()
    {
        if (_top is null)
        {
            return;
        }

        float w = Mathf.Max(1280, Size.X), h = Mathf.Max(720, Size.Y), viewWidth = w - NavigationWidth - InspectorWidth;
        Bounds(_top, new(
            0,
            0,
            w,
            HeaderHeight));
        Bounds(_nav, new(
            0,
            HeaderHeight,
            NavigationWidth,
            h - HeaderHeight));
        Bounds(_right, new(
            w - InspectorWidth,
            HeaderHeight,
            InspectorWidth,
            h - HeaderHeight));
        var view = new Rect2(
            NavigationWidth,
            HeaderHeight,
            viewWidth,
            h - HeaderHeight - FooterHeight);
        Bounds(_stage, view);
        Bounds(_preview, view);
        Bounds(_bottom, new(
            NavigationWidth,
            h - FooterHeight,
            viewWidth,
            FooterHeight));
        Bounds(_cameraTools, new(
            NavigationWidth + 14,
            HeaderHeight + 14,
            320,
            30));
        float propertyTop = _category == "Identity" ? 58 : 99;
        Bounds(_propertyScroll, new(
            18,
            propertyTop,
            InspectorWidth - 36,
            h - HeaderHeight - propertyTop - 16));
        _undo.Position = new(9, h - HeaderHeight - 86);
        _redo.Position = new(9, h - HeaderHeight - 44);
        float x = w - 244;
        foreach (var button in _top.GetChildren().OfType<Button>())
        {
            button.Position = new(x, 9);
            x += button.Size.X + 8;
        }
        _preview.ResizeEditorViewport(new((int)view.Size.X, (int)view.Size.Y));
        if (_hairScroll is not null && IsInstanceValid(_hairScroll))
        {
            _hairScroll.CustomMinimumSize = new(0, Mathf.Max(214, h - 385));
        }
    }

    private void BuildSections()
    {
        _heading.Text = _category;
        foreach (var child in _sectionTabs.GetChildren())
        {
            _sectionTabs.RemoveChild(child);
            child.QueueFree();
        }
        string[] names = _category switch
        {
            "Face" => ["Shape", "Eyes", "Brows", "Details"],
            "Hair" => ["Style", "Color"],
            "Body" => Document.Gender == 1 ? ["Figure", "Chest", "Skin", "Details"] : ["Figure", "Skin", "Details"],
            "Clothing" => ["Outfit", "Colors"],
            "Personality" => ["Character", "Voice", "Traits", "Preferences"],
            _ => ["Profile"]
        };
        if (!names.Contains(Section))
        {
            _sections[_category] = names[0];
        }

        _sectionTabs.Visible = names.Length > 1;
        foreach (string name in names.Length > 1 ? names : [])
        {
            var button = new Button
            {
                Text = name,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = new(0, 30),
                MouseDefaultCursorShape = CursorShape.PointingHand
            };
            button.AddThemeFontSizeOverride("font_size", 12);
            button.AddThemeStyleboxOverride("normal", Box(name == Section ? Accent : new Color("30333b"), name == Section ? new Color("69b5ff") : new Color("525660")));
            _sectionTabs.AddChild(button);
            button.Pressed += () => { _sections[_category] = name; BuildProperties(); };
        }
        _propertyMargin.AddThemeConstantOverride("margin_right", _category == "Hair" && Section == "Style" ? 0 : 12);
        Layout();

        _propertyScroll.VerticalScrollMode = _category == "Hair" && Section == "Style" ? ScrollContainer.ScrollMode.Disabled : ScrollContainer.ScrollMode.Auto;
    }

    private static Button IconButton(
        Node parent,
        string label,
        string icon,
        Rect2 bounds,
        Action action)
    {
        var button = ToolbarButton(
            parent,
            "",
            icon,
            bounds,
            action);
        button.AccessibilityName = label;
        button.IconAlignment = HorizontalAlignment.Center;

        return button;
    }

    private static Button ToolbarButton(
        Node parent,
        string text,
        string icon,
        Rect2 bounds,
        Action action)
    {
        var button = ButtonAt(
            parent,
            text,
            bounds,
            action);
        button.Icon = CreatorIcons.Get(icon);
        button.AddThemeConstantOverride("icon_max_width", 18);
        button.AddThemeConstantOverride("h_separation", 7);

        return button;
    }

    private static StyleBoxFlat NavigationStyle(bool selected)
    {
        var style = Box(selected ? Accent : Surface, selected ? Accent : new Color("40434c"));
        style.SetCornerRadiusAll(0);
        style.SetBorderWidthAll(0);
        style.BorderWidthBottom = 1;
        style.ContentMarginLeft = 8;
        style.ContentMarginRight = 8;

        return style;
    }

    private static StyleBoxFlat ThumbnailStyle(bool selected)
    {
        var style = Box(new("8d8b92"), selected ? new Color("63b5ff") : new Color("a1a0a6"));
        style.SetBorderWidthAll(selected ? 3 : 1);
        style.ContentMarginLeft = 2;
        style.ContentMarginRight = 2;
        style.ContentMarginTop = 2;
        style.ContentMarginBottom = 2;

        return style;
    }

    private static StyleBoxFlat Chrome()
    {
        var box = Box(Surface, new("43464f"));
        box.SetCornerRadiusAll(0);
        box.SetBorderWidthAll(0);
        box.BorderWidthBottom = 1;
        box.BorderWidthRight = 1;

        return box;
    }

    private static Theme MakeTheme()
    {
        var theme = new Theme
        {
            DefaultFont = new SystemFont
            {
                FontNames = ["Segoe UI", "Noto Sans"],
                FontWeight = 400,
                MultichannelSignedDistanceField = true
            },
            DefaultFontSize = 14
        };
        theme.SetStylebox("panel", "Panel", Chrome());
        foreach (string type in new[]
        {
            "Button",
            "OptionButton"
        })
        {
            theme.SetStylebox("normal", type, Box(new("30333b"), new("565963")));
            theme.SetStylebox("hover", type, Box(new("3c424d"), new("8694a8")));
            theme.SetStylebox("pressed", type, Box(new("2879d1"), Accent));
            theme.SetStylebox("disabled", type, Box(new("292c33"), new("41444c")));
            theme.SetStylebox("focus", type, Box(Colors.Transparent, new("8bc9ff")));
            theme.SetColor("font_color", type, Ink);
            theme.SetColor("font_disabled_color", type, new("858a96"));
        }
        theme.SetColor("font_color", "Label", Ink);
        foreach (string type in new[]
        {
            "LineEdit",
            "TextEdit"
        })
        {
            theme.SetStylebox("normal", type, Box(new("1e2128"), new("4c505a")));
            theme.SetStylebox("focus", type, Box(new("1e2128"), Accent));
            theme.SetColor("font_color", type, Ink);
        }
        var track = Box(new("535761"), new("535761"));
        track.ContentMarginTop = 2;
        track.ContentMarginBottom = 2;
        track.SetBorderWidthAll(0);
        var fill = Box(Accent, Accent);
        fill.ContentMarginTop = 2;
        fill.ContentMarginBottom = 2;
        fill.SetBorderWidthAll(0);
        theme.SetStylebox("slider", "HSlider", track);
        theme.SetStylebox("grabber_area", "HSlider", fill);
        theme.SetStylebox("grabber_area_highlight", "HSlider", fill);
        theme.SetIcon("grabber", "HSlider", CreatorIcons.Get("knob"));
        theme.SetIcon("grabber_highlight", "HSlider", CreatorIcons.Get("knob"));
        var scrollTrack = Box(new("24272e"), new("24272e"));
        scrollTrack.ContentMarginLeft = 3;
        scrollTrack.ContentMarginRight = 3;
        scrollTrack.SetBorderWidthAll(0);
        var thumb = Box(new("5e6571"), new("5e6571"));
        thumb.ContentMarginLeft = 3;
        thumb.ContentMarginRight = 3;
        thumb.SetBorderWidthAll(0);
        theme.SetStylebox("scroll", "VScrollBar", scrollTrack);
        theme.SetStylebox("grabber", "VScrollBar", thumb);
        theme.SetStylebox("grabber_highlight", "VScrollBar", Box(new("8793a5")));
        theme.SetStylebox("grabber_pressed", "VScrollBar", Box(Accent));

        return theme;
    }
}
