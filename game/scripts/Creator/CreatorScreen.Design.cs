using Godot;

public partial class CreatorScreen
{
    private const int StageGradientDimension = 512;
    private const int ChromeLabelFontSize = 11;
    private const int ChromeHeadingFontSize = 24;
    private const int ChromeControlFontSize = 12;
    private const int NavigationFontSize = 17;
    private const int NavigationIconSeparation = 14;
    private const int NavigationStartY = 8;
    private const int NavigationStep = 48;
    private const int NavigationButtonX = 6;
    private const int NavigationButtonWidth = 44;
    private const int NavigationButtonHeight = 40;
    private const int SectionTabSeparation = 6;
    private const int SectionTabHeight = 30;
    private const int PropertiesSeparation = 14;
    private const int PropertiesRightMargin = 12;
    private const int MinimumCreatorWidth = 1280;
    private const int MinimumCreatorHeight = 720;
    private const int CameraToolsInset = 14;
    private const int CameraToolsWidth = 320;
    private const int CameraToolsHeight = 30;
    private const int IdentityPropertyTop = 58;
    private const int OtherPropertyTop = 99;
    private const int PropertyBottomMargin = 16;
    private const int PropertyLeftMargin = 18;
    private const int PropertyHorizontalMargins = 36;
    private const int HistoryButtonX = 9;
    private const int UndoBottomOffset = 86;
    private const int RedoBottomOffset = 44;
    private const int HeaderToolsRightInset = 244;
    private const int HeaderToolsTop = 9;
    private const int HeaderToolsGap = 8;
    private const int MinimumHairScrollHeight = 214;
    private const int HairScrollReservedHeight = 385;
    private const int ToolbarIconSize = 18;
    private const int ToolbarSeparation = 7;
    private const int NavigationHorizontalPadding = 8;
    private const int ThumbnailSelectedBorderWidth = 3;
    private const int ThumbnailBorderWidth = 1;
    private const int ThumbnailMargin = 2;
    private const int ThemeFontWeight = 400;
    private const int SliderThemeMargin = 2;
    private const int ScrollbarThemeMargin = 3;
    private static readonly Vector2 StageGradientStart = new(.5f, .38f);
    private static readonly Vector2I CreatorRenderSize = new(880, 620);
    private static readonly Vector2I ThumbnailRenderSize = new(160, 160);
    private static readonly Vector2 ThumbnailControlSize = new(160, 160);
    private static readonly Vector2 ThumbnailOffscreenPosition = new(-2000, -2000);
    private static readonly Vector2 CreatorRolePosition = new(18, 19);
    private static readonly Vector2 CreatorNamePosition = new(190, 16);
    private static readonly Vector2 CreatorNameSize = new(400, 24);
    private static readonly Vector2 CreatorHeadingPosition = new(18, 12);
    private static readonly Vector2 SectionTabsPosition = new(18, 55);
    private static readonly Vector2 SectionTabsSize = new(308, 30);
    private static readonly Vector2 ClothingLabelPosition = new(14, 19);
    private static readonly Vector2 ClothingPickerPosition = new(70, 10);
    private static readonly Vector2 ClothingPickerSize = new(180, 30);
    private static readonly Vector2 PhysicsTogglePosition = new(266, 10);
    private static readonly Vector2 PhysicsToggleSize = new(106, 30);
    private static readonly Vector2 CreatorHelpPosition = new(392, 19);
    private static readonly Vector2 CreatorStatusPosition = new(625, 19);
    private static readonly Vector2 CreatorStatusSize = new(235, 20);
    private static readonly Rect2 HeaderToolBounds = new(
        0,
        HeaderToolsTop,
        34,
        32);
    private static readonly Rect2 HistoryToolBounds = new(
        HistoryButtonX,
        0,
        38,
        32);
    private static readonly Rect2 BodyCameraBounds = new(
        0,
        0,
        102,
        28);
    private static readonly Rect2 FaceCameraBounds = new(
        110,
        0,
        72,
        28);
    private static readonly Rect2 ResetCameraBounds = new(
        190,
        0,
        122,
        28);

    private Label _heading = null!;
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
            RenderSize = CreatorRenderSize,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale
        };
        AddChild(_preview);
        _thumbnailPreview = new CharacterPreview
        {
            Name = "ThumbnailRenderer",
            LightingProfile = 0,
            EditorInput = true,
            RenderSize = ThumbnailRenderSize,
            Size = ThumbnailControlSize,
            Position = ThumbnailOffscreenPosition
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
            global::Godot.Panel receiverPanel = panel;
            global::Godot.StringName computedName = "panel";
            global::Godot.StyleBox computedStylebox = Chrome();
            receiverPanel.AddThemeStyleboxOverride(computedName, computedStylebox);
        }

        var role = Text(_top, "CHARACTER CREATOR", ChromeLabelFontSize);
        role.Position = CreatorRolePosition;
        role.Modulate = Muted;
        _name = Text(_top, "New character", DefaultTextFontSize);
        _name.Position = CreatorNamePosition;
        _name.Size = CreatorNameSize;
        _name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        IconButton(
            _top,
            "New",
            "new",
            HeaderToolBounds,
            () => Guard(
                OpenNew));
        IconButton(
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
        IconButton(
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
            CreatorCategory.Personality
        })
        {
            string name = category.ToString();
            global::Godot.Node computedParent = _nav;
            string computedLabel = name;
            string computedIcon = name;
            float computedY4 = NavigationStartY + NavigationStep * row++;
            global::Godot.Rect2 computedBounds = new(
                NavigationButtonX,
                computedY4,
                NavigationButtonWidth,
                NavigationButtonHeight);
            var button = IconButton(
                computedParent,
                computedLabel,
                computedIcon,
                computedBounds,
                () => SelectCategory(category));
            button.Alignment = HorizontalAlignment.Center;
            button.AddThemeFontSizeOverride("font_size", NavigationFontSize);
            button.AddThemeConstantOverride("h_separation", NavigationIconSeparation);
            _categories[category] = button;
        }
        _undo = ToolbarButton(
            _nav,
            "",
            "undo",
            HistoryToolBounds,
            Undo);
        _redo = ToolbarButton(
            _nav,
            "",
            "redo",
            HistoryToolBounds,
            Redo);
        _undo.AccessibilityName = "Undo";
        _redo.AccessibilityName = "Redo";
        _voicePreview = new AudioStreamPlayer
        {
            Name = "CreatorVoicePreview"
        };
        AddChild(_voicePreview);
        _heading = Text(_right, "Identity", ChromeHeadingFontSize);
        _heading.Position = CreatorHeadingPosition;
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
        var previewLabel = Text(_bottom, "Clothing", ChromeLabelFontSize);
        previewLabel.Position = ClothingLabelPosition;
        previewLabel.Modulate = Muted;
        _clothingStatePicker = new OptionButton
        {
            Position = ClothingPickerPosition,
            Size = ClothingPickerSize,
            FitToLongestItem = false,
            AccessibilityName = "Preview clothing state"
        };
        _bottom.AddChild(_clothingStatePicker);
        _clothingStatePicker.ItemSelected += index =>
        {
            int selectedIndex = (int)index;
            _clothingState = _clothingStatePicker.GetItemId(selectedIndex);
            QueuePreview();
        };
        var physics = new CheckButton
        {
            Text = "Physics",
            ButtonPressed = true,
            Position = PhysicsTogglePosition,
            Size = PhysicsToggleSize
        };
        _bottom.AddChild(physics);
        physics.Toggled += enabled =>
        {
            _previewPhysics = enabled;
            _preview.SetEditorPhysics(enabled);
        };
        var help = Text(_bottom, "Drag to rotate   /   Scroll to zoom", ChromeLabelFontSize);
        help.Position = CreatorHelpPosition;
        help.Modulate = Muted;
        _status = Text(_bottom, "", ChromeLabelFontSize);
        _status.Position = CreatorStatusPosition;
        _status.Size = CreatorStatusSize;
        _status.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _status.Modulate = Muted;
    }

    private void Layout()
    {
        if (_top is null)
        {
            return;
        }

        float w = Mathf.Max(MinimumCreatorWidth, Size.X);
        float h = Mathf.Max(MinimumCreatorHeight, Size.Y);
        float viewWidth = w - NavigationWidth - InspectorWidth;
        var top = _top;
        var topBounds = new Rect2(
            0,
            0,
            w,
            HeaderHeight);
        Bounds(top, topBounds);
        global::Godot.Control computedNode = _nav;
        float computedHeight4 = h - HeaderHeight;
        global::Godot.Rect2 computedR = new(
            0,
            HeaderHeight,
            NavigationWidth,
            computedHeight4);
        Bounds(computedNode, computedR);
        global::Godot.Control computedNode2 = _right;
        float computedX4 = w - InspectorWidth;
        float computedHeight5 = h - HeaderHeight;
        global::Godot.Rect2 computedR2 = new(
            computedX4,
            HeaderHeight,
            InspectorWidth,
            computedHeight5);
        Bounds(computedNode2, computedR2);
        float computedWidth = viewWidth;
        float computedHeight = h - HeaderHeight - FooterHeight;
        var view = new Rect2(
            NavigationWidth,
            HeaderHeight,
            computedWidth,
            computedHeight);
        Bounds(_stage, view);
        Bounds(_preview, view);
        global::Godot.Control computedNode3 = _bottom;
        float computedY5 = h - FooterHeight;
        global::Godot.Rect2 computedR3 = new(
            NavigationWidth,
            computedY5,
            viewWidth,
            FooterHeight);
        Bounds(computedNode3, computedR3);
        var cameraTools = _cameraTools;
        float cameraToolsX = NavigationWidth + CameraToolsInset;
        float cameraToolsY = HeaderHeight + CameraToolsInset;
        var cameraToolsBounds = new Rect2(
            cameraToolsX,
            cameraToolsY,
            CameraToolsWidth,
            CameraToolsHeight);
        Bounds(cameraTools, cameraToolsBounds);
        float propertyTop = _category == CreatorCategory.Identity ? IdentityPropertyTop : OtherPropertyTop;
        global::Godot.Control computedNode4 = _propertyScroll;
        float computedY6 = propertyTop;
        float computedHeight6 = h - HeaderHeight - propertyTop - PropertyBottomMargin;
        float propertyWidth = InspectorWidth - PropertyHorizontalMargins;
        global::Godot.Rect2 computedR4 = new(
            PropertyLeftMargin,
            computedY6,
            propertyWidth,
            computedHeight6);
        Bounds(computedNode4, computedR4);
        var undo = _undo;
        float undoY = h - HeaderHeight - UndoBottomOffset;
        undo.Position = new(HistoryButtonX, undoY);
        var redo = _redo;
        float redoY = h - HeaderHeight - RedoBottomOffset;
        redo.Position = new(HistoryButtonX, redoY);
        float x = w - HeaderToolsRightInset;
        foreach (var button in _top.GetChildren().OfType<Button>())
        {
            button.Position = new(x, HeaderToolsTop);
            x += button.Size.X + HeaderToolsGap;
        }
        global::CharacterPreview receiverPreview = _preview;
        int computedX5 = (int)view.Size.X;
        int computedY7 = (int)view.Size.Y;
        global::Godot.Vector2I computedLogicalSize = new(computedX5, computedY7);
        receiverPreview.ResizeEditorViewport(computedLogicalSize);
        if (_hairScroll is not null && IsInstanceValid(_hairScroll))
        {
            var hairScroll = _hairScroll;
            float availableHeight = h - HairScrollReservedHeight;
            float hairHeight = Mathf.Max(MinimumHairScrollHeight, availableHeight);
            hairScroll.CustomMinimumSize = new(0, hairHeight);
        }
    }

    private void BuildSections()
    {
        _heading.Text = _category.ToString();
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
            CreatorCategory.Clothing => [CreatorSection.Outfit, CreatorSection.Colors],
            CreatorCategory.Personality => [CreatorSection.Character, CreatorSection.Voice, CreatorSection.Traits, CreatorSection.Preferences],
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
                Text = name.ToString(),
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
        global::Godot.MarginContainer receiverPropertyMargin = _propertyMargin;
        global::Godot.StringName computedName3 = "margin_right";
        int computedConstant = _category == CreatorCategory.Hair && Section == CreatorSection.Style ? 0 : PropertiesRightMargin;
        receiverPropertyMargin.AddThemeConstantOverride(computedName3, computedConstant);
        Layout();

        _propertyScroll.VerticalScrollMode = _category == CreatorCategory.Hair && Section == CreatorSection.Style ? ScrollContainer.ScrollMode.Disabled : ScrollContainer.ScrollMode.Auto;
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
