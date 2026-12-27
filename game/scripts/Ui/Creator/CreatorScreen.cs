using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Creator;
using AAReborn.Rendering.Creator.Thumbnails;
using AAReborn.Ui.Editors;
using Godot;
using EditorInspector = AAReborn.Ui.Editors.EditorInspector;
using static AAReborn.Ui.Editors.EditorTheme;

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
    private const double PreviewRefreshDelaySeconds = 0.08;

    private static readonly Vector2I UnsavedDialogSize = new(300, 90);
    private static readonly Vector2I CreatorErrorDialogSize = new(400, 0);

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
    private bool _previewOutdoorShoes;
    private VBoxContainer _properties = null!;
    private double _refreshDelay = -1;
    private CreatorDocument? _renderedDocument;
    private CreatorPreviewOutfit _renderedOutfit;
    private Button _saveButton = null!, _undo = null!, _redo = null!;
    private string? _savePath;
    private Label _status = null!;
    private int _thumbnailGeneration;
    private CreatorThumbnailWorker? _thumbnailWorker;
    private int _useCase;
    private AudioStreamPlayer _voicePreview = null!;
    private CreatorPreviewOutfit PreviewOutfit => new(_useCase, (ClothingPreviewState)_clothingState, _previewOutdoorShoes);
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

    private void LoadDocument(CreatorDocument document, string? path)
    {
        ResetPhotoSession();
        ResetModelRuleSelection();
        ResetPropertyScroll();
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

        if (_preview.CreatorEditPending && _refreshDelay < 0 && !_history.Editing)
            _preview.CompleteCreatorEdit();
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

        DisplayCreatorMember(Document, reset);
        _bindModelRuleTools?.Invoke();
        RefreshPreviewPoseControls();
        _renderedDocument = Document.Clone();
        _renderedOutfit = PreviewOutfit;

        if (reset)
            _preview.FrameOutfit(_cameraView);
    }

    private void DisplayCreatorMember(CreatorDocument document, bool reset)
    {
        _preview.DisplayCreator(document, PreviewOutfit, reset);
        UpdatePreviewBackdropVisibility(_photoPanel is not null);
    }

    private bool TryRefreshPreview()
    {
        if (_renderedDocument is null || !_preview.TryRefreshCreator(_renderedDocument, Document, _renderedOutfit, PreviewOutfit))
            return false;

        _renderedOutfit = PreviewOutfit;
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
}