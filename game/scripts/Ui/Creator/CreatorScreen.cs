using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Creator.Rendering;
using AAReborn.Characters.Rendering;
using AAReborn.Characters.Rendering.HighDetail;
using Godot;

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
    Figure = 8,
    Chest = 9,
    Skin = 10,
    Outfit = 11,
    Colors = 12,
    Character = 13,
    Traits = 14,
    Preferences = 15,
    FileOverrides = 17,
    Sliders = 18,
    Styles = 19,
    Modules = 20
}

public partial class CreatorScreen : Control
{
    private const float MobileReferenceDpi = 280;
    private const float StackedEditorHeight = 1000;
    private const float MinimumPortraitWidth = 520;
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
    private const double PreviewRefreshDelaySeconds = 0.08;

    internal const string AccentHex = "e7b877";
    internal const string InkHex = "eeece8";
    internal static readonly bool Mobile = OS.HasFeature("mobile");
    private static readonly float MinimumEditorHeight = Mobile ? 640 : 500;
    private static readonly float MinimumLandscapeWidth = Mobile ? 1080 : 840;
    private static readonly Vector2I UnsavedDialogSize = new(300, 90);
    private static readonly Vector2I CreatorErrorDialogSize = new(400, 0);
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

    private readonly ShaderMaterial _bedroomBlur = new()
    {
        Shader = GD.Load<Shader>("res://game/shaders/ui/editor_bedroom.gdshader")
    };

    private readonly Dictionary<CreatorCategory, Button> _categories = [];
    private readonly HashSet<Control> _continuousControls = [];
    private readonly List<BaseButton> _documentButtons = [];
    private readonly CreatorHistory _history = new();
    private readonly CreatorThumbnailCache _thumbnailCache = new();
    private CharacterPreview.OutfitView _cameraView;
    private bool _catalogThumbnailsPending;
    private CreatorCategory _category = CreatorCategory.Identity;
    private int _clothingState = (int)ClothingPreviewState.Dressed;
    private OptionButton _clothingStatePicker = null!;
    private bool _geometrySliderDragging;
    private int _hairPartIndex;
    private EditorInspector _inspectorPanel = null!;
    private CharacterPreview _preview = null!;
    private TextureRect _previewBackdrop = null!;
    private GradientTexture2D _previewBackdropFallback = null!;
    private bool _previewEditPending;
    private RosterMember? _previewMember;
    private bool _previewOutdoorShoes;
    private VBoxContainer _properties = null!;
    private double _refreshDelay = -1;
    private int _renderedClothingState = (int)ClothingPreviewState.Dressed;
    private CreatorDocument? _renderedDocument;
    private bool _renderedOutdoorShoes;
    private int _renderedUseCase;
    private Button _saveButton = null!, _undo = null!, _redo = null!;
    private string? _savePath;
    private Label _status = null!;
    private int _thumbnailGeneration;
    private CreatorThumbnailWorker? _thumbnailWorker;
    private int _useCase;
    private AudioStreamPlayer _voicePreview = null!;
    private CreatorDocument Document => _history.Document;
    internal event Action? Closed;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        BuildChrome();
        BindEditorLayout(this, Layout);
        TreeExiting += ReleaseThumbnailResources;
        TreeExiting += () => CloseCreatorPopover(false);
    }

    internal static void BindEditorLayout(Control screen, Action layout, bool desktopScale = false)
    {
        Window window = screen.GetWindow();
        float previousScale = window.ContentScaleFactor;
        Window.ContentScaleModeEnum previousMode = window.ContentScaleMode;

        if (desktopScale)
        {
            window.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
            window.DpiChanged += ResizeEditor;
        }

        UpdateUiScale(window, desktopScale);
        screen.Resized += layout;
        window.SizeChanged += ResizeEditor;
        screen.TreeExiting += RestoreWindowScale;
        layout();

        void ResizeEditor()
        {
            UpdateUiScale(window, desktopScale);
            layout();
        }

        void RestoreWindowScale()
        {
            window.SizeChanged -= ResizeEditor;
            screen.Resized -= layout;

            if (desktopScale)
            {
                window.DpiChanged -= ResizeEditor;
                window.ContentScaleMode = previousMode;
            }

            window.ContentScaleFactor = previousScale;
        }
    }

    private static void UpdateUiScale(Window window, bool desktopScale)
    {
        Vector2I windowSize = window.Size;

        if (windowSize.X <= 0 || windowSize.Y <= 0)
            return;

        float stretch = 1;
        float factor;

        if (desktopScale)
        {
            factor = DisplayServer.ScreenGetScale(window.CurrentScreen);
        }
        else
        {
            Vector2I baseSize = window.ContentScaleSize;
            stretch = Mathf.Min((float)windowSize.X / baseSize.X, (float)windowSize.Y / baseSize.Y);
            float compactFactor = Mathf.Max(1f / stretch, baseSize.Y / ReferenceUiHeight);
            factor = Mathf.Lerp(1f, compactFactor, CompactScaleWeight);

            if (Mobile)
                factor = Mathf.Max(factor, DisplayServer.ScreenGetDpi() / (MobileReferenceDpi * stretch));
        }

        float minimumWidth = Mathf.Clamp(windowSize.Aspect() * StackedEditorHeight, MinimumPortraitWidth, MinimumLandscapeWidth);
        float maximumScale = Mathf.Min(windowSize.X / minimumWidth, windowSize.Y / MinimumEditorHeight);
        factor = Mathf.Min(factor, maximumScale / stretch);

        if (!Mathf.IsEqualApprox(window.ContentScaleFactor, factor))
            window.ContentScaleFactor = factor;
    }

    private void LoadDocument(CreatorDocument document, string? path)
    {
        ResetPhotoSession();
        ResetModelRuleSelection();
        ResetPropertyScroll();
        _previewMember = null;
        _previewOutdoorShoes = false;
        _history.Load(document);
        Layout();
        _savePath = path;

        foreach (BaseButton button in _documentButtons)
            button.Disabled = false;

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
        _history.Change(change);
        RefreshHistory();
        QueuePreview();

        if (rebuild)
            BuildProperties();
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
            _refreshDelay = PreviewRefreshDelaySeconds;
    }

    public override void _Process(double delta)
    {
        if (Mobile)
            KeepInputVisible();

        if (_photoChanged && !_photoControlDragging && Input.GetMouseButtonMask() == 0 && !_preview.IsRuleDragging)
            RecordPhotoStep();

        if (_preview.PhotoBone is not null || _category == CreatorCategory.ModelEdits)
            _preview.UpdateRuleGizmo();

        if (_catalogThumbnailsPending)
        {
            _catalogThumbnailsPending = false;
            QueueVisibleCatalogThumbnails();
        }

        for (var thumbnail = 0; thumbnail < MaximumThumbnailUploadsPerFrame; thumbnail++)
        {
            if (!ReadCatalogThumbnail())
                break;
        }

        if (_refreshDelay >= 0 && !_preview.IsRuleDragging)
        {
            _refreshDelay -= delta;

            if (_refreshDelay <= 0)
            {
                _refreshDelay = -1;
                RefreshPreview(false);
            }
        }

        if (_previewEditPending && _refreshDelay < 0 && !_history.Editing)
        {
            _previewEditPending = false;
            _preview.FinishCreatorEdit?.Invoke();
        }
    }

    private void RefreshPreview(bool reset)
    {
        if (!reset && TryRefreshPreview())
            return;

        if (!reset && _geometrySliderDragging)
        {
            _refreshDelay = PreviewRefreshDelaySeconds;

            return;
        }

        RefreshClothingStates();

        if (reset || _renderedDocument?.Gender != Document.Gender)
        {
            var editorArt = $"e_back_{Document.Gender:00}.bmp";
            Texture2D? bedroom = Assets.Instance.EditorBackdrop(editorArt);
            _previewBackdrop.Texture = bedroom ?? _previewBackdropFallback;
            _previewBackdrop.Material = bedroom is not null && !bedroom.HasMeta(Assets.BundledBackground) && bedroom.ResourceName != editorArt ? _bedroomBlur : null;
            _previewBackdrop.TextureFilter = _previewBackdrop.Material is null ? TextureFilterEnum.ParentNode : TextureFilterEnum.LinearWithMipmaps;
            ApplyPreviewBackdrop(_photoPanel is not null);
        }

        _previewMember = Document.ToMember();
        DisplayCreatorMember(_previewMember, reset);
        _bindModelRuleTools?.Invoke();
        RefreshPreviewPoseControls();
        _renderedOutdoorShoes = _previewOutdoorShoes;
        _renderedDocument = Document.Clone();
        _renderedUseCase = _useCase;
        _renderedClothingState = _clothingState;

        if (reset)
            _preview.FrameOutfit(_cameraView);
    }

    private void DisplayCreatorMember(RosterMember member, bool reset)
    {
        _preview.Display(member, _useCase, reset, _previewOutdoorShoes, previewOutfit: CharacterModel.EncounterOutfit.ForPreview((ClothingPreviewState)_clothingState));
        UpdatePreviewBackdropVisibility(_photoPanel is not null);
    }

    private bool TryRefreshPreview()
    {
        if (_renderedDocument is not { } previous || _previewMember is null || !_preview.PreviewAvailable || _renderedClothingState != _clothingState || _renderedOutdoorShoes != _previewOutdoorShoes)
            return false;

        if (Document.PreviewChangesFrom(previous) is not { } changes)
            return false;

        WardrobeOutfit previousOutfit = previous.Wardrobe[_renderedUseCase];
        WardrobeOutfit currentOutfit = Document.Wardrobe[_useCase];

        if (currentOutfit.Style != previousOutfit.Style || currentOutfit.OnePieceFlag != previousOutfit.OnePieceFlag || currentOutfit.UnderwearFlag != previousOutfit.UnderwearFlag || currentOutfit.SkirtFlag != previousOutfit.SkirtFlag)
            return false;

        bool useCaseChanged = _renderedUseCase != _useCase;
        Document.Wardrobe.CopyTo(_previewMember.Wardrobe!, 0);

        if (useCaseChanged && !_preview.TryChangeUseCase(_useCase))
            return false;

        if (!ReferenceEquals(previous.EditedAauSliders, Document.EditedAauSliders) && Document.AauSliderValues() is { } sliders)
        {
            _preview.UpdateAauSliders(sliders);
            _previewEditPending = true;
        }

        if (previous.EditedHairHighlight != Document.EditedHairHighlight)
        {
            _preview.UpdateHairHighlight?.Invoke(Document.EditedHairHighlight);

            _previewMember = _previewMember with
            {
                EditedHairHighlight = Document.EditedHairHighlight
            };
        }

        bool campusDetailChanged = changes.Palette && (previous.EditedTan != Document.EditedTan || previous.Get("tanType") != Document.Get("tanType") || previous.Get("tanOpacity") != Document.Get("tanOpacity"));

        if (changes.Palette || changes.Shape || changes.EyeTextures)
        {
            CreatorPreviewUpdate update = Document.PreparePreviewUpdate(changes);
            _preview.ApplyCreatorPreviewChanges(update);
            _previewEditPending |= changes.Shape;

            if (campusDetailChanged)
                _previewMember = _previewMember with
                {
                    NativeCard = update.Member.NativeCard,
                    EditedTan = update.Member.EditedTan
                };
        }

        if (useCaseChanged)
        {
            _renderedUseCase = _useCase;
            _renderedDocument = Document.Clone();

            return true;
        }

        for (var part = 0; part < WardrobeOutfit.PaletteColorCount; part++)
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
            _preview.ChangeSkirtLength();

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

        CardSheet sheet = OpenCardSheet("Unsaved character", UnsavedDialogSize, "Keep editing");
        Confirm(sheet, "Discard your unsaved changes?", "Discard changes", action);
    }

    private void ShowError(string message)
    {
        if (_cardSheet is { } open)
        {
            open.ShowError(message);

            return;
        }

        CardSheet sheet = OpenCardSheet("Character Creator", CreatorErrorDialogSize, "OK");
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
            return;

        if (_history.Document is not null && !GetChildren().OfType<Window>().Any(window => window.Visible) && _preview.HandleViewShortcut(key))
        {
            AcceptEvent();

            return;
        }

        if (key.Echo)
            return;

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