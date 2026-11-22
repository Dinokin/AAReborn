using Godot;

internal enum CreatorCategory
{
    Identity = 0,
    Face = 1,
    Hair = 2,
    Body = 3,
    Clothing = 4,
    Personality = 5,
    Overrides = 6
}

internal enum CreatorSection
{
    None = 0,
    Profile = 1,
    Shape = 2,
    Eyes = 3,
    Brows = 4,
    Details = 5,
    Style = 6,
    Color = 7,
    Figure = 8,
    Chest = 9,
    Skin = 10,
    Outfit = 11,
    Colors = 12,
    Character = 13,
    Voice = 14,
    Traits = 15,
    Preferences = 16,
    Meshes = 17,
    FileOverrides = 18,
    Styles = 19,
    Sliders = 20,
    Modules = 21
}

public partial class CreatorScreen : Control
{
    private const int PreviewPaletteLength = 0x68a;
    private const int PreviewPaletteOffset = 8;
    private const int PreviewGarmentFlagsOffset = 0x48;
    private const int PreviewShadowOffset = 0x4b;
    private const int PreviewLegwearOffset = 5;
    private const int PreviewIndoorShoesOffset = 6;
    private const int PreviewOutdoorShoesOffset = 7;
    private const int PreviewLegwearCount = 3;
    private const int PreviewSkirtLengthOffset = 4;
    private const int PreviewOutfitPartCount = 10;
    private const int PreviewSkirtPart = 4;
    private const int PreviewShirtPart = 6;
    private const int DefaultTextFontSize = 12;
    private const int PanelCornerRadius = 3;
    private const int PanelHorizontalMargin = 8;
    private const int PanelVerticalMargin = 4;
    private const int PanelBorderWidth = 1;
    private static readonly Vector2I UnsavedDialogSize = new(300, 90);
    private static readonly Vector2I CreatorErrorDialogSize = new(460, 160);
    private const double PreviewRefreshDelaySeconds = 0.08;
    internal event Action? Closed;
    internal int? InitialGender
    {
        get; init;
    }
    private readonly CreatorHistory _history = new();
    private CreatorDocument Document
    {
        get
        {
            return _history.Document;
        }
    }

    private CharacterPreview _preview = null!;
    private Panel _top = null!, _nav = null!, _inspectorPanel = null!, _bottom = null!;
    private VBoxContainer _properties = null!;
    private TextureRect _previewBackdrop = null!;
    private Label _name = null!, _status = null!;
    private Button _undo = null!, _redo = null!;
    private readonly List<BaseButton> _documentButtons = [];
    private readonly Dictionary<CreatorCategory, Button> _categories = [];
    private CreatorCategory _category = CreatorCategory.Identity;
    private string? _savePath;
    private double _refreshDelay = -1;
    private bool _headView;
    private int _useCase;
    private int _clothingState = (int)ClothingPreviewState.Dressed;
    private int _renderedClothingState = (int)ClothingPreviewState.Dressed;
    private bool _geometrySliderDragging;
    private AudioStreamPlayer _voicePreview = null!;
    private OptionButton _clothingStatePicker = null!;
    private int _renderedUseCase;
    private bool _renderedOutdoorShoes;
    private CreatorDocument? _renderedDocument;
    private RosterMember? _previewMember;
    private int _hairPartIndex;
    private string _hairSearch = "";
    private int _thumbnailGeneration;
    private readonly CreatorThumbnailCache _thumbnailCache = new();
    private double _thumbnailDelay = -1;
    private CreatorThumbnailWorker? _thumbnailWorker;
    private readonly List<Control> _continuousControls = [];

    private static readonly Color Surface = new("24272e"), Ink = new("f1f2f5"), Muted = new("a9adb8"), Accent = new("318cf2");

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        BuildChrome();
        Resized += Layout;
        var window = GetWindow();
        window.SizeChanged += Layout;
        TreeExiting += () => window.SizeChanged -= Layout;
        TreeExiting += ReleaseThumbnailResources;
        TreeExiting += () => CloseCreatorPopover(false);
        Layout();
        try
        {
            if (InitialGender is int gender)
            {
                global::CreatorDocument initialDocument = CreatorDocument.New(gender);
                LoadDocument(initialDocument, null);
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            ShowError(error.Message);
        }
    }

    private void LoadDocument(CreatorDocument document, string? path)
    {
        ResetPropertyScroll();
        _history.Load(document);
        _savePath = path;
        foreach (var button in _documentButtons)
        {
            button.Disabled = false;
        }

        _preview.MouseFilter = MouseFilterEnum.Stop;
        BuildProperties();
        RefreshHistory();
        RefreshPreview(true);
    }

    private void SelectCategory(CreatorCategory category)
    {
        _category = category;
        BuildProperties();
    }

    private void ReloadControls()
    {
        BuildProperties();
        RefreshHistory();
        QueuePreview();
    }

    private void Change(Action<CreatorDocument> change, bool rebuild = false)
    {
        _history.Change(
            change);
        RefreshHistory();
        QueuePreview();
        if (rebuild)
        {
            BuildProperties();
        }
    }

    private void RefreshHistory()
    {
        string displayName = $"{Document.Family} {Document.Given}".Trim();
        _name.Text = (displayName.Length == 0 ? "New character" : displayName) + (_history.Dirty ? "  •" : "");
        _undo.Disabled = _saving || !_history.CanUndo;
        _redo.Disabled = _saving || !_history.CanRedo;
    }

    private void QueuePreview()
    {
        if (_refreshDelay < 0)
        {
            _refreshDelay = PreviewRefreshDelaySeconds;
        }
    }

    public override void _Process(double delta)
    {
        for (int thumbnail = 0; thumbnail < MaximumThumbnailUploadsPerFrame; thumbnail++)
        {
            if (!ReadCatalogThumbnail())
            {
                break;
            }
        }

        if (_thumbnailDelay >= 0)
        {
            _thumbnailDelay -= delta;
            if (_thumbnailDelay <= 0)
            {
                _thumbnailDelay = -1;
                QueueVisibleCatalogThumbnails();
            }
        }
        if (_refreshDelay < 0)
        {
            return;
        }

        _refreshDelay -= delta;
        if (_refreshDelay <= 0)
        {
            _refreshDelay = -1;
            RefreshPreview(false);
        }
    }

    private void RefreshPreview(bool reset)
    {
        if (!reset && TryRefreshPreview())
        {
            return;
        }

        if (!reset && _geometrySliderDragging)
        {
            _refreshDelay = PreviewRefreshDelaySeconds;

            return;
        }
        RefreshClothingStates();
        _previewMember = Document.ToMember();
        global::CharacterPreview characterPreview = _preview;
        global::CharacterCard previewCard = new(_previewMember, "", 0);
        int previewUseCase = _useCase;
        bool shouldResetCamera = reset;
        bool showOutdoorShoes = _outdoorShoes;
        global::CharacterModel.EncounterOutfit? previewOutfit = PreviewOutfit();
        characterPreview.Display(
            previewCard,
            previewUseCase,
            shouldResetCamera,
            outdoorShoes: showOutdoorShoes,
            previewOutfit: previewOutfit);
        _renderedDocument = Document.Clone();
        _renderedUseCase = _useCase;
        _renderedOutdoorShoes = _outdoorShoes;
        _renderedClothingState = _clothingState;
        if (_category == CreatorCategory.Clothing && Section == CreatorSection.Meshes)
        {
            int scroll = _propertyScroll.ScrollVertical;
            RefreshClothingOptions();
            _propertyScroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, scroll);
        }
        if (reset && _headView)
        {
            _preview.FrameHead();
        }
        else if (reset)
        {
            _preview.FrameCreator();
        }
    }
    private static readonly string[] PaletteFields = ["skinColor", "hairColor", "glassesColor", "eyebrowColor", "leftEyeColor", "rightEyeColor", "lipColor", "lipOpacity", "pubicShape", "pubicOpacity", "pubicColor", "nippleType", "nippleColor", "nippleOpacity", "tanType", "tanOpacity", "mosaic"];
    private static readonly HashSet<string> ShapeFields = ["headSize", "headLength", "waist", "chestSize", "areolaSize", "chestShape", "chestRoundness", "chestDirection", "chestHeight", "chestSpacing", "chestDepth", "chestSoftness", "eyeWidth", "eyeHeight", "eyePosition", "eyeSpacing", "eyeAngle", "irisWidth", "irisHeight", "irisPosition", "irisShape", "eyebrow", "eyebrowAngle", "glasses", "eyelid", "upperLash", "lowerLash", "mole0", "mole1", "mole2", "mole3", "hair0", "hair1", "hair2", "hair3", "hairFlip0", "hairFlip1", "hairFlip2", "hairFlip3", "hairAdjust0", "hairAdjust1", "hairAdjust2", "hairAdjust3"];
    private static readonly string[] EyeTextureFields = ["eyeTexture", "eyeHighlight"];
    private static readonly HashSet<string> NonVisualFields = ["personality", "sociability", "voicePitch", "fightingStyle", "rainbowCard"];

    private bool TryRefreshPreview()
    {

        if (_renderedDocument is not { } previous || _previewMember is null || !_preview.PreviewAvailable ||
            previous.Gender != Document.Gender || _renderedClothingState != _clothingState ||
            previous.AauStyleIndex != Document.AauStyleIndex ||
            !ReferenceEquals(previous.ImportedCard, Document.ImportedCard))
        {
            return false;
        }

        if (!ReferenceEquals(previous.Appearance?.FileOverrides, Document.Appearance?.FileOverrides))
        {
            return false;
        }

        foreach (var field in CreatorDocument.Fields)
        {
            if (!PaletteFields.Contains(field.Key) && !ShapeFields.Contains(field.Key) && !EyeTextureFields.Contains(field.Key) && !NonVisualFields.Contains(field.Key) && field.Offset < PreviewPaletteLength &&
                previous.Get(field.Key) != Document.Get(field.Key))
            {
                return false;
            }
        }

        int wardrobeRecordOffset = _useCase * WardrobeFile.RecordSize;
        int previousOffset = _renderedUseCase * WardrobeFile.RecordSize;
        for (int within = 0; within < WardrobeFile.RecordSize; within++)
        {
            if (within is >= PreviewPaletteOffset and < PreviewGarmentFlagsOffset || within is >= PreviewShadowOffset or PreviewSkirtLengthOffset or PreviewLegwearOffset or PreviewIndoorShoesOffset or PreviewOutdoorShoesOffset)
            {
                continue;
            }

            if (Document.Wardrobe[wardrobeRecordOffset + within] != previous.Wardrobe[previousOffset + within])
            {
                return false;
            }
        }
        bool useCaseChanged = _renderedUseCase != _useCase;
        Document.Wardrobe.CopyTo(_previewMember.Wardrobe!, 0);
        if (useCaseChanged && !_preview.TryChangeUseCase(_useCase))
        {
            return false;
        }
        if (!ReferenceEquals(previous.EditedAauSliders, Document.EditedAauSliders) && Document.AauSliderValues() is { } sliders)
            _preview.UpdateAauSliders(sliders);
        if (previous.Appearance != Document.Appearance)
        {
            _preview.UpdateAppearance(Document.Appearance);
            RefreshMeshToggles();
        }
        bool paletteChanged = PaletteFields.Any(
            key => previous.Get(key) != Document.Get(key));
        bool shapeChanged = ShapeFields.Any(
            key => previous.Get(key) != Document.Get(key));
        bool eyeTexturesChanged = previous.SelectedEyeEdits != Document.SelectedEyeEdits ||
            EyeTextureFields.Any(key => previous.Get(key) != Document.Get(key));
        if (paletteChanged || shapeChanged || eyeTexturesChanged)
        {
            var updated = Document.ToMember();
            if (eyeTexturesChanged)
                _preview.UpdateEyeTextures(updated);
            var native = updated.NativeCard!;
            int headerLength = RosterCard.PreviewLength(native);
            byte[] nativeCardFields = native.AsSpan(headerLength).ToArray();
            if (paletteChanged)
            {
                _preview.UpdatePalette(nativeCardFields);
            }
            if (shapeChanged)
            {
                _preview.UpdateShape(nativeCardFields);
            }
        }
        if (useCaseChanged)
        {
            if (_renderedOutdoorShoes != _outdoorShoes)
            {
                _preview.ChangeLegwear(_outdoorShoes);
            }
            _renderedUseCase = _useCase;
            _renderedOutdoorShoes = _outdoorShoes;
            _renderedDocument = Document.Clone();
            if (_category == CreatorCategory.Clothing && Section == CreatorSection.Meshes)
            {
                RefreshClothingOptions();
            }

            return true;
        }
        for (int part = 0; part < PreviewOutfitPartCount; part++)
        {
            byte[] previousWardrobe = previous.Wardrobe;
            int previousPartOffset = wardrobeRecordOffset + PreviewPaletteOffset + part * sizeof(uint);
            var previousPart = previousWardrobe.AsSpan(previousPartOffset, sizeof(uint));
            byte[] currentWardrobe = Document.Wardrobe;
            int currentPartOffset = wardrobeRecordOffset + PreviewPaletteOffset + part * sizeof(uint);
            var currentPart = currentWardrobe.AsSpan(currentPartOffset, sizeof(uint));
            if (!previousPart.SequenceEqual(currentPart))
            {
                _preview.OutfitPartChanged(part);
            }
        }

        foreach (bool skirt in new[]
        {
            true,
            false
        })
        {
            var previousRecord = previous.Wardrobe.AsSpan(wardrobeRecordOffset, WardrobeFile.RecordSize);
            var previousPattern = WardrobePatterns.Read(previousRecord, skirt);
            var currentRecord = Document.Wardrobe.AsSpan(wardrobeRecordOffset, WardrobeFile.RecordSize);
            var currentPattern = WardrobePatterns.Read(currentRecord, skirt);
            if (previousPattern != currentPattern)
            {
                global::CharacterPreview patternPreview = _preview;
                int patternPartIndex = skirt ? PreviewSkirtPart : PreviewShirtPart;
                patternPreview.OutfitPartChanged(patternPartIndex);
            }
        }

        bool legwearChanged = _renderedOutdoorShoes != _outdoorShoes;
        if (!legwearChanged)
        {
            byte[] previousWardrobe = previous.Wardrobe;
            int previousLegwearOffset = wardrobeRecordOffset + PreviewLegwearOffset;
            var previousLegwear = previousWardrobe.AsSpan(previousLegwearOffset, PreviewLegwearCount);
            byte[] currentWardrobe = Document.Wardrobe;
            int currentLegwearOffset = wardrobeRecordOffset + PreviewLegwearOffset;
            var currentLegwear = currentWardrobe.AsSpan(currentLegwearOffset, PreviewLegwearCount);
            legwearChanged = !previousLegwear.SequenceEqual(currentLegwear);
        }

        if (legwearChanged)
        {
            _preview.ChangeLegwear(_outdoorShoes);
        }

        _renderedOutdoorShoes = _outdoorShoes;
        if (previous.Wardrobe[wardrobeRecordOffset + PreviewSkirtLengthOffset] != Document.Wardrobe[wardrobeRecordOffset + PreviewSkirtLengthOffset])
        {
            _preview.ChangeSkirtLength();
        }

        _renderedDocument = Document.Clone();

        return true;
    }

    private void Guard(Action action)
    {
        if (_history.Document is null || !_history.Dirty)
        {
            action();

            return;
        }
        var dialog = new ConfirmationDialog
        {
            Title = "Unsaved character",
            Theme = Theme,
            DialogText = "Discard your unsaved changes?",
            OkButtonText = "Discard changes",
            CancelButtonText = "Keep editing"
        };
        AddChild(dialog);
        dialog.Confirmed += () =>
        {
            dialog.QueueFree();
            action();
        };
        dialog.Canceled += dialog.QueueFree;
        ModalDialogInput.PopupCentered(dialog, UnsavedDialogSize);
    }

    private void ShowError(string message, Window? parentDialog = null)
    {
        var dialog = new AcceptDialog
        {
            Title = "Character Creator",
            DialogText = message
        };
        Node parent = parentDialog is { Visible: true } ? parentDialog : this;
        parent.AddChild(dialog);
        dialog.Confirmed += dialog.QueueFree;
        dialog.Canceled += dialog.QueueFree;
        ModalDialogInput.PopupCentered(dialog, CreatorErrorDialogSize);
    }

    public override void _UnhandledKeyInput(InputEvent input)
    {
        if (_saving)
        {
            AcceptEvent();

            return;
        }
        if (input is not InputEventKey { Pressed: true } key)
        {
            return;
        }

        if (_history.Document is not null && !GetChildren().OfType<Window>().Any(
            window => window.Visible) && _preview.HandleViewShortcut(key))
        {
            AcceptEvent();

            return;
        }
        if (key.Echo)
        {
            return;
        }

        if (key.Keycode == Key.Escape)
        {
            Guard(
                () => Closed?.Invoke());
            AcceptEvent();
        }
        else if (_history.Document is not null && key.CtrlPressed && key.Keycode == Key.S)
        {
            Save(false);
            AcceptEvent();
        }
    }

    private Panel PanelAt()
    {
        var panel = new Panel();
        AddChild(panel);

        return panel;
    }

    private static void Bounds(Control control, Rect2 bounds)
    {
        control.Position = bounds.Position;
        control.Size = bounds.Size;
    }

    private static Label Text(Node parent, string text, int fontSize = DefaultTextFontSize)
    {
        var label = new Label
        {
            Text = text
        };
        label.AddThemeFontSizeOverride("font_size", fontSize);
        parent.AddChild(label);

        return label;
    }

    private static Button ButtonAt(
        Node parent,
        string text,
        Rect2 bounds,
        Action pressed)
    {
        var button = new Button
        {
            Text = text,
            MouseDefaultCursorShape = CursorShape.PointingHand
        };
        parent.AddChild(button);
        Bounds(button, bounds);
        button.Pressed += pressed;

        return button;
    }

    private static StyleBoxFlat Box(Color color, Color? border = null)
    {
        var style = new StyleBoxFlat
        {
            BgColor = color,
            BorderColor = border ?? new Color("414956"),
            CornerRadiusTopLeft = PanelCornerRadius,
            CornerRadiusTopRight = PanelCornerRadius,
            CornerRadiusBottomLeft = PanelCornerRadius,
            CornerRadiusBottomRight = PanelCornerRadius,
            ContentMarginLeft = PanelHorizontalMargin,
            ContentMarginRight = PanelHorizontalMargin,
            ContentMarginTop = PanelVerticalMargin,
            ContentMarginBottom = PanelVerticalMargin
        };
        style.SetBorderWidthAll(PanelBorderWidth);

        return style;
    }
}
