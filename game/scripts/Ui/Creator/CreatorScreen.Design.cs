using Godot;
using AAReborn.Characters.Rendering.HighDetail;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private static readonly CreatorSection[] FaceSections = [CreatorSection.Shape, CreatorSection.Eyes, CreatorSection.Brows, CreatorSection.Details];
    private static readonly CreatorSection[] HairSections = [CreatorSection.Style];
    private static readonly CreatorSection[] ClothingSections = [CreatorSection.Outfit, CreatorSection.Colors, CreatorSection.Meshes, CreatorSection.Accessories];
    private static readonly CreatorSection[] PersonalitySections = [CreatorSection.Character, CreatorSection.Traits, CreatorSection.Preferences];
    private static readonly CreatorSection[] AauSections = [CreatorSection.Sliders, CreatorSection.FileOverrides, CreatorSection.Styles, CreatorSection.Modules];
    private static readonly CreatorSection[] IdentitySections = [CreatorSection.Profile];
    private static readonly CreatorSection[] ModelEditSections = [CreatorSection.None];
    private static readonly CreatorSection[] FemaleBodySections = [CreatorSection.Figure, CreatorSection.Chest, CreatorSection.Skin, CreatorSection.Details];
    private static readonly CreatorSection[] MaleBodySections = [CreatorSection.Figure, CreatorSection.Skin, CreatorSection.Details];
    private const int StageGradientDimension = 512;
    private const int FloatingInset = 14;
    private const int InspectorWidth = 304;
    private const int InspectorPadding = 12;
    private const int InspectorScrollbarGap = 3;
    private const int CategoryButtonHeight = 32;
    private const int CategorySeparatorTop = InspectorPadding + CategoryButtonHeight + PropertiesSeparation;
    private const int SectionTabsTop = CategorySeparatorTop + PropertiesSeparation * 2;
    private const int SectionTabHeight = 26;
    private const int PropertiesSeparation = 6;
    private const int ToolbarIconSize = 16;
    private const int ToolbarButtonSize = 30;
    private const int ToolbarGap = 3;
    private const int ThumbnailSelectedBorderWidth = 3;
    private const int ThumbnailBorderWidth = 1;
    private const int ThumbnailMargin = 2;
    private const int ThemeFontWeight = 400;
    private const int SliderThemeMargin = 2;
    private const int ScrollbarThemeMargin = 3;
    private static readonly Vector2 StageGradientStart = new(.5f, .38f);
    private static readonly Vector2I CreatorRenderSize = new(880, 620);
    private static readonly Vector2I ThumbnailRenderSize = new(160, 160);
    private HBoxContainer _sectionTabs = null!;
    private ScrollContainer _propertyScroll = null!;
    private MarginContainer _propertyMargin = null!;
    private readonly Dictionary<CreatorCategory, CreatorSection> _sections = [];
    private CreatorSection Section
    {
        get
        {
            return _sections.GetValueOrDefault(_category);
        }
    }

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
        _previewBackdropFallback = new GradientTexture2D
        {
            Gradient = new Gradient
            {
                Colors = [new Color("b5afb3"), new Color("928f98")]
            },
            Width = StageGradientDimension,
            Height = StageGradientDimension,
            Fill = GradientTexture2D.FillEnum.Radial,
            FillFrom = StageGradientStart,
            FillTo = new(1, 1)
        };
        _previewBackdrop = new TextureRect
        {
            MouseFilter = MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            Texture = _previewBackdropFallback
        };
        AddChild(_previewBackdrop);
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
        AddChild(_preview);
        _preview.SkinDecalEdited += PlaceSkinDecal;
        _preview.SkinDecalDragEnded += EndContinuousEdit;
        _previewBackdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var filePanel = new PanelContainer { Position = new(FloatingInset, FloatingInset) };
        AddChild(filePanel);
        var files = ToolbarRow(filePanel);
        var backButton = ToolbarAction(files, "Back to Title", "back", BackToTitle);
        var newButton = ToolbarAction(files, "New", "new", NewCard);
        var loadButton = ToolbarAction(files, "Load Card", "load", LoadCard);
        _saveButton = ToolbarAction(files, "Save", "save", () => Save(false));
        ToolbarAction(files, "Save as New", "copy", () => Save(true));
        _photoButton = ToolbarAction(files, "Photo mode", "photo", TogglePhotoMode);
        _photoButton.ToggleMode = true;
        _undo = ToolbarAction(files, "Undo", "undo", Undo);
        _redo = ToolbarAction(files, "Redo", "redo", Redo);

        _inspectorPanel = new Panel { Name = "CreatorInspector", Visible = false };
        AddChild(_inspectorPanel);
        var categories = ToolbarRow(_inspectorPanel);
        categories.Position = new(InspectorPadding, InspectorPadding);
        categories.Size = new(InspectorWidth - InspectorPadding * 2, CategoryButtonHeight);
        foreach (var category in Enum.GetValues<CreatorCategory>())
        {
            string name = category.ToString();
            var button = ToolbarAction(categories, category == CreatorCategory.ModelEdits ? "Model edits" : name, name, () => SelectCategory(category));
            button.Flat = false;
            button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _categories.Add(category, button);
        }
        _inspectorPanel.AddChild(new HSeparator
        {
            Position = new(InspectorPadding, CategorySeparatorTop),
            Size = new(InspectorWidth - InspectorPadding * 2, PropertiesSeparation)
        });
        _voicePreview = new AudioStreamPlayer
        {
            Name = "CreatorVoicePreview"
        };
        AddChild(_voicePreview);
        _sectionTabs = new HBoxContainer
        {
            Position = new(InspectorPadding, SectionTabsTop),
            Size = new(InspectorWidth - InspectorPadding * 2, SectionTabHeight)
        };
        _sectionTabs.AddThemeConstantOverride("separation", PropertiesSeparation);
        _inspectorPanel.AddChild(_sectionTabs);
        _propertyScroll = new ScrollContainer
        {
            Name = "PropertiesScroll",
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        _propertyScroll.AddThemeConstantOverride("scrollbar_h_separation", InspectorScrollbarGap);
        _inspectorPanel.AddChild(_propertyScroll);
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
        _propertyScroll.AddChild(_propertyMargin);
        _propertyMargin.AddChild(_properties);
        _propertyMargin.MinimumSizeChanged += FitInspector;
        var previewTools = new VBoxContainer
        {
            MouseFilter = MouseFilterEnum.Ignore,
            GrowVertical = GrowDirection.Begin
        };
        AddChild(previewTools);
        previewTools.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomLeft);
        previewTools.OffsetLeft = FloatingInset;
        previewTools.OffsetTop = -FloatingInset;
        previewTools.OffsetBottom = -FloatingInset;
        previewTools.AddThemeConstantOverride("separation", PropertiesSeparation);
        _decalPlacementHint = Text(previewTools, "");
        _decalPlacementHint.Name = "DecalPlacementHint";
        _decalPlacementHint.Visible = false;
        _decalPlacementHint.MouseFilter = MouseFilterEnum.Ignore;
        _decalPlacementHint.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        _decalPlacementHint.AddThemeStyleboxOverride("normal", Chrome());
        _decalPlacementHint.AddThemeColorOverride("font_color", Accent);
        var cameraPanel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
        previewTools.AddChild(cameraPanel);
        var camera = ToolbarRow(cameraPanel);
        camera.AddThemeConstantOverride("separation", PropertiesSeparation);
        _bodyCameraButton = CameraButton("Full body", "Body", FrameBody);
        _faceCameraButton = CameraButton("Face", "Face", FrameFace);
        var views = new ButtonGroup();
        _bodyCameraButton.ToggleMode = true;
        _bodyCameraButton.ButtonGroup = views;
        _bodyCameraButton.ButtonPressed = true;
        _faceCameraButton.ToggleMode = true;
        _faceCameraButton.ButtonGroup = views;

        var previewPanel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
        previewTools.AddChild(previewPanel);
        var footer = ToolbarRow(previewPanel);
        footer.AddThemeConstantOverride("separation", InspectorPadding);
        footer.Name = "CreatorPreviewToolbar";
        BuildPreviewStylePicker(footer);
        _clothingStatePicker = new OptionButton
        {
            CustomMinimumSize = new(StylePickerWidth, CreatorControlHeight),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            FitToLongestItem = false,
            TooltipText = "Preview clothing state",
            AccessibilityName = "Preview clothing state"
        };
        footer.AddChild(_clothingStatePicker);
        _clothingStatePicker.ItemSelected += itemIndex =>
        {
            int selectedIndex = (int)itemIndex;
            _clothingState = _clothingStatePicker.GetItemId(selectedIndex);
            PhotoChanged();
            QueuePreview();
            if (_category == CreatorCategory.Clothing && Section == CreatorSection.Meshes)
            {
                RefreshClothingOptions();
            }
        };
        BuildPreviewMotionControls(footer);
        _status = Text(this, "");
        _status.Visible = false;
        _status.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _status.MouseFilter = MouseFilterEnum.Ignore;
        _status.AddThemeStyleboxOverride("normal", Chrome());
        filePanel.Resized += PositionStatus;
        PositionStatus();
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

        void PositionStatus()
        {
            _status.Position = new(FloatingInset, filePanel.Position.Y + filePanel.Size.Y + PropertiesSeparation);
            _status.Size = new(filePanel.Size.X, _status.GetCombinedMinimumSize().Y);
        }

        void BackToTitle()
        {
            RequestCreatorBack();
        }

        void NewCard()
        {
            Guard(OpenNew);
        }

        void LoadCard()
        {
            Guard(OpenCards);
        }

        void FrameBody()
        {
            _headView = false;
            _preview.FrameCreator();
        }

        Button CameraButton(string label, string icon, Action pressed)
        {
            var button = ToolbarAction(camera, label, icon, pressed);
            button.Text = label;
            button.IconAlignment = HorizontalAlignment.Left;
            button.Flat = false;
            return button;
        }

        void FrameFace()
        {
            _headView = true;
            _preview.FrameHead();
        }

    }

    private void SetStatus(string message)
    {
        _status.Text = message;
        _status.TooltipText = message;
        _status.Visible = _photoPanel is null;
    }

    private void Layout()
    {
        CloseCreatorPopover(false);
        float inspectorLeft = Size.X - InspectorWidth - FloatingInset;
        _inspectorPanel.Position = new(inspectorLeft, FloatingInset);
        _preview.Size = Size;
        _preview.ResizeEditorViewport(InspectorWidth + FloatingInset);
        FitInspector();
        LayoutModuleVariables();
        LayoutPhoto();
    }

    private void FitInspector()
    {
        float propertyTop = _sectionTabs.Visible ? SectionTabsTop + SectionTabHeight + PropertiesSeparation : SectionTabsTop;
        float availableHeight = Mathf.Max(0, Size.Y - FloatingInset * 2 - propertyTop - InspectorPadding);
        float contentHeight = _propertyMargin.GetCombinedMinimumSize().Y;
        float propertyHeight = Mathf.Min(contentHeight, availableHeight);
        float propertyWidth = InspectorWidth - InspectorPadding * 2;
        if (contentHeight > availableHeight)
            propertyWidth += _propertyScroll.GetVScrollBar().GetCombinedMinimumSize().X + InspectorScrollbarGap;
        _propertyScroll.Position = new(InspectorPadding, propertyTop);
        _propertyScroll.Size = new(propertyWidth, propertyHeight);
        _inspectorPanel.Size = new(InspectorWidth, propertyTop + propertyHeight + InspectorPadding);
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
            CreatorCategory.Face => FaceSections,
            CreatorCategory.Hair => HairSections,
            CreatorCategory.Body => Document.Gender == 1 ? FemaleBodySections : MaleBodySections,
            CreatorCategory.Clothing => ClothingSections,
            CreatorCategory.Personality => PersonalitySections,
            CreatorCategory.AAU => AauSections,
            CreatorCategory.Identity => IdentitySections,
            CreatorCategory.ModelEdits => ModelEditSections,
            _ => throw new ArgumentOutOfRangeException(nameof(_category))
        };
        if (!names.Contains(Section))
        {
            _sections[_category] = names[0];
        }

        _inspectorPanel.Visible = _photoPanel is null;
        _sectionTabs.Visible = names.Length > 1;
        foreach (var name in names.Length > 1 ? names : [])
        {
            var button = new Button
            {
                Text = name == CreatorSection.FileOverrides ? "Overrides" : name.ToString(),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = new(0, SectionTabHeight),
                MouseDefaultCursorShape = CursorShape.PointingHand
            };
            StyleTab(button, name == Section);
            _sectionTabs.AddChild(button);
            button.Pressed += () =>
            {
                _sections[_category] = name;
                BuildProperties();
            };
        }
    }

    private static HBoxContainer ToolbarRow(Control parent)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", ToolbarGap);
        parent.AddChild(row);

        return row;
    }

    private static Button ToolbarAction(HBoxContainer row, string label, string icon, Action pressed)
    {
        var button = new Button
        {
            Icon = CreatorIcons.Get(icon),
            CustomMinimumSize = new(ToolbarButtonSize, ToolbarButtonSize),
            AccessibilityName = label,
            TooltipText = label,
            Flat = true,
            IconAlignment = HorizontalAlignment.Center,
            MouseDefaultCursorShape = CursorShape.PointingHand
        };
        button.AddThemeConstantOverride("icon_max_width", ToolbarIconSize);
        row.AddChild(button);
        button.Pressed += pressed.Invoke;

        return button;
    }

    private static void StyleTab(Button button, bool selected)
    {
        button.ThemeTypeVariation = selected ? AccentButtonTheme : "";
    }

    private const string AccentButtonTheme = "CreatorAccentButton";
    private const string ActiveNavigationTheme = "CreatorActiveNavigation";
    private const string InactiveNavigationTheme = "CreatorNavigation";
    private const string ThumbnailTheme = "CreatorThumbnail";
    private const string SelectedThumbnailTheme = "CreatorSelectedThumbnail";

    private static StyleBoxFlat NavigationStyle(bool selected)
    {
        Color background = selected ? SelectionFill : Surface;
        return Box(background, background);
    }

    private static StyleBoxFlat ThumbnailStyle(Color border, int borderWidth)
    {
        var style = Box(Track, border);
        style.SetBorderWidthAll(borderWidth);
        style.ContentMarginLeft = ThumbnailMargin;
        style.ContentMarginRight = ThumbnailMargin;
        style.ContentMarginTop = ThumbnailMargin;
        style.ContentMarginBottom = ThumbnailMargin;

        return style;
    }

    private static StyleBoxFlat Chrome()
    {
        var box = Box(Surface, SubtleBorder);
        box.SetCornerRadiusAll(10);
        box.ContentMarginTop = 6;
        box.ContentMarginBottom = 6;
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
                MultichannelSignedDistanceField = true,
                Fallbacks = OS.HasFeature("android") ? [ThemeDB.GetDefaultTheme().DefaultFont] : []
            },
            DefaultFontSize = DefaultTextFontSize
        };
        StringName panelStyleName = "panel";
        StringName panelControlType = "Panel";
        StyleBox panelStyle = Chrome();
        theme.SetStylebox(panelStyleName, panelControlType, panelStyle);
        theme.SetStylebox("panel", "PanelContainer", panelStyle);
        var menuPanel = Chrome();
        menuPanel.SetContentMarginAll(PanelVerticalMargin);
        theme.SetStylebox("panel", "PopupMenu", menuPanel);
        theme.SetStylebox("hover", "PopupMenu", NavigationStyle(true));
        theme.SetColor("font_color", "PopupMenu", Ink);
        theme.SetColor("font_hover_color", "PopupMenu", Ink);
        theme.SetColor("font_disabled_color", "PopupMenu", Muted);
        theme.SetFontSize("font_size", "PopupMenu", DefaultTextFontSize);
        theme.SetConstant("v_separation", "PopupMenu", PropertiesSeparation);
        theme.SetConstant("item_start_padding", "PopupMenu", PanelVerticalMargin);
        theme.SetConstant("item_end_padding", "PopupMenu", PanelHorizontalMargin);
        theme.SetIcon("radio_checked", "PopupMenu", CreatorIcons.Get("selected"));
        theme.SetIcon("radio_unchecked", "PopupMenu", CreatorIcons.Get("empty"));
        theme.SetIcon("radio_unchecked_disabled", "PopupMenu", CreatorIcons.Get("empty"));
        theme.SetIcon("arrow", "OptionButton", CreatorIcons.Get("dropdown"));
        theme.SetConstant("arrow_margin", "OptionButton", PanelHorizontalMargin);
        var normalButton = Box(ControlFill, SubtleBorder);
        var hoveredButton = Box(ControlFill, ControlBorder);
        var pressedButton = Box(SelectionFill, Accent);
        var disabledButton = Box(SectionBody, SubtleBorder);
        var buttonFocus = Box(Colors.Transparent, Accent);
        theme.SetTypeVariation(AccentButtonTheme, "Button");
        var solidAccent = Box(Accent, Accent);
        var hoveredAccent = Box(Accent, Accent.Lightened(.25f));
        var pressedAccent = Box(Accent, InkOnAccent);
        theme.SetStylebox("normal", AccentButtonTheme, solidAccent);
        theme.SetStylebox("hover", AccentButtonTheme, hoveredAccent);
        theme.SetStylebox("pressed", AccentButtonTheme, pressedAccent);
        theme.SetStylebox("hover_pressed", AccentButtonTheme, pressedAccent);
        theme.SetStylebox("focus", AccentButtonTheme, Box(Colors.Transparent, InkOnAccent));
        foreach (string state in new[] { "font_color", "font_focus_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color" })
            theme.SetColor(state, AccentButtonTheme, InkOnAccent);

        theme.SetTypeVariation(InactiveNavigationTheme, "Button");
        theme.SetStylebox("normal", InactiveNavigationTheme, NavigationStyle(false));
        theme.SetTypeVariation(ActiveNavigationTheme, "Button");
        theme.SetStylebox("normal", ActiveNavigationTheme, NavigationStyle(true));
        theme.SetStylebox("hover", ActiveNavigationTheme, pressedButton);
        theme.SetStylebox("pressed", ActiveNavigationTheme, pressedButton);

        theme.SetTypeVariation(ThumbnailTheme, "Button");
        theme.SetTypeVariation(SelectedThumbnailTheme, ThumbnailTheme);
        theme.SetStylebox("normal", ThumbnailTheme, ThumbnailStyle(Track, ThumbnailBorderWidth));
        var hoveredTile = ThumbnailStyle(Muted, ThumbnailBorderWidth);
        var selectedTile = ThumbnailStyle(Accent, ThumbnailSelectedBorderWidth);
        var tileFocus = ThumbnailStyle(Ink, ThumbnailBorderWidth);
        tileFocus.DrawCenter = false;
        theme.SetStylebox("focus", ThumbnailTheme, tileFocus);
        foreach (string state in new[] { "hover", "pressed", "hover_pressed" })
            theme.SetStylebox(state, ThumbnailTheme, hoveredTile);
        foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed" })
            theme.SetStylebox(state, SelectedThumbnailTheme, selectedTile);

        foreach (string controlType in new[] { "Button", "OptionButton" })
        {
            theme.SetStylebox("normal", controlType, normalButton);
            theme.SetStylebox("hover", controlType, hoveredButton);
            theme.SetStylebox("pressed", controlType, pressedButton);
            theme.SetStylebox("hover_pressed", controlType, pressedButton);
            theme.SetStylebox("disabled", controlType, disabledButton);
            theme.SetStylebox("focus", controlType, buttonFocus);
            theme.SetColor("font_color", controlType, Ink);
            theme.SetColor("font_hover_color", controlType, Ink);
            theme.SetColor("font_pressed_color", controlType, Ink);
            theme.SetColor("font_hover_pressed_color", controlType, Ink);
            theme.SetColor("font_disabled_color", controlType, DisabledInk);
        }
        foreach (string controlType in new[] { "CheckBox", "CheckButton" })
        {
            var checkboxStyle = new StyleBoxEmpty();
            foreach (string state in new[] { "normal", "hover", "pressed", "hover_pressed", "disabled" })
            {
                theme.SetStylebox(state, controlType, checkboxStyle);
            }
            var focus = Box(Colors.Transparent, Accent);
            focus.ContentMarginLeft = 0;
            focus.ContentMarginRight = 0;
            focus.ContentMarginTop = 0;
            focus.ContentMarginBottom = 0;
            theme.SetStylebox("focus", controlType, focus);
            theme.SetColor("font_color", controlType, Ink);
            theme.SetColor("font_pressed_color", controlType, Ink);
            theme.SetColor("font_disabled_color", controlType, DisabledInk);
            theme.SetColor("font_hover_color", controlType, Ink);
            theme.SetColor("font_hover_pressed_color", controlType, Ink);
        }
        theme.SetColor("font_color", "Label", Ink);
        var input = Box(InputFill, ControlBorder);
        var focusedInput = Box(InputFill, Accent);
        foreach (string controlType in new[] { "LineEdit", "TextEdit" })
        {
            theme.SetStylebox("normal", controlType, input);
            theme.SetStylebox("focus", controlType, focusedInput);
            theme.SetColor("font_color", controlType, Ink);
            theme.SetColor("selection_color", controlType, SelectionFill);
        }

        var track = Box(Track, Track);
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
        StringName sliderGrabberName = "grabber";
        StringName sliderGrabberControlType = "HSlider";
        Texture2D sliderGrabberIcon = CreatorIcons.Get("knob");
        theme.SetIcon(sliderGrabberName, sliderGrabberControlType, sliderGrabberIcon);
        StringName sliderHighlightName = "grabber_highlight";
        StringName sliderHighlightControlType = "HSlider";
        Texture2D sliderHighlightIcon = CreatorIcons.Get("knob");
        theme.SetIcon(sliderHighlightName, sliderHighlightControlType, sliderHighlightIcon);
        var scrollTrack = Box(InputFill, InputFill);
        scrollTrack.ContentMarginLeft = ScrollbarThemeMargin;
        scrollTrack.ContentMarginRight = ScrollbarThemeMargin;
        scrollTrack.SetBorderWidthAll(0);
        var thumb = Box(ControlBorder, ControlBorder);
        thumb.ContentMarginLeft = ScrollbarThemeMargin;
        thumb.ContentMarginRight = ScrollbarThemeMargin;
        thumb.SetBorderWidthAll(0);
        theme.SetStylebox("scroll", "VScrollBar", scrollTrack);
        theme.SetStylebox("grabber", "VScrollBar", thumb);
        StringName scrollbarHighlightName = "grabber_highlight";
        StringName scrollbarHighlightControlType = "VScrollBar";
        StyleBox scrollbarHighlightStyle = Box(Muted);
        theme.SetStylebox(scrollbarHighlightName, scrollbarHighlightControlType, scrollbarHighlightStyle);
        StringName scrollbarPressedName = "grabber_pressed";
        StringName scrollbarPressedControlType = "VScrollBar";
        StyleBox scrollbarPressedStyle = Box(Accent);
        theme.SetStylebox(scrollbarPressedName, scrollbarPressedControlType, scrollbarPressedStyle);

        var defaults = ThemeDB.GetDefaultTheme();
        foreach (string type in new[] { "HSeparator", "VSeparator" })
        {
            var separator = (StyleBoxLine)defaults.GetStylebox("separator", type).Duplicate();
            separator.Color = ControlBorder;
            theme.SetStylebox("separator", type, separator);
            if (type == "HSeparator")
                theme.SetStylebox("separator", "PopupMenu", separator);
        }

        TintPanel("FoldableContainer", "focus", Accent);
        TintPanel("FoldableContainer", "panel", SectionBody);
        TintPanel("FoldableContainer", "title_panel", SectionHeader);
        TintPanel("FoldableContainer", "title_collapsed_panel", SectionHeader);
        TintPanel("FoldableContainer", "title_hover_panel", ControlFill);
        TintPanel("FoldableContainer", "title_collapsed_hover_panel", ControlFill);
        theme.SetColor("font_color", "FoldableContainer", Ink);
        theme.SetColor("collapsed_font_color", "FoldableContainer", Ink);
        foreach (string type in new[] { "Tree", "ItemList" })
        {
            TintPanel(type, "focus", Accent);
            TintPanel(type, "cursor", Accent);
            TintPanel(type, "cursor_unfocused", ControlBorder);
            TintPanel(type, "panel", InputFill);
            TintPanel(type, "selected", SelectionFill);
            TintPanel(type, "selected_focus", SelectionFill);
            TintPanel(type, "hovered_selected", SelectionFill);
            TintPanel(type, "hovered_selected_focus", SelectionFill);
            theme.SetColor("font_color", type, Ink);
        }

        return theme;

        void TintPanel(string controlType, string styleName, Color fillColor)
        {
            var style = (StyleBoxFlat)defaults.GetStylebox(styleName, controlType).Duplicate();
            if (style.DrawCenter)
                style.BgColor = fillColor;
            else
                style.BorderColor = fillColor;
            theme.SetStylebox(styleName, controlType, style);
        }
    }
}
