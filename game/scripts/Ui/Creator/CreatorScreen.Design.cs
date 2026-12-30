using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Ui.Editors;
using Godot;
using EditorInspector = AAReborn.Ui.Editors.EditorInspector;
using OutfitView = AAReborn.Rendering.Characters.HighDetail.CharacterPreview.OutfitView;
using static AAReborn.Ui.Editors.EditorTheme;
using static AAReborn.Ui.Editors.EditorToolbar;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const int TouchRowGap = 9;
    private const int StageGradientDimension = 512;

    private static readonly CreatorSection[] FaceSections =
    [
        CreatorSection.Shape,
        CreatorSection.Eyes,
        CreatorSection.Brows,
        CreatorSection.Details,
        CreatorSection.Sliders
    ];

    private static readonly CreatorSection[] HairSections =
    [
        CreatorSection.Style,
        CreatorSection.Sliders
    ];

    private static readonly CreatorSection[] ClothingSections =
    [
        CreatorSection.Outfit,
        CreatorSection.Colors
    ];

    private static readonly CreatorSection[] PersonalitySections =
    [
        CreatorSection.Character,
        CreatorSection.Traits,
        CreatorSection.Preferences
    ];

    private static readonly CreatorSection[] AauSections =
    [
        CreatorSection.Sliders,
        CreatorSection.FileOverrides,
        CreatorSection.Styles,
        CreatorSection.Modules
    ];

    private static readonly CreatorSection[] IdentitySections = [CreatorSection.Profile];
    private static readonly CreatorSection[] ModelEditSections = [CreatorSection.None];

    private static readonly CreatorSection[] FemaleBodySections =
    [
        CreatorSection.Figure,
        CreatorSection.Chest,
        CreatorSection.Skin,
        CreatorSection.Details,
        CreatorSection.Sliders
    ];

    private static readonly CreatorSection[] MaleBodySections =
    [
        CreatorSection.Figure,
        CreatorSection.Skin,
        CreatorSection.Details,
        CreatorSection.Sliders
    ];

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
                Colors =
                [
                    new Color("b5afb3"),
                    new Color("928f98")
                ]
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
            CustomMinimumSize = new Vector2(StylePickerWidth, EditorControlHeight),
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
        _toggleInspector.Icon = EditorIcons.Get(collapsed ? "eye" : "eye-off");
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

    private static void StyleTab(Button button, bool selected)
    {
        button.ThemeTypeVariation = selected ? AccentButtonTheme : "";
    }
}