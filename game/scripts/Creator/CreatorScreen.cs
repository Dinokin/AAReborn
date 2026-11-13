using Godot;

public partial class CreatorScreen : Control
{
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
    private CharacterPreview _thumbnailPreview = null!;
    private Panel _top = null!, _nav = null!, _right = null!, _bottom = null!;
    private VBoxContainer _properties = null!;
    private TextureRect _stage = null!;
    private Label _name = null!, _status = null!;
    private Button _undo = null!, _redo = null!;
    private readonly Dictionary<string, Button> _categories = [];
    private string _category = "Identity";
    private string? _savePath;
    private double _refreshDelay = -1;
    private bool _headView;
    private int _useCase;
    private int _clothingState = 1, _renderedClothingState = 1;
    private bool _geometrySliderDragging;
    private AudioStreamPlayer _voicePreview = null!;
    private OptionButton _clothingStatePicker = null!;
    private int _renderedUseCase;
    private bool _renderedOutdoorShoes;
    private CreatorDocument? _renderedDocument;
    private RosterMember? _previewMember;
    private int _hairKind;
    private string _hairSearch = "";
    private int _thumbnailGeneration;
    private ScrollContainer? _hairScroll;
    private readonly List<(Button Button, CreatorCatalog.Hair Hair, int Kind)> _hairButtons = [];
    private readonly CreatorThumbnailCache _thumbnailCache = new();
    private double _thumbnailDelay = -1;
    private bool _thumbnailBusy;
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
        Layout();
        try
        {
            if (InitialGender is int gender)
            {
                LoadDocument(CreatorDocument.New(gender), null);
            }
            else
            {
                OpenNew();
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException) { ShowError(error.Message); }
    }

    private void LoadDocument(CreatorDocument document, string? path)
    {
        ResetPropertyScroll();
        _history.Load(document);
        _savePath = path;
        BuildProperties();
        RefreshHistory();
        RefreshPreview(true);
    }

    private void SelectCategory(string category)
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
        _history.Change(change);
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
            _refreshDelay = 0.08;
        }
    }

    public override void _Process(double delta)
    {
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
        if (!reset && TryRefreshMaterials())
        {
            return;
        }

        if (!reset && _geometrySliderDragging)
        {
            _refreshDelay = .08;

            return;
        }
        RefreshClothingStates();
        _previewMember = Document.ToMember();
        _preview.Display(
            new(_previewMember, "", 0),
            _useCase,
            reset,
            outdoorShoes: _outdoorShoes,
            previewOutfit: PreviewOutfit());
        _preview.SetEditorPhysics(_previewPhysics);
        _renderedDocument = Document.Clone();
        _renderedUseCase = _useCase;
        _renderedOutdoorShoes = _outdoorShoes;
        _renderedClothingState = _clothingState;
        if (_headView)
        {
            _preview.FrameHead();
        }
        else if (reset)
        {
            _preview.FrameCreator();
        }
    }
    private static readonly string[] PaletteFields = ["skinColor", "hairColor", "glassesColor", "eyebrowColor", "leftEyeColor", "rightEyeColor", "lipColor", "lipOpacity", "pubicShape", "pubicOpacity", "pubicColor", "nippleType", "nippleColor", "nippleOpacity"];
    private static readonly HashSet<string> ShapeFields = ["headSize", "headLength", "waist", "chestSize", "areolaSize", "chestShape", "chestRoundness", "chestDirection", "chestHeight", "chestSpacing", "chestDepth", "chestSoftness", "eyeWidth", "eyeHeight", "eyePosition", "eyeSpacing", "eyeAngle", "irisWidth", "irisHeight", "irisPosition", "eyebrowAngle", "hairAdjust0", "hairAdjust1", "hairAdjust2", "hairAdjust3"];
    private static readonly HashSet<string> NonVisualFields = ["personality", "sociability", "voicePitch", "fightingStyle", "rainbowCard"];

    private bool TryRefreshMaterials()
    {
        if (_renderedDocument is not { } previous || _previewMember is null || !_preview.PreviewAvailable ||
            previous.Gender != Document.Gender || _renderedUseCase != _useCase || _renderedClothingState != _clothingState ||
            !ReferenceEquals(previous.ImportedCard, Document.ImportedCard))
        {
            return false;
        }

        foreach (var field in CreatorDocument.Fields)
        {
            if (!PaletteFields.Contains(field.Key) && !ShapeFields.Contains(field.Key) && !NonVisualFields.Contains(field.Key) && field.Offset < 0x68a &&
                previous.Get(field.Key) != Document.Get(field.Key))
            {
                return false;
            }
        }

        for (int i = 0; i < Document.Wardrobe.Length; i++)
        {
            int within = i % WardrobeFile.RecordSize;
            if (within is >= 8 and < 0x48 || within is >= 0x4b or 4 or 5 or 6 or 7)
            {
                continue;
            }

            if (Document.Wardrobe[i] != previous.Wardrobe[i])
            {
                return false;
            }
        }
        var palette = new byte[0x68a];
        foreach (string key in PaletteFields)
        {
            var field = CreatorDocument.Fields.First(
                f => f.Key == key);
            if (field.Width == 4)
            {
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(palette.AsSpan(field.Offset), Document.Get(key));
            }
            else
            {
                palette[field.Offset] = (byte)Document.Get(key);
            }
        }
        if (PaletteFields.Any(
            key => previous.Get(key) != Document.Get(key)))
        {
            _preview.UpdatePalette(palette);
        }

        if (ShapeFields.Any(
            key => previous.Get(key) != Document.Get(key)))
        {
            var native = Document.ToMember().NativeCard!;
            _preview.UpdateShape(native.AsSpan(RosterCard.PreviewLength(native)).ToArray());
            _preview.SetEditorPhysics(_previewPhysics);
        }
        Document.Wardrobe.CopyTo(_previewMember.Wardrobe!, 0);
        int offset = _useCase * WardrobeFile.RecordSize;
        for (int part = 0; part < 10; part++)
        {
            if (!previous.Wardrobe.AsSpan(offset + 8 + part * 4, 4).SequenceEqual(Document.Wardrobe.AsSpan(offset + 8 + part * 4, 4)))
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
            if (WardrobePatterns.Read(previous.Wardrobe.AsSpan(offset, WardrobeFile.RecordSize), skirt) != WardrobePatterns.Read(Document.Wardrobe.AsSpan(offset, WardrobeFile.RecordSize), skirt))
            {
                _preview.OutfitPartChanged(skirt ? 4 : 6);
            }
        }

        if (_renderedOutdoorShoes != _outdoorShoes || !previous.Wardrobe.AsSpan(offset + 5, 3).SequenceEqual(Document.Wardrobe.AsSpan(offset + 5, 3)))
        {
            _preview.ChangeLegwear(_outdoorShoes);
        }

        _renderedOutdoorShoes = _outdoorShoes;
        if (previous.Wardrobe[offset + 4] != Document.Wardrobe[offset + 4])
        {
            _preview.ChangeSkirtLength();
        }

        _renderedDocument = Document.Clone();

        return true;
    }

    private void Guard(Action action)
    {
        if (!_history.Dirty)
        {
            action();

            return;
        }
        var dialog = new ConfirmationDialog
        {
            Title = "Unsaved character",
            DialogText = "Discard your unsaved changes?",
            OkButtonText = "Discard changes",
            CancelButtonText = "Keep editing"
        };
        AddChild(dialog);
        dialog.Confirmed += () => { dialog.QueueFree(); action(); };
        dialog.Canceled += dialog.QueueFree;
        dialog.PopupCentered(new(400, 140));
    }

    private void ShowError(string message)
    {
        var dialog = new AcceptDialog
        {
            Title = "Character Creator",
            DialogText = message
        };
        AddChild(dialog);
        dialog.Confirmed += dialog.QueueFree;
        dialog.Canceled += dialog.QueueFree;
        dialog.PopupCentered(new(460, 160));
    }

    public override void _UnhandledKeyInput(InputEvent input)
    {
        if (_saving)
        {
            AcceptEvent();

            return;
        }
        if (input is not InputEventKey { Pressed: true, Echo: false } key)
        {
            return;
        }

        if (key.Keycode == Key.Escape)
        {
            Guard(
                () => Closed?.Invoke());
            AcceptEvent();
        }
        else if (key.CtrlPressed && key.Keycode == Key.S)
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

    private static void Bounds(Control node, Rect2 r)
    {
        node.Position = r.Position;
        node.Size = r.Size;
    }

    private static Label Text(Node parent, string text, int size = 14)
    {
        var label = new Label
        {
            Text = text
        };
        label.AddThemeFontSizeOverride("font_size", size);
        parent.AddChild(label);

        return label;
    }

    private static Button ButtonAt(
        Node parent,
        string text,
        Rect2 bounds,
        Action action)
    {
        var button = new Button
        {
            Text = text,
            MouseDefaultCursorShape = CursorShape.PointingHand
        };
        parent.AddChild(button);
        Bounds(button, bounds);
        button.Pressed += action;

        return button;
    }

    private static StyleBoxFlat Box(Color color, Color? border = null)
    {
        var style = new StyleBoxFlat
        {
            BgColor = color,
            BorderColor = border ?? new Color("414956"),
            CornerRadiusTopLeft = 3,
            CornerRadiusTopRight = 3,
            CornerRadiusBottomLeft = 3,
            CornerRadiusBottomRight = 3,
            ContentMarginLeft = 10,
            ContentMarginRight = 10,
            ContentMarginTop = 6,
            ContentMarginBottom = 6
        };
        style.SetBorderWidthAll(1);

        return style;
    }
}
