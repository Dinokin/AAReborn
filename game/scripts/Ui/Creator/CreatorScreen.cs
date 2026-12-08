using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Creator.Rendering;
using AAReborn.Characters.Rendering;
using AAReborn.Characters.Rendering.HighDetail;

namespace AAReborn.Ui.Creator;

internal enum CreatorCategory
{
    Identity = 0,
    Face = 1,
    Hair = 2,
    Body = 3,
    Clothing = 4,
    Personality = 5,
    AAU = 6,
    ModelEdits = 7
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
    Traits = 14,
    Preferences = 15,
    Meshes = 16,
    FileOverrides = 17,
    Sliders = 18,
    Styles = 19,
    Modules = 20,
    Accessories = 21
}

public partial class CreatorScreen : Control
{
    private const float ReferenceUiHeight = 1080f;
    private const float CompactScaleWeight = 0.5f;
    private const int PreviewSkirtPart = 4;
    private const int PreviewUnderwearPart = 6;
    private const int DefaultTextFontSize = 12;
    private const int ThumbnailCaptionFontSize = 11;
    internal const int TitleFontSize = 15;
    private const int PanelCornerRadius = 6;
    internal const int PanelHorizontalMargin = 8;
    private const int PanelVerticalMargin = 4;
    private const int PanelBorderWidth = 1;
    private static readonly Vector2I UnsavedDialogSize = new(300, 90);
    private static readonly Vector2I CreatorErrorDialogSize = new(400, 0);
    private const double PreviewRefreshDelaySeconds = 0.08;
    internal event Action? Closed;
    private readonly CreatorHistory _history = new();
    private CreatorDocument Document
    {
        get
        {
            return _history.Document;
        }
    }

    private CharacterPreview _preview = null!;
    private EditorInspector _inspectorPanel = null!;
    private VBoxContainer _properties = null!;
    private TextureRect _previewBackdrop = null!;
    private GradientTexture2D _previewBackdropFallback = null!;
    private Label _status = null!;
    private Button _saveButton = null!, _undo = null!, _redo = null!;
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
    private bool _previewOutdoorShoes;
    private bool _renderedOutdoorShoes;
    private CreatorDocument? _renderedDocument;
    private RosterMember? _previewMember;
    private int _hairPartIndex;
    private int _thumbnailGeneration;
    private readonly CreatorThumbnailCache _thumbnailCache = new();
    private bool _catalogThumbnailsPending;
    private CreatorThumbnailWorker? _thumbnailWorker;
    private readonly List<Control> _continuousControls = [];

    internal const string AccentHex = "e7b877";
    internal const string InkHex = "eeece8";
    private static readonly Color Surface = new("242426");
    private static readonly Color ControlFill = new("303033");
    private static readonly Color SubtleBorder = new("454446");
    internal static readonly Color InputFill = new("1b1b1d");
    private static readonly Color ControlBorder = new("585653");
    private static readonly Color SelectionFill = new("584834");
    internal static readonly Color Accent = new(AccentHex);
    internal static readonly Color Ink = new(InkHex);
    private static readonly Color InkOnAccent = new("241d16");
    internal static readonly Color Muted = new("bdbab5");
    private static readonly Color DisabledInk = new("908e8c");
    private static readonly Color Track = new("5d5a57");
    private static readonly Color SectionHeader = new("1a191b");
    private static readonly Color SectionBody = new("212022");

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        BuildChrome();
        BindEditorLayout(this, Layout);
        TreeExiting += ReleaseThumbnailResources;
        TreeExiting += () => CloseCreatorPopover(false);
    }

    internal static void BindEditorLayout(Control screen, Action layout)
    {
        var window = screen.GetWindow();
        float previousScale = window.ContentScaleFactor;
        UpdateUiScale(window);
        screen.Resized += layout;
        window.SizeChanged += ResizeEditor;
        screen.TreeExiting += RestoreWindowScale;
        layout();

        void ResizeEditor()
        {
            UpdateUiScale(window);
            layout();
        }

        void RestoreWindowScale()
        {
            window.SizeChanged -= ResizeEditor;
            screen.Resized -= layout;
            window.ContentScaleFactor = previousScale;
        }
    }

    private static void UpdateUiScale(Window window)
    {
        var windowSize = window.Size;
        var baseSize = window.ContentScaleSize;
        float stretch = Mathf.Min((float)windowSize.X / baseSize.X, (float)windowSize.Y / baseSize.Y);
        if (stretch <= 0f)
            return;

        float compactFactor = Mathf.Max(1f / stretch, baseSize.Y / ReferenceUiHeight);
        float factor = Mathf.Lerp(1f, compactFactor, CompactScaleWeight);
        if (!Mathf.IsEqualApprox(window.ContentScaleFactor, factor))
            window.ContentScaleFactor = factor;
    }

    private void LoadDocument(CreatorDocument document, string? path)
    {
        ResetPhotoSession();
        ClearAccessoryThumbnails();
        ResetModelRuleSelection();
        ResetAccessoryGroups();
        _decalGroups.Clear();
        ResetPropertyScroll();
        _previewMember = null;
        _previewOutdoorShoes = false;
        _outfitGroups.Clear();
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
        QueuePreview();
        if (_photoPanel is not null)
            BuildPhotoPanel();
        else
            BuildProperties();
        RefreshHistory();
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
        _saveButton.SelfModulate = _history.Dirty ? Accent : Colors.White;
        _saveButton.TooltipText = _history.Dirty ? "Save (unsaved changes)" : "Save";
        _undo.Disabled = _saving || (_photoPanel is null ? !_history.CanUndo : _photoStep == 0);
        _redo.Disabled = _saving || (_photoPanel is null ? !_history.CanRedo : _photoStep + 1 >= _photoSteps.Count);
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
        if (_photoChanged && !_photoControlDragging && Input.GetMouseButtonMask() == 0 && !_preview.IsRuleDragging)
            RecordPhotoStep();
        ProcessAccessoryThumbnails();
        if (_preview.PhotoBone is not null || _category == CreatorCategory.ModelEdits || _category == CreatorCategory.Clothing && Section == CreatorSection.Accessories)
            _preview.UpdateRuleGizmo();
        if (_catalogThumbnailsPending)
        {
            _catalogThumbnailsPending = false;
            QueueVisibleCatalogThumbnails();
        }

        for (int thumbnail = 0; thumbnail < MaximumThumbnailUploadsPerFrame; thumbnail++)
        {
            if (!ReadCatalogThumbnail())
            {
                break;
            }
        }

        if (_refreshDelay < 0 || _preview.IsRuleDragging)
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
            if (_outfitVisibilityNeedsSync)
            {
                int count = (Document.Appearance?.OutfitsFor((WardrobeSlot)_useCase).Length ?? 0) + 1;
                for (int index = 0; index < count; index++)
                    _preview.SetOutfitPreviewVisible(index, index >= _outfitGroups.Count || _outfitGroups[index].ShowInPreview);
                _outfitVisibilityNeedsSync = false;
            }

            return;
        }

        if (!reset && _geometrySliderDragging)
        {
            _refreshDelay = PreviewRefreshDelaySeconds;

            return;
        }
        RefreshClothingStates();
        if (reset || _renderedDocument?.Gender != Document.Gender)
        {
            _previewBackdrop.Texture = Assets.Instance.Texture("jg2e06_00_00", $"e_back_{Document.Gender:00}.bmp") ?? _previewBackdropFallback;
            ApplyPreviewBackdrop(_photoPanel is not null);
        }
        _previewMember = Document.ToMember();
        DisplayCreatorMember(_previewMember, reset);
        _bindModelRuleTools?.Invoke();
        RefreshPreviewPoseControls();
        _meshRegions.Clear();
        _campusMeshDefaults = null;
        _detailedMeshParts = null;
        _renderedOutdoorShoes = _previewOutdoorShoes;
        _outfitVisibilityNeedsSync = false;
        _renderedDocument = Document.Clone();
        _renderedUseCase = _useCase;
        _renderedClothingState = _clothingState;
        if (_category == CreatorCategory.Clothing && Section == CreatorSection.Meshes)
            RebuildPreviewMeshList();
        if (reset && _headView)
        {
            _preview.FrameHead();
        }
        else if (reset)
        {
            _preview.FrameCreator();
        }
    }

    private void DisplayCreatorMember(RosterMember member, bool reset)
    {
        var appearance = VisibleSkinDecals(member.Appearance);
        if (!ReferenceEquals(appearance, member.Appearance))
            member = member with { Appearance = appearance };
        _preview.Display(member, _useCase, reset, outdoorShoes: _previewOutdoorShoes, previewOutfit: CharacterModel.EncounterOutfit.ForPreview((ClothingPreviewState)_clothingState));
        for (int index = 0; index < _outfitGroups.Count; index++)
            if (!_outfitGroups[index].ShowInPreview)
                _preview.SetOutfitPreviewVisible(index, false);
    }

    private void RebuildPreviewMeshList(bool sourcesChanged = true)
    {
        _detailedMeshParts = null;
        if (sourcesChanged)
        {
            _campusMeshDefaults = null;
            _meshRegions.Clear();
        }

        int scroll = _propertyScroll.ScrollVertical;
        RefreshClothingOptions();
        _propertyScroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, scroll);
    }

    private bool TryRefreshPreview()
    {
        if (_renderedDocument is not { } previous || _previewMember is null || !_preview.PreviewAvailable ||
            _renderedClothingState != _clothingState || _renderedOutdoorShoes != _previewOutdoorShoes)
            return false;

        var outfitChange = Document.CompareOutfitSources(previous, (WardrobeSlot)_useCase, (WardrobeSlot)_renderedUseCase);
        if (outfitChange == CreatorDocument.OutfitSourceChange.Rebuild || Document.PreviewChangesFrom(previous) is not { } changes)
            return false;

        var previousOutfit = previous.Wardrobe[_renderedUseCase];
        var currentOutfit = Document.Wardrobe[_useCase];
        if (currentOutfit.Style != previousOutfit.Style || currentOutfit.OnePieceFlag != previousOutfit.OnePieceFlag ||
            currentOutfit.UnderwearFlag != previousOutfit.UnderwearFlag || currentOutfit.SkirtFlag != previousOutfit.SkirtFlag)
            return false;

        bool useCaseChanged = _renderedUseCase != _useCase;
        Document.Wardrobe.CopyTo(_previewMember.Wardrobe!, 0);
        if (useCaseChanged && !_preview.TryChangeUseCase(_useCase))
        {
            return false;
        }
        if (!ReferenceEquals(previous.EditedAauSliders, Document.EditedAauSliders) && Document.AauSliderValues() is { } sliders)
            _preview.UpdateAauSliders(sliders);
        if (previous.EditedHairHighlight != Document.EditedHairHighlight)
        {
            _preview.UpdateHairHighlight?.Invoke(Document.EditedHairHighlight);
            _previewMember = _previewMember with { EditedHairHighlight = Document.EditedHairHighlight };
        }

        bool appearanceChanged = previous.Appearance != Document.Appearance;
        if (Document.Accessories != previous.Accessories)
            _preview.SetAccessories(Document.Accessories);
        if (appearanceChanged)
            RefreshPreviewAppearance();
        bool campusDetailChanged = changes.Palette && (previous.EditedTan != Document.EditedTan || previous.Get("tanType") != Document.Get("tanType") || previous.Get("tanOpacity") != Document.Get("tanOpacity"));
        if (changes.Palette || changes.Shape || changes.EyeTextures)
        {
            var update = Document.PreparePreviewUpdate(changes);
            _preview.ApplyCreatorPreviewChanges(update);
            if (campusDetailChanged)
                _previewMember = _previewMember with { NativeCard = update.Member.NativeCard, EditedTan = update.Member.EditedTan };
        }

        if (useCaseChanged)
        {
            _renderedUseCase = _useCase;
            _renderedDocument = Document.Clone();
            if (_category == CreatorCategory.Clothing && Section == CreatorSection.Meshes)
            {
                RebuildPreviewMeshList();
            }

            return true;
        }
        for (int part = 0; part < WardrobeOutfit.PaletteColorCount; part++)
        {
            if (previousOutfit.Palette[part] != currentOutfit.Palette[part])
                _preview.OutfitPartChanged(part);
        }

        if (previousOutfit.SkirtPattern != currentOutfit.SkirtPattern)
            _preview.OutfitPartChanged(PreviewSkirtPart);

        if (previousOutfit.UnderwearPattern != currentOutfit.UnderwearPattern)
            _preview.OutfitPartChanged(PreviewUnderwearPart);

        bool legwearChanged = previousOutfit.Socks != currentOutfit.Socks || previousOutfit.IndoorShoes != currentOutfit.IndoorShoes || previousOutfit.OutdoorShoes != currentOutfit.OutdoorShoes;
        if (legwearChanged)
            _preview.ChangeLegwear(_previewOutdoorShoes);

        if (previousOutfit.SkirtLength != currentOutfit.SkirtLength)
        {
            _preview.ChangeSkirtLength();
        }

        _renderedDocument = Document.Clone();
        bool sourcesChanged = outfitChange == CreatorDocument.OutfitSourceChange.Garments || legwearChanged || campusDetailChanged || previousOutfit.SkirtLength != currentOutfit.SkirtLength;
        if (sourcesChanged)
        {
            _campusMeshDefaults = null;
            _detailedMeshParts = null;
        }
        if (_category == CreatorCategory.Clothing && Section == CreatorSection.Meshes)
        {
            if (_meshListPending || sourcesChanged)
                RebuildPreviewMeshList(sourcesChanged);
            else if (appearanceChanged)
                RefreshDetailedMeshRows();
        }

        return true;
    }

    private void RefreshPreviewAppearance()
    {
        _preview.UpdateAppearance(VisibleSkinDecals(Document.Appearance));
        _previewMember = _previewMember! with { Appearance = Document.Appearance };
    }

    private void Guard(Action action)
    {
        if (_history.Document is null || !_history.Dirty)
        {
            action();

            return;
        }
        var sheet = OpenCardSheet("Unsaved character", UnsavedDialogSize, "Keep editing");
        Confirm(sheet, "Discard your unsaved changes?", "Discard changes", action);
    }

    private void ShowError(string message)
    {
        if (_cardSheet is { } open)
        {
            open.ShowError(message);
            return;
        }
        var sheet = OpenCardSheet("Character Creator", CreatorErrorDialogSize, "OK");
        Text(sheet.Content, message).AutowrapMode = TextServer.AutowrapMode.WordSmart;
    }

    public override void _UnhandledKeyInput(InputEvent input)
    {
        if (_saving || _cardSheet is not null)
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
            RequestCreatorBack();
            AcceptEvent();
        }
        else if (_history.Document is not null && key.CtrlPressed && key.Keycode == Key.S)
        {
            Save(false);
            AcceptEvent();
        }
    }

    internal static Label Text(Node parent, string text, int? fontSize = null)
    {
        var label = new Label
        {
            Text = text
        };
        if (fontSize is { } size)
            label.AddThemeFontSizeOverride("font_size", size);
        parent.AddChild(label);

        return label;
    }

    internal static StyleBoxFlat Box(Color color, Color? border = null)
    {
        var style = new StyleBoxFlat
        {
            BgColor = color,
            BorderColor = border ?? ControlBorder,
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
