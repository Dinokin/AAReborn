using Godot;

public partial class CreatorScreen
{
    private const int StageGradientDimension = 512;
    private const int ChromeLabelFontSize = 11;
    private const int ChromeControlFontSize = 11;
    private const int NavigationFontSize = 12;
    private const int NavigationStartY = 6;
    private const int NavigationStep = 40;
    private const int NavigationButtonX = 6;
    private const int NavigationButtonWidth = 32;
    private const int NavigationButtonHeight = 32;
    private const int SectionTabSeparation = 6;
    private const int SectionTabHeight = 24;
    private const int PropertiesSeparation = 6;
    private const int PropertiesRightMargin = 8;
    private const int MinimumCreatorWidth = 1280;
    private const int MinimumCreatorHeight = 720;
    private const int CameraToolsInset = 14;
    private const int CameraToolsWidth = 320;
    private const int CameraToolsHeight = 30;
    private const int IdentityPropertyTop = 12;
    private const int OtherPropertyTop = 48;
    private const int PropertyBottomMargin = 16;
    private const int PropertyLeftMargin = 12;
    private const int PropertyHorizontalMargins = 24;
    private const int HistoryButtonX = 9;
    private const int HeaderToolsRightInset = 190;
    private const int HeaderToolsTop = 9;
    private const int HeaderToolsGap = 8;
    private const int ToolbarIconSize = 14;
    private const int ToolbarSeparation = 7;
    private const int NavigationHorizontalPadding = 8;
    private const int ThumbnailSelectedBorderWidth = 3;
    private const int ThumbnailBorderWidth = 1;
    private const int ThumbnailMargin = 2;
    private const int ThemeFontWeight = 400;
    private const int SliderThemeMargin = 2;
    private const int ScrollbarThemeMargin = 3;
    private const int FooterHorizontalPadding = 12;
    private const int FooterControlSeparation = 8;
    private static readonly Vector2 StageGradientStart = new(.5f, .38f);
    private static readonly Vector2I CreatorRenderSize = new(880, 620);
    private static readonly Vector2I ThumbnailRenderSize = new(160, 160);
    private static readonly Vector2 CreatorRolePosition = new(18, 19);
    private static readonly Vector2 CreatorNamePosition = new(190, 16);
    private static readonly Vector2 CreatorNameSize = new(400, 24);
    private static readonly Vector2 SectionTabsPosition = new(12, 12);
    private static readonly Vector2 SectionTabsSize = new(280, 24);
    private static readonly Vector2 ClothingPickerSize = new(130, 26);
    private static readonly Rect2 HeaderToolBounds = new(
        0,
        HeaderToolsTop,
        28,
        26);
    private static readonly Rect2 HistoryToolBounds = new(
        HistoryButtonX,
        0,
        28,
        26);
    private static readonly Rect2 BodyCameraBounds = new(
        0,
        0,
        90,
        24);
    private static readonly Rect2 FaceCameraBounds = new(
        98,
        0,
        60,
        24);
    private static readonly Rect2 ResetCameraBounds = new(
        166,
        0,
        104,
        24);

    private HBoxContainer _sectionTabs = null!;
    private ScrollContainer _propertyScroll = null!;
    private MarginContainer _propertyMargin = null!;
    private Control _cameraTools = null!;
    private readonly Dictionary<CreatorCategory, CreatorSection> _sections = [];
    private CreatorSection Section
    {
        get
        {
            return _sections.GetValueOrDefault(_category);
        }
    }

    private const float InspectorWidth = 304;
    private const float HeaderHeight = 42;
    private const float NavigationWidth = 44;
    private const float FooterHeight = 42;
    private const int HistoryToolInset = 76;
    private const int HistoryToolStep = 34;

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
                Width = StageGradientDimension,
                Height = StageGradientDimension,
                Fill = GradientTexture2D.FillEnum.Radial,
                FillFrom = StageGradientStart,
                FillTo = new(1, 1)
            }
        };
        AddChild(_stage);
        _preview = new CharacterPreview
        {
            Name = "CreatorPreview",
            LightingProfile = 0,
            EditorInput = true,
            MouseFilter = MouseFilterEnum.Ignore,
            RenderSize = CreatorRenderSize,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale
        };
        _preview.TooltipText = "Drag to rotate / Scroll to zoom";
        AddChild(_preview);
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
            global::Godot.Panel receiverPanel = panel;
            global::Godot.StringName computedName = "panel";
            global::Godot.StyleBox computedStylebox = Chrome();
            receiverPanel.AddThemeStyleboxOverride(computedName, computedStylebox);
        }

        var role = Text(_top, "CHARACTER CREATOR", ChromeLabelFontSize);
        role.Position = CreatorRolePosition;
        role.Modulate = Muted;
        _name = Text(_top, "No character loaded", DefaultTextFontSize);
        _name.Position = CreatorNamePosition;
        _name.Size = CreatorNameSize;
        _name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        var newButton = IconButton(
            _top,
            "New",
            "new",
            HeaderToolBounds,
            () => Guard(
                OpenNew));
        var loadButton = IconButton(
            _top,
            "Load Card",
            "load",
            HeaderToolBounds,
            () => Guard(
                OpenCards));
        IconButton(
            _top,
            "Save",
            "save",
            HeaderToolBounds,
            () => Save(false));
        IconButton(
            _top,
            "Save as New",
            "copy",
            HeaderToolBounds,
            () => Save(true));
        var backButton = IconButton(
            _top,
            "Back to Title",
            "back",
            HeaderToolBounds,
            () => Guard(
                () => Closed?.Invoke()));
        int row = 0;
        foreach (var category in new[]
        {
            CreatorCategory.Identity,
            CreatorCategory.Face,
            CreatorCategory.Hair,
            CreatorCategory.Body,
            CreatorCategory.Clothing,
            CreatorCategory.Personality,
            CreatorCategory.Overrides
        })
        {
            string name = category.ToString();
            global::Godot.Node computedParent = _nav;
            string computedLabel = name;
            float computedY = NavigationStartY + NavigationStep * row++;
            global::Godot.Rect2 computedBounds = new(
                NavigationButtonX,
                computedY,
                NavigationButtonWidth,
                NavigationButtonHeight);
            var button = IconButton(
                computedParent,
                computedLabel,
                computedLabel,
                computedBounds,
                () => SelectCategory(category));
            button.Alignment = HorizontalAlignment.Center;
            button.AddThemeFontSizeOverride("font_size", NavigationFontSize);
            _categories[category] = button;
        }
        _undo = IconButton(
            _top,
            "Undo",
            "undo",
            HistoryToolBounds,
            Undo);
        _redo = IconButton(
            _top,
            "Redo",
            "redo",
            HistoryToolBounds,
            Redo);
        _voicePreview = new AudioStreamPlayer
        {
            Name = "CreatorVoicePreview"
        };
        AddChild(_voicePreview);
        _sectionTabs = new HBoxContainer
        {
            Position = SectionTabsPosition,
            Size = SectionTabsSize
        };
        _sectionTabs.AddThemeConstantOverride("separation", SectionTabSeparation);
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
        _properties.AddThemeConstantOverride("separation", PropertiesSeparation);
        _propertyMargin = new MarginContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        _propertyMargin.AddThemeConstantOverride("margin_right", PropertiesRightMargin);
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
            BodyCameraBounds,
            () =>
            {
                _headView = false;
                _preview.FrameCreator();
            });
        ToolbarButton(
            _cameraTools,
            "Face",
            "Face",
            FaceCameraBounds,
            () =>
            {
                _headView = true;
                _preview.FrameHead();
            });
        ToolbarButton(
            _cameraTools,
            "Reset camera",
            "reset",
            ResetCameraBounds,
            () =>
            {
                _headView = false;
                _preview.FrameCreator();
            });
        var footer = new HBoxContainer
        {
            Name = "CreatorPreviewToolbar"
        };
        _bottom.AddChild(footer);
        footer.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        footer.OffsetLeft = FooterHorizontalPadding;
        footer.OffsetRight = -FooterHorizontalPadding;
        footer.AddThemeConstantOverride("separation", FooterControlSeparation);
        BuildPreviewStylePicker(footer);
        var previewLabel = Text(footer, "Clothing", ChromeLabelFontSize);
        previewLabel.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        previewLabel.Modulate = Muted;
        _clothingStatePicker = new OptionButton
        {
            CustomMinimumSize = ClothingPickerSize,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            FitToLongestItem = false,
            AccessibilityName = "Preview clothing state"
        };
        _clothingStatePicker.AddThemeFontSizeOverride("font_size", ChromeControlFontSize);
        footer.AddChild(_clothingStatePicker);
        _clothingStatePicker.ItemSelected += index =>
        {
            int selectedIndex = (int)index;
            _clothingState = _clothingStatePicker.GetItemId(selectedIndex);
            QueuePreview();
            if (_category == CreatorCategory.Clothing && Section == CreatorSection.Meshes)
            {
                RefreshClothingOptions();
            }
        };
        BuildPreviewMotionControls(footer);
        _status = Text(footer, "", ChromeLabelFontSize);
        _status.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _status.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _status.HorizontalAlignment = HorizontalAlignment.Right;
        _status.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _status.Modulate = Muted;
        foreach (var button in FindChildren(
            "*",
            "BaseButton",
            true,
            false).OfType<BaseButton>())
        {
            if (button == newButton || button == loadButton || button == backButton)
            {
                continue;
            }

            _documentButtons.Add(button);
            button.Disabled = true;
        }
    }

    private void Layout()
    {
        if (_right is null)
        {
            return;
        }

        CloseCreatorPopover(false);
        float width = Mathf.Max(MinimumCreatorWidth, Size.X);
        float height = Mathf.Max(MinimumCreatorHeight, Size.Y);
        float contentTop = HeaderHeight;
        float viewWidth = width - NavigationWidth - InspectorWidth;
        float inspectorX = width - InspectorWidth;
        float viewHeight = height - contentTop - FooterHeight;
        float inspectorHeight = height - contentTop;
        float bottomY = height - FooterHeight;
        var topBounds = new Rect2(
            0,
            0,
            width,
            HeaderHeight);
        var navigationBounds = new Rect2(
            0,
            HeaderHeight,
            NavigationWidth,
            inspectorHeight);
        var inspectorBounds = new Rect2(
            inspectorX,
            contentTop,
            InspectorWidth,
            inspectorHeight);
        var viewBounds = new Rect2(
            NavigationWidth,
            contentTop,
            viewWidth,
            viewHeight);
        var bottomBounds = new Rect2(
            NavigationWidth,
            bottomY,
            viewWidth,
            FooterHeight);
        Bounds(_top, topBounds);
        Bounds(_nav, navigationBounds);
        Bounds(_right, inspectorBounds);
        Bounds(_stage, viewBounds);
        Bounds(_preview, viewBounds);
        Bounds(_bottom, bottomBounds);
        float cameraY = contentTop + CameraToolsInset;
        float cameraX = NavigationWidth + CameraToolsInset;
        var cameraBounds = new Rect2(
            cameraX,
            cameraY,
            CameraToolsWidth,
            CameraToolsHeight);
        Bounds(_cameraTools, cameraBounds);

        float propertyTop = _category == CreatorCategory.Identity ? IdentityPropertyTop : OtherPropertyTop;
        float propertyWidth = InspectorWidth - PropertyHorizontalMargins;
        float propertyHeight = height - contentTop - propertyTop - PropertyBottomMargin;
        var propertyBounds = new Rect2(
            PropertyLeftMargin,
            propertyTop,
            propertyWidth,
            propertyHeight);
        Bounds(_propertyScroll, propertyBounds);
        float historyX = width - HeaderToolsRightInset - HistoryToolInset;
        _undo.Position = new(historyX, HeaderToolsTop);
        _redo.Position = new(historyX + HistoryToolStep, HeaderToolsTop);
        float toolX = width - HeaderToolsRightInset;
        foreach (var button in _top.GetChildren().OfType<Button>())
        {
            if (button == _undo || button == _redo)
            {
                continue;
            }

            button.Position = new(toolX, HeaderToolsTop);
            toolX += button.Size.X + HeaderToolsGap;
        }
        int logicalWidth = (int)viewWidth;
        int logicalHeight = (int)viewHeight;
        var logicalSize = new Vector2I(logicalWidth, logicalHeight);
        _preview.ResizeEditorViewport(logicalSize);
    }

    private void BuildSections()
    {
        foreach (var child in _sectionTabs.GetChildren())
        {
            _sectionTabs.RemoveChild(child);
            child.QueueFree();
        }
        CreatorSection[] names = _category switch
        {
            CreatorCategory.Face => [CreatorSection.Shape, CreatorSection.Eyes, CreatorSection.Brows, CreatorSection.Details],
            CreatorCategory.Hair => [CreatorSection.Style, CreatorSection.Color],
            CreatorCategory.Body => Document.Gender == 1 ? [CreatorSection.Figure, CreatorSection.Chest, CreatorSection.Skin, CreatorSection.Details] : [CreatorSection.Figure, CreatorSection.Skin, CreatorSection.Details],
            CreatorCategory.Clothing => [CreatorSection.Outfit, CreatorSection.Colors, CreatorSection.Meshes],
            CreatorCategory.Personality => [CreatorSection.Character, CreatorSection.Voice, CreatorSection.Traits, CreatorSection.Preferences],
            CreatorCategory.Overrides => [CreatorSection.FileOverrides, CreatorSection.Styles],
            CreatorCategory.Identity => [CreatorSection.Profile],
            _ => [CreatorSection.Profile]
        };
        if (!names.Contains(Section))
        {
            _sections[_category] = names[0];
        }

        _sectionTabs.Visible = names.Length > 1;
        foreach (var name in names.Length > 1 ? names : [])
        {
            var button = new Button
            {
                Text = name == CreatorSection.FileOverrides ? "File Overrides" : name.ToString(),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = new(0, SectionTabHeight),
                MouseDefaultCursorShape = CursorShape.PointingHand
            };
            button.AddThemeFontSizeOverride("font_size", ChromeControlFontSize);
            global::Godot.Button receiverButton = button;
            global::Godot.StringName computedName2 = "normal";
            global::Godot.Color computedColor4 = name == Section ? Accent : new Color("30333b");
            global::Godot.Color? computedBorder3 = name == Section ? new Color("69b5ff") : new Color("525660");
            global::Godot.StyleBox computedStylebox2 = Box(computedColor4, computedBorder3);
            receiverButton.AddThemeStyleboxOverride(computedName2, computedStylebox2);
            _sectionTabs.AddChild(button);
            button.Pressed += () =>
            {
                _sections[_category] = name;
                BuildProperties();
            };
        }
        _propertyMargin.AddThemeConstantOverride("margin_right", PropertiesRightMargin);
        _propertyScroll.VerticalScrollMode = ScrollContainer.ScrollMode.Auto;
        Layout();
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
        button.TooltipText = label;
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
        button.AddThemeConstantOverride("icon_max_width", ToolbarIconSize);
        button.AddThemeConstantOverride("h_separation", ToolbarSeparation);

        return button;
    }

    private static StyleBoxFlat NavigationStyle(bool selected)
    {
        global::Godot.Color computedColor = selected ? Accent : Surface;
        global::Godot.Color? computedBorder = selected ? Accent : new Color("40434c");
        var style = Box(computedColor, computedBorder);
        style.SetCornerRadiusAll(0);
        style.SetBorderWidthAll(0);
        style.BorderWidthBottom = 1;
        style.ContentMarginLeft = NavigationHorizontalPadding;
        style.ContentMarginRight = NavigationHorizontalPadding;

        return style;
    }

    private static StyleBoxFlat ThumbnailStyle(bool selected)
    {
        global::Godot.Color computedColor2 = new("8d8b92");
        global::Godot.Color? computedBorder2 = selected ? new Color("63b5ff") : new Color("a1a0a6");
        var style = Box(computedColor2, computedBorder2);
        global::Godot.StyleBoxFlat receiverStyle = style;
        int computedWidth2 = selected ? ThumbnailSelectedBorderWidth : ThumbnailBorderWidth;
        receiverStyle.SetBorderWidthAll(computedWidth2);
        style.ContentMarginLeft = ThumbnailMargin;
        style.ContentMarginRight = ThumbnailMargin;
        style.ContentMarginTop = ThumbnailMargin;
        style.ContentMarginBottom = ThumbnailMargin;

        return style;
    }

    private static StyleBoxFlat Chrome()
    {
        var border = new Color("43464f");
        var box = Box(Surface, border);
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
                FontWeight = ThemeFontWeight,
                MultichannelSignedDistanceField = true
            },
            DefaultFontSize = DefaultTextFontSize
        };
        global::Godot.Theme receiverTheme = theme;
        global::Godot.StringName computedName4 = "panel";
        global::Godot.StringName computedThemeType = "Panel";
        global::Godot.StyleBox computedTexture = Chrome();
        receiverTheme.SetStylebox(computedName4, computedThemeType, computedTexture);
        foreach (string type in new[]
        {
            "Button",
            "OptionButton"
        })
        {
            global::Godot.Theme receiverTheme2 = theme;
            global::Godot.StringName computedName5 = "normal";
            global::Godot.StringName computedThemeType2 = type;
            var normalBackground = new Color("30333b");
            var normalBorder = new Color("565963");
            global::Godot.StyleBox computedTexture2 = Box(normalBackground, normalBorder);
            receiverTheme2.SetStylebox(computedName5, computedThemeType2, computedTexture2);
            global::Godot.Theme receiverTheme3 = theme;
            global::Godot.StringName computedName6 = "hover";
            global::Godot.StringName computedThemeType3 = type;
            var hoverBackground = new Color("3c424d");
            var hoverBorder = new Color("8694a8");
            global::Godot.StyleBox computedTexture3 = Box(hoverBackground, hoverBorder);
            receiverTheme3.SetStylebox(computedName6, computedThemeType3, computedTexture3);
            global::Godot.Theme receiverTheme4 = theme;
            global::Godot.StringName computedName7 = "pressed";
            global::Godot.StringName computedThemeType4 = type;
            var pressedBackground = new Color("2879d1");
            global::Godot.StyleBox computedTexture4 = Box(pressedBackground, Accent);
            receiverTheme4.SetStylebox(computedName7, computedThemeType4, computedTexture4);
            global::Godot.Theme receiverTheme5 = theme;
            global::Godot.StringName computedName8 = "disabled";
            global::Godot.StringName computedThemeType5 = type;
            var disabledBackground = new Color("292c33");
            var disabledBorder = new Color("41444c");
            global::Godot.StyleBox computedTexture5 = Box(disabledBackground, disabledBorder);
            receiverTheme5.SetStylebox(computedName8, computedThemeType5, computedTexture5);
            global::Godot.Theme receiverTheme6 = theme;
            global::Godot.StringName computedName9 = "focus";
            global::Godot.StringName computedThemeType6 = type;
            var focusBorder = new Color("8bc9ff");
            global::Godot.StyleBox computedTexture6 = Box(Colors.Transparent, focusBorder);
            receiverTheme6.SetStylebox(computedName9, computedThemeType6, computedTexture6);
            theme.SetColor("font_color", type, Ink);
            var disabledFontColor = new Color("858a96");
            theme.SetColor("font_disabled_color", type, disabledFontColor);
        }
        foreach (string type in new[] { "CheckBox", "CheckButton" })
        {
            var checkboxStyle = new StyleBoxEmpty();
            foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled" })
            {
                theme.SetStylebox(state, type, checkboxStyle);
            }
            var focus = Box(Colors.Transparent, Accent);
            focus.ContentMarginLeft = 0;
            focus.ContentMarginRight = 0;
            focus.ContentMarginTop = 0;
            focus.ContentMarginBottom = 0;
            theme.SetStylebox("focus", type, focus);
            theme.SetColor("font_color", type, Ink);
            theme.SetColor("font_pressed_color", type, Ink);
            theme.SetColor("font_hover_color", type, Ink);
            theme.SetColor("font_hover_pressed_color", type, Ink);
        }
        theme.SetColor("font_color", "Label", Ink);
        foreach (string type in new[]
        {
            "LineEdit",
            "TextEdit"
        })
        {
            global::Godot.Theme receiverTheme7 = theme;
            global::Godot.StringName computedName10 = "normal";
            global::Godot.StringName computedThemeType7 = type;
            var inputBackground = new Color("1e2128");
            var inputBorder = new Color("4c505a");
            global::Godot.StyleBox computedTexture7 = Box(inputBackground, inputBorder);
            receiverTheme7.SetStylebox(computedName10, computedThemeType7, computedTexture7);
            global::Godot.Theme receiverTheme8 = theme;
            global::Godot.StringName computedName11 = "focus";
            global::Godot.StringName computedThemeType8 = type;
            var focusedInputBackground = new Color("1e2128");
            global::Godot.StyleBox computedTexture8 = Box(focusedInputBackground, Accent);
            receiverTheme8.SetStylebox(computedName11, computedThemeType8, computedTexture8);
            theme.SetColor("font_color", type, Ink);
        }
        var trackColor = new Color("535761");
        var track = Box(trackColor, trackColor);
        track.ContentMarginTop = SliderThemeMargin;
        track.ContentMarginBottom = SliderThemeMargin;
        track.SetBorderWidthAll(0);
        var fill = Box(Accent, Accent);
        fill.ContentMarginTop = SliderThemeMargin;
        fill.ContentMarginBottom = SliderThemeMargin;
        fill.SetBorderWidthAll(0);
        theme.SetStylebox("slider", "HSlider", track);
        theme.SetStylebox("grabber_area", "HSlider", fill);
        theme.SetStylebox("grabber_area_highlight", "HSlider", fill);
        global::Godot.Theme receiverTheme9 = theme;
        global::Godot.StringName computedName12 = "grabber";
        global::Godot.StringName computedThemeType9 = "HSlider";
        global::Godot.Texture2D computedTexture9 = CreatorIcons.Get("knob");
        receiverTheme9.SetIcon(computedName12, computedThemeType9, computedTexture9);
        global::Godot.Theme receiverTheme10 = theme;
        global::Godot.StringName computedName13 = "grabber_highlight";
        global::Godot.StringName computedThemeType10 = "HSlider";
        global::Godot.Texture2D computedTexture10 = CreatorIcons.Get("knob");
        receiverTheme10.SetIcon(computedName13, computedThemeType10, computedTexture10);
        var scrollTrackColor = new Color("24272e");
        var scrollTrack = Box(scrollTrackColor, scrollTrackColor);
        scrollTrack.ContentMarginLeft = ScrollbarThemeMargin;
        scrollTrack.ContentMarginRight = ScrollbarThemeMargin;
        scrollTrack.SetBorderWidthAll(0);
        var thumbColor = new Color("5e6571");
        var thumb = Box(thumbColor, thumbColor);
        thumb.ContentMarginLeft = ScrollbarThemeMargin;
        thumb.ContentMarginRight = ScrollbarThemeMargin;
        thumb.SetBorderWidthAll(0);
        theme.SetStylebox("scroll", "VScrollBar", scrollTrack);
        theme.SetStylebox("grabber", "VScrollBar", thumb);
        global::Godot.Theme receiverTheme11 = theme;
        global::Godot.StringName computedName14 = "grabber_highlight";
        global::Godot.StringName computedThemeType11 = "VScrollBar";
        var highlightedScrollbarBackground = new Color("8793a5");
        global::Godot.StyleBox computedTexture11 = Box(highlightedScrollbarBackground);
        receiverTheme11.SetStylebox(computedName14, computedThemeType11, computedTexture11);
        global::Godot.Theme receiverTheme12 = theme;
        global::Godot.StringName computedName15 = "grabber_pressed";
        global::Godot.StringName computedThemeType12 = "VScrollBar";
        global::Godot.StyleBox computedTexture12 = Box(Accent);
        receiverTheme12.SetStylebox(computedName15, computedThemeType12, computedTexture12);

        return theme;
    }
}
