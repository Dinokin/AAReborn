using AAReborn.Characters.Rendering.HighDetail;
using Godot;
using OutfitView = AAReborn.Characters.Rendering.HighDetail.CharacterPreview.OutfitView;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const int TouchRowGap = 9;
    private const int TouchMenuGap = 14;
    private const int TouchToolbarButtonSize = 34;
    private const int StageGradientDimension = 512;
    internal const int FloatingInset = 14;
    internal const int InspectorWidth = 304;
    internal const int InspectorPadding = 12;
    internal const int CategoryButtonHeight = 32;
    internal const int SectionTabHeight = 26;
    internal const int PropertiesSeparation = 6;
    internal const int ToolbarIconSize = 16;
    internal const int ToolbarButtonSize = 30;
    private const int ToolbarGap = 3;
    private const int ThumbnailSelectedBorderWidth = 3;
    private const int ThumbnailBorderWidth = 1;
    private const int ThumbnailMargin = 2;
    private const int ThemeFontWeight = 400;
    private const int SliderThemeMargin = 2;
    private const int ScrollbarThemeMargin = 3;

    private const string AccentButtonTheme = "CreatorAccentButton";
    internal const string ActiveNavigationTheme = "CreatorActiveNavigation";
    internal const string InactiveNavigationTheme = "CreatorNavigation";
    private const string ThumbnailTheme = "CreatorThumbnail";
    private const string SelectedThumbnailTheme = "CreatorSelectedThumbnail";
    private static readonly CreatorSection[] FaceSections = [CreatorSection.Shape, CreatorSection.Eyes, CreatorSection.Brows, CreatorSection.Details, CreatorSection.Sliders];
    private static readonly CreatorSection[] HairSections = [CreatorSection.Style, CreatorSection.Sliders];
    private static readonly CreatorSection[] ClothingSections = [CreatorSection.Outfit, CreatorSection.Colors];
    private static readonly CreatorSection[] PersonalitySections = [CreatorSection.Character, CreatorSection.Traits, CreatorSection.Preferences];
    private static readonly CreatorSection[] AauSections = [CreatorSection.Sliders, CreatorSection.FileOverrides, CreatorSection.Styles, CreatorSection.Modules];
    private static readonly CreatorSection[] IdentitySections = [CreatorSection.Profile];
    private static readonly CreatorSection[] ModelEditSections = [CreatorSection.None];
    private static readonly CreatorSection[] FemaleBodySections = [CreatorSection.Figure, CreatorSection.Chest, CreatorSection.Skin, CreatorSection.Details, CreatorSection.Sliders];
    private static readonly CreatorSection[] MaleBodySections = [CreatorSection.Figure, CreatorSection.Skin, CreatorSection.Details, CreatorSection.Sliders];
    private static readonly Vector2 StageGradientStart = new(.5f, .38f);
    private static readonly Vector2I CreatorRenderSize = new(880, 620);
    private static readonly Vector2I ThumbnailRenderSize = new(160, 160);
    private readonly Dictionary<OutfitView, Button> _cameraButtons = new(5);

    private readonly PanelContainer _cameraPanel = new()
    {
        SizeFlagsHorizontal = SizeFlags.ShrinkBegin
    };

    private readonly PanelContainer _filePanel = new();

    private readonly VBoxContainer _previewTools = new()
    {
        MouseFilter = MouseFilterEnum.Ignore,
        GrowVertical = GrowDirection.Begin
    };

    private readonly Dictionary<CreatorCategory, CreatorSection> _sections = [];
    private UiLayout.ControlInsets _insets;
    private Rect2 _previewArea;
    private Button _toggleInspector = null!;
    internal static int EditorScrollDeadzone => Mobile ? 6 : 0;
    private HBoxContainer _sectionTabs => _inspectorPanel.Tabs;
    private ScrollContainer _propertyScroll => _inspectorPanel.Scroll;
    private CreatorSection Section => _sections.GetValueOrDefault(_category);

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
            FillTo = new Vector2(1, 1)
        };

        _previewBackdrop = new TextureRect
        {
            MouseFilter = MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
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
        _previewBackdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        AddChild(_filePanel);
        HBoxContainer files = ToolbarRow(_filePanel);
        Button backButton = ToolbarAction(files, "Back to Title", "back", BackToTitle);
        Button newButton = ToolbarAction(files, "New", "new", NewCard);
        Button loadButton = ToolbarAction(files, "Load Card", "load", LoadCard);
        _saveButton = ToolbarAction(files, "Save", "save", () => Save(false));
        ToolbarAction(files, "Save as New", "copy_1", () => Save(true));
        _photoButton = ToolbarAction(files, "Photo mode", "photo", TogglePhotoMode);
        _photoButton.ToggleMode = true;
        _undo = ToolbarAction(files, "Undo", "undo", Undo);
        _redo = ToolbarAction(files, "Redo", "redo", Redo);

        _toggleInspector = ToolbarAction(files, "Hide inspector", "eye-off", ToggleInspector);
        _toggleInspector.ToggleMode = true;
        _toggleInspector.Hide();

        _inspectorPanel = new EditorInspector
        {
            Name = "CreatorInspector",
            Visible = false
        };

        AddChild(_inspectorPanel);

        foreach (CreatorCategory category in Enum.GetValues<CreatorCategory>())
        {
            var name = category.ToString();
            Button button = ToolbarAction(_inspectorPanel.Toolbar, category == CreatorCategory.ModelEdits ? "Model edits" : name, name, () => SelectCategory(category));
            button.Flat = false;
            button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _categories.Add(category, button);
        }

        _voicePreview = new AudioStreamPlayer
        {
            Name = "CreatorVoicePreview"
        };

        AddChild(_voicePreview);
        _sectionTabs.Visible = true;
        _propertyScroll.GetVScrollBar().ValueChanged += _ => ScheduleCatalogThumbnails();
        _properties = _inspectorPanel.Properties;

        AddChild(_previewTools);
        _previewTools.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomLeft);
        _previewTools.AddThemeConstantOverride("separation", PropertiesSeparation);

        _previewTools.AddChild(_cameraPanel);
        HBoxContainer camera = ToolbarRow(_cameraPanel);
        camera.AddThemeConstantOverride("separation", PropertiesSeparation);
        var views = new ButtonGroup();
        CameraButton(OutfitView.Full, "Full body");
        CameraButton(OutfitView.Face, "Face");
        CameraButton(OutfitView.Upper, "Upper body");
        CameraButton(OutfitView.Lower, "Lower body");
        CameraButton(OutfitView.Legs, "Legs");

        var previewPanel = new PanelContainer
        {
            SizeFlagsHorizontal = SizeFlags.ShrinkBegin
        };

        _previewTools.AddChild(previewPanel);
        HBoxContainer footer = ToolbarRow(previewPanel);
        footer.AddThemeConstantOverride("separation", InspectorPadding);
        footer.Name = "CreatorPreviewToolbar";
        BuildPreviewStylePicker(footer);

        _clothingStatePicker = new OptionButton
        {
            CustomMinimumSize = new Vector2(StylePickerWidth, CreatorControlHeight),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            FitToLongestItem = false,
            TooltipText = "Preview clothing state",
            AccessibilityName = "Preview clothing state"
        };

        footer.AddChild(_clothingStatePicker);

        _clothingStatePicker.ItemSelected += itemIndex =>
        {
            var selectedIndex = (int)itemIndex;
            _clothingState = _clothingStatePicker.GetItemId(selectedIndex);
            PhotoChanged();
            QueuePreview();
        };

        BuildPreviewMotionControls(footer);
        _status = Text(this, "");
        _status.Visible = false;
        _status.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _status.MouseFilter = MouseFilterEnum.Ignore;
        _status.AddThemeStyleboxOverride("normal", Chrome());
        _filePanel.Resized += Layout;
        _previewTools.Resized += Layout;

        foreach (BaseButton button in FindChildren("*", "BaseButton", true, false).OfType<BaseButton>())
        {
            if (button == newButton || button == loadButton || button == backButton)
                continue;

            _documentButtons.Add(button);
            button.Disabled = true;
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

        void CameraButton(OutfitView view, string label)
        {
            var button = new Button
            {
                Text = label,
                ToggleMode = true,
                ButtonGroup = views,
                ButtonPressed = view == _cameraView,
                CustomMinimumSize = new Vector2(0, Mobile ? TouchToolbarButtonSize : ToolbarButtonSize),
                MouseDefaultCursorShape = CursorShape.PointingHand
            };

            _cameraButtons.Add(view, button);
            camera.AddChild(button);
            button.Pressed += SelectView;

            void SelectView()
            {
                _cameraView = view;
                _preview.FrameOutfit(view);
            }
        }
    }

    private void SetStatus(string message)
    {
        _status.Text = message;
        _status.TooltipText = message;
        _status.Visible = _photoPanel is null;
    }

    private void ToggleInspector()
    {
        CloseModuleVariables();
        Layout();
    }

    private void Layout()
    {
        CloseCreatorPopover(false);
        _insets = UiLayout.GameplayInsets(GetWindow(), FloatingInset);
        _filePanel.Position = new Vector2(_insets.Left, _insets.Top);
        _previewTools.Position = new Vector2(_insets.Left, Size.Y - _insets.Bottom - _previewTools.Size.Y);
        _status.Position = new Vector2(_insets.Left, _filePanel.GetRect().End.Y + PropertiesSeparation);
        _status.Size = new Vector2(_filePanel.Size.X, _status.GetCombinedMinimumSize().Y);

        float safeWidth = Size.X - _insets.Left - _insets.Right;
        bool narrow = safeWidth < InspectorWidth + PopoverGap + _previewTools.Size.X;
        bool showToggle = narrow && _history.Document is not null;

        if (_toggleInspector.Visible != showToggle)
        {
            _toggleInspector.Visible = showToggle;
            _filePanel.ResetSize();
        }

        if (!narrow)
            _toggleInspector.SetPressedNoSignal(false);

        bool collapsed = _toggleInspector.ButtonPressed;
        _toggleInspector.Icon = CreatorIcons.Get(collapsed ? "eye" : "eye-off");
        _toggleInspector.AccessibilityName = _toggleInspector.TooltipText = collapsed ? "Show inspector" : "Hide inspector";
        _inspectorPanel.Visible = !collapsed && _photoPanel is null && _history.Document is not null;

        float top = _filePanel.GetRect().End.Y + PropertiesSeparation;
        float bottom = _previewTools.Position.Y - PropertiesSeparation;
        float split = (top + bottom) / 2;

        _inspectorPanel.Insets = narrow
            ? _insets with
            {
                Top = split,
                Bottom = Size.Y - bottom
            }
            : _insets;

        _inspectorPanel.Fit();

        if (narrow)
        {
            float end = collapsed ? bottom : split - PropertiesSeparation;
            _previewArea = new Rect2(_insets.Left, top, safeWidth, end - top);
        }
        else
        {
            _previewArea = FitPreview(safeWidth - InspectorWidth - FloatingInset, top, bottom);
        }

        _preview.Size = Size;
        LayoutModuleVariables();

        if (_photoPanel is null)
            _preview.ResizeEditorViewport(_previewArea);
        else
            LayoutPhoto();
    }

    private Rect2 FitPreview(float width, float top, float bottom)
    {
        // Only the head and feet need to clear the corner toolbars. Keep room for both arms.
        const float halfFootSpan = 0.13f;
        const float halfPhotoSpan = CharacterPreview.FullBodyAspect / 2;
        float height = Size.Y - _insets.Top - _insets.Bottom;
        float tools = Mathf.Max(_filePanel.Size.X, _previewTools.Size.X);
        float center = Mathf.Max(width / 2, tools + height * (_photoPanel is null ? halfFootSpan : halfPhotoSpan));

        if (center + height * CharacterPreview.FullBodyAspect / 2 <= width)
        {
            float shift = center * 2 - width;

            return new Rect2(_insets.Left + shift, _insets.Top, width - shift, height);
        }

        float footerTop = bottom + _cameraPanel.Size.Y + PropertiesSeparation;

        if (_photoPanel is null && width / 2 - (footerTop - top) * halfFootSpan > _cameraPanel.Size.X)
            bottom = footerTop;

        return new Rect2(_insets.Left, top, width, bottom - top);
    }

    private void BuildSections()
    {
        foreach (Node child in _sectionTabs.GetChildren())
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
            _sections[_category] = names[0];

        _inspectorPanel.Visible = _photoPanel is null && !_toggleInspector.ButtonPressed;
        _sectionTabs.Visible = names.Length > 1;

        foreach (CreatorSection name in names.Length > 1 ? names : [])
        {
            var button = new Button
            {
                Text = name == CreatorSection.FileOverrides ? "Overrides" : name.ToString(),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = new Vector2(0, SectionTabHeight),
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

    internal static HBoxContainer ToolbarRow(Control parent)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", ToolbarGap);
        parent.AddChild(row);

        return row;
    }

    internal static Button ToolbarAction(HBoxContainer row, string label, string icon, Action pressed)
    {
        var button = new Button
        {
            Icon = CreatorIcons.Get(icon),
            CustomMinimumSize = Vector2.One * (Mobile && row.GetParent() is PanelContainer ? TouchToolbarButtonSize : ToolbarButtonSize),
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

    internal static StyleBoxFlat NavigationStyle(bool selected)
    {
        Color background = selected ? SelectionFill : Surface;

        return Box(background, background);
    }

    private static StyleBoxFlat ThumbnailStyle(Color border, int borderWidth)
    {
        StyleBoxFlat style = Box(Track, border);
        style.SetBorderWidthAll(borderWidth);
        style.ContentMarginLeft = ThumbnailMargin;
        style.ContentMarginRight = ThumbnailMargin;
        style.ContentMarginTop = ThumbnailMargin;
        style.ContentMarginBottom = ThumbnailMargin;

        return style;
    }

    private static StyleBoxFlat Chrome()
    {
        StyleBoxFlat box = Box(Surface, SubtleBorder);
        box.SetCornerRadiusAll(10);
        box.ContentMarginTop = 6;
        box.ContentMarginBottom = 6;

        return box;
    }

    internal static Theme MakeTheme()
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
        StyleBoxFlat menuPanel = Chrome();
        menuPanel.SetContentMarginAll(PanelVerticalMargin);
        theme.SetStylebox("panel", "PopupMenu", menuPanel);
        theme.SetStylebox("hover", "PopupMenu", NavigationStyle(true));
        theme.SetColor("font_color", "PopupMenu", Ink);
        theme.SetColor("font_hover_color", "PopupMenu", Ink);
        theme.SetColor("font_disabled_color", "PopupMenu", Muted);
        theme.SetFontSize("font_size", "PopupMenu", DefaultTextFontSize);
        theme.SetConstant("v_separation", "PopupMenu", Mobile ? TouchMenuGap : PropertiesSeparation);
        theme.SetConstant("item_start_padding", "PopupMenu", PanelVerticalMargin);
        theme.SetConstant("item_end_padding", "PopupMenu", PanelHorizontalMargin);
        theme.SetIcon("radio_checked", "PopupMenu", CreatorIcons.Get("selected"));
        theme.SetIcon("radio_unchecked", "PopupMenu", CreatorIcons.Get("empty_1"));
        theme.SetIcon("radio_unchecked_disabled", "PopupMenu", CreatorIcons.Get("empty_1"));
        theme.SetIcon("arrow", "OptionButton", CreatorIcons.Get("dropdown_1"));
        theme.SetConstant("arrow_margin", "OptionButton", PanelHorizontalMargin);
        StyleBoxFlat normalButton = Box(ControlFill, SubtleBorder);
        StyleBoxFlat hoveredButton = Box(ControlFill, ControlBorder);
        StyleBoxFlat pressedButton = Box(SelectionFill, Accent);
        StyleBoxFlat disabledButton = Box(SectionBody, SubtleBorder);
        StyleBoxFlat buttonFocus = Box(Colors.Transparent, Accent);
        theme.SetTypeVariation(AccentButtonTheme, "Button");
        StyleBoxFlat solidAccent = Box(Accent, Accent);
        StyleBoxFlat hoveredAccent = Box(Accent, Accent.Lightened(.25f));
        StyleBoxFlat pressedAccent = Box(Accent, InkOnAccent);
        theme.SetStylebox("normal", AccentButtonTheme, solidAccent);
        theme.SetStylebox("hover", AccentButtonTheme, hoveredAccent);
        theme.SetStylebox("pressed", AccentButtonTheme, pressedAccent);
        theme.SetStylebox("hover_pressed", AccentButtonTheme, pressedAccent);
        theme.SetStylebox("focus", AccentButtonTheme, Box(Colors.Transparent, InkOnAccent));

        foreach (string state in new[]
        {
            "font_color", "font_focus_color", "font_hover_color", "font_pressed_color", "font_hover_pressed_color"
        })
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
        StyleBoxFlat hoveredTile = ThumbnailStyle(Muted, ThumbnailBorderWidth);
        StyleBoxFlat selectedTile = ThumbnailStyle(Accent, ThumbnailSelectedBorderWidth);
        StyleBoxFlat tileFocus = ThumbnailStyle(Ink, ThumbnailBorderWidth);
        tileFocus.DrawCenter = false;
        theme.SetStylebox("focus", ThumbnailTheme, tileFocus);

        foreach (string state in new[]
        {
            "hover", "pressed", "hover_pressed"
        })
            theme.SetStylebox(state, ThumbnailTheme, hoveredTile);

        foreach (string state in new[]
        {
            "normal", "hover", "pressed", "hover_pressed"
        })
            theme.SetStylebox(state, SelectedThumbnailTheme, selectedTile);

        foreach (string controlType in new[]
        {
            "Button", "OptionButton"
        })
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

        foreach (string controlType in new[]
        {
            "CheckBox", "CheckButton"
        })
        {
            var checkboxStyle = new StyleBoxEmpty();

            foreach (string state in new[]
            {
                "normal", "hover", "pressed", "hover_pressed", "disabled"
            })
                theme.SetStylebox(state, controlType, checkboxStyle);

            StyleBoxFlat focus = Box(Colors.Transparent, Accent);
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
        StyleBoxFlat input = Box(InputFill, ControlBorder);
        StyleBoxFlat focusedInput = Box(InputFill, Accent);

        foreach (string controlType in new[]
        {
            "LineEdit", "TextEdit"
        })
        {
            theme.SetStylebox("normal", controlType, input);
            theme.SetStylebox("focus", controlType, focusedInput);
            theme.SetColor("font_color", controlType, Ink);
            theme.SetColor("selection_color", controlType, SelectionFill);
        }

        StyleBoxFlat track = Box(Track, Track);
        track.ContentMarginTop = SliderThemeMargin;
        track.ContentMarginBottom = SliderThemeMargin;
        track.SetBorderWidthAll(0);
        StyleBoxFlat fill = Box(Accent, Accent);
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
        StyleBoxFlat scrollTrack = Box(InputFill, InputFill);
        scrollTrack.ContentMarginLeft = ScrollbarThemeMargin;
        scrollTrack.ContentMarginRight = ScrollbarThemeMargin;
        scrollTrack.SetBorderWidthAll(0);
        StyleBoxFlat thumb = Box(ControlBorder, ControlBorder);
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

        Theme defaults = ThemeDB.GetDefaultTheme();

        foreach (string type in new[]
        {
            "HSeparator", "VSeparator"
        })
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

        foreach (string type in new[]
        {
            "Tree", "ItemList"
        })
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