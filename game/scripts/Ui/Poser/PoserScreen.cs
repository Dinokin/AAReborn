using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Poser;
using AAReborn.Rendering;
using AAReborn.Rendering.Poser;
using AAReborn.Settings;
using AAReborn.Ui.Creator;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen : Control
{
    private const int PanelGap = 6;
    private const int HierarchyMenuWidth = 129;
    private const uint EditorLayer = 1u << 19;
    private readonly SubViewport _stage = new() { World3D = new World3D(), Name = "Stage" };
    private readonly Camera3D _editor = new() { Name = "EditorCamera", Far = PoserItem.CameraFarDistance, Current = true };
    private readonly TextureRect _view = new() { Name = "EditorView", ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize };
    private readonly Control _editorUi = new() { Name = "EditorUI", MouseFilter = MouseFilterEnum.Ignore };
    private readonly Tree _tree = new() { Name = "SceneHierarchy", HideRoot = true, AllowRmbSelect = false };
    private readonly LineEdit _search = new() { PlaceholderText = "Search hierarchy", AccessibilityName = "Search hierarchy", ClearButtonEnabled = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private readonly Control _menuLayer = new() { Visible = false, MouseFilter = MouseFilterEnum.Stop, FocusMode = FocusModeEnum.All, FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Enabled };
    private readonly PanelContainer _menu = new() { Name = "HierarchyMenu", CustomMinimumSize = new(HierarchyMenuWidth, 0), MouseFilter = MouseFilterEnum.Stop };
    private FocusBehaviorRecursiveEnum _previousMenuFocus;
    private readonly VBoxContainer _addActions = new();
    private readonly VBoxContainer _itemActions = new();
    private readonly VBoxContainer _effectActions = new();
    private readonly VBoxContainer _fireworkActions = new();
    private readonly VBoxContainer _surfaceActions = new();
    private readonly VBoxContainer _facialTrackActions = new();
    private Button _dissolveGroupAction = null!;
    private readonly StyleBoxEmpty _menuNormal = new();
    private StyleBox _menuHover = null!;
    private Control _menuFocusOwner = null!;
    private readonly EditorInspector _inspector = new() { Name = "Inspector", Visible = false };
    private VBoxContainer _properties => _inspector.Properties;
    private readonly ModelRuleGizmo _gizmo = new();
    private TreeItem _treeRoot = null!;
    private Button _undo = null!;
    private Button _redo = null!;
    private Label _status = null!;
    private double _statusTime;
    internal event Action? Closed;

    public override void _Ready()
    {
        var window = GetWindow();
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Theme = CreatorScreen.MakeTheme();
        AddChild(_stage);
        _stage.AddChild(_editor);
        RenderingServer.FramePreDraw += PrepareStageDraw;
        _stage.AddChild(new CharacterDrawOrder { SortingCamera = SortingCamera });
        _editor.Position = new(0, 11, 35);
        _editor.LookAt(new Vector3(0, 7, 0));
        _stage.World3D.Environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color("47464b"),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = Colors.White,
            AmbientLightEnergy = DefaultAmbientEnergy
        };
        _stage.AddChild(_gizmo);
        SetEditorLayer(_gizmo);
        _stage.AddChild(Grid());
        AddChild(_view);
        _view.Texture = _stage.GetTexture();
        _view.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _view.GuiInput += StageInput;
        _view.MouseExited += ClearStageHover;
        AddChild(_editorUi);
        _editorUi.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _editorUi.AddChild(_markers);
        _markers.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _markers.Draw += DrawJointMarkers;
        PrepareCameraPreview();
        BuildPerformanceTimeline();

        var toolbar = new PanelContainer { Name = "SceneToolbar", Position = new(CreatorScreen.FloatingInset, CreatorScreen.FloatingInset) };
        _editorUi.AddChild(toolbar);
        var row = CreatorScreen.ToolbarRow(toolbar);
        CreatorScreen.ToolbarAction(row, "Return", "back", ReturnToTitle);
        CreatorScreen.ToolbarAction(row, "New", "new", NewScene);
        CreatorScreen.ToolbarAction(row, "Load", "load", ChooseScene);
        CreatorScreen.ToolbarAction(row, "Save", "save", SaveScene);
        _undo = CreatorScreen.ToolbarAction(row, "Undo", "undo", Undo);
        _redo = CreatorScreen.ToolbarAction(row, "Redo", "redo", Redo);
        CreatorScreen.ToolbarAction(row, "Environment", "light", OpenEnvironment);
        CreatorScreen.ToolbarAction(row, "Hide UI", "eye-off", HideEditorUi);

        var hierarchy = new PanelContainer { Name = "HierarchyPanel" };
        _editorUi.AddChild(hierarchy);
        var stack = new VBoxContainer();
        hierarchy.AddChild(stack);
        var searchBar = new HBoxContainer();
        stack.AddChild(searchBar);
        var add = new Button { Text = "+", TooltipText = "Add item", AccessibilityName = "Add item" };
        searchBar.AddChild(add);
        searchBar.AddChild(_search);
        add.Pressed += OpenAddMenu;
        _search.TextChanged += FilterHierarchy;
        stack.AddChild(new HSeparator());
        stack.AddChild(_tree);
        _tree.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        _tree.AddThemeConstantOverride("draw_guides", 0);
        _tree.AddThemeConstantOverride("v_separation", 6);
        _tree.AddThemeConstantOverride("h_separation", 6);
        _treeRoot = _tree.CreateItem();
        _tree.ButtonClicked += ToggleRowVisibility;
        _tree.ItemSelected += TreeSelection;
        _tree.GuiInput += HierarchyInput;
        _tree.SetDragForwarding(Callable.From<Vector2, Variant>(DragItem), Callable.From<Vector2, Variant, bool>(CanDropItem), Callable.From<Vector2, Variant>(DropItem));

        _editorUi.AddChild(_inspector);
        _inspectorTitle.Position = _inspector.Toolbar.Position;
        _inspectorTitle.Size = _inspector.Toolbar.Size;
        _inspector.AddChild(_inspectorTitle);
        BuildTransformToolbar();

        _status = new Label { MouseFilter = MouseFilterEnum.Ignore, Visible = false };
        _editorUi.AddChild(_status);
        _status.AddThemeStyleboxOverride("normal", Theme.GetStylebox("panel", "PanelContainer"));
        _status.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomLeft);
        _status.GrowVertical = GrowDirection.Begin;
        _status.OffsetLeft = CreatorScreen.FloatingInset;
        _status.OffsetBottom = -CreatorScreen.FloatingInset;
        BuildHierarchyMenu();
        BuildCleanViewControls();
        ApplyViewportSettings(_stage);
        ApplyViewportSettings(_shotView);
        GameSettings.Instance.ValueChanged += RefreshGraphics;
        GameSettings.Instance.WindowSettingsApplied += ResizeStage;
        toolbar.Resized += LayoutHierarchy;
        window.FocusExited += EndInteraction;
        window.FocusExited += CloseHierarchyMenu;
        CreatorScreen.BindEditorLayout(this, Layout);
        RefreshInspector();
        RefreshHistory();

        void OpenAddMenu()
        {
            ShowHierarchyMenu(add.GlobalPosition + new Vector2(0, add.Size.Y), Guid.Empty);
        }

        void Layout()
        {
            CloseHierarchyMenu();
            ResizeStage();
            LayoutHierarchy();
            _inspector.Fit();
        }

        void LayoutHierarchy()
        {
            hierarchy.Position = toolbar.Position + new Vector2(0, toolbar.Size.Y + PanelGap);
            hierarchy.CustomMinimumSize = new(toolbar.Size.X, 0);
            _tree.CustomMinimumSize = new(0, Mathf.Clamp(Size.Y - hierarchy.Position.Y - CreatorScreen.FloatingInset * 2 - 50, 48, 340));
            hierarchy.ResetSize();
        }
    }

    private Camera3D SortingCamera()
    {
        return _captureCamera ?? (_drawingPreview ? _shotCamera : _watchCamera ? _performanceCamera : _editor);
    }

    private void ResizeStage()
    {
        _stage.Size2DOverride = (Vector2I)Size;
        _stage.Size = ViewportResolution.WindowPixels(GetWindow(), Size, Size);
        PresentGizmo();
    }

    private static string AddCaption(PoserItemKind kind)
    {
        return kind switch
        {
            PoserItemKind.Object => "Add object…",
            PoserItemKind.Character => "Add character…",
            PoserItemKind.Light => "Add light",
            PoserItemKind.Camera => "Add camera",
            PoserItemKind.Effect => "Effects…",
            PoserItemKind.Surface => "Surfaces…",
            PoserItemKind.Group => "Add group",
            PoserItemKind.Haze => "Stage haze",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    private void HierarchyInput(InputEvent input)
    {
        TrackHierarchyTouch(input);
        if (input is not InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } click)
            return;

        OpenHierarchyMenu(click.Position);
        _tree.AcceptEvent();
    }

    private void BuildHierarchyMenu()
    {
        AddChild(_menuLayer);
        _menuLayer.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _menuLayer.AddChild(_menu);
        _menu.AddThemeStyleboxOverride("panel", GetThemeStylebox("panel", "PopupMenu"));
        _menuLayer.GuiInput += DismissOutside;
        foreach (var actions in new[] { _addActions, _itemActions, _effectActions, _fireworkActions, _surfaceActions, _facialTrackActions })
        {
            actions.AddThemeConstantOverride("separation", 0);
            _menu.AddChild(actions);
        }
        _menuHover = (StyleBox)GetThemeStylebox("hover", "PopupMenu").Duplicate();
        float verticalPadding = GetThemeConstant("v_separation", "PopupMenu") * 0.5f;
        foreach (var style in new StyleBox[] { _menuNormal, _menuHover })
        {
            style.ContentMarginLeft = CreatorScreen.PanelHorizontalMargin;
            style.ContentMarginRight = CreatorScreen.PanelHorizontalMargin;
            style.ContentMarginTop = verticalPadding;
            style.ContentMarginBottom = verticalPadding;
        }
        AddItemAction(_addActions, PoserItemKind.Group);
        AddItemAction(_addActions, PoserItemKind.Object);
        AddItemAction(_addActions, PoserItemKind.Character);
        AddItemAction(_addActions, PoserItemKind.Light);
        AddItemAction(_addActions, PoserItemKind.Camera);
        _addActions.AddChild(new HSeparator { MouseFilter = MouseFilterEnum.Ignore });
        MenuAction(_addActions, AddCaption(PoserItemKind.Effect), OpenEffectsMenu);
        AddItemAction(_itemActions, PoserItemKind.Group);
        MenuAction(_itemActions, AddCaption(PoserItemKind.Effect), OpenEffectsMenu);
        MenuAction(_itemActions, "Duplicate", DuplicateFromMenu);
        _dissolveGroupAction = MenuAction(_itemActions, "Dissolve Group", DissolveFromMenu);
        MenuAction(_itemActions, "Remove", RemoveFromMenu);
        AddPresets(_effectActions, [PoserEffectKind.Fire, PoserEffectKind.Embers, PoserEffectKind.Smoke, PoserEffectKind.Rain, PoserEffectKind.Snow, PoserEffectKind.Fog, PoserEffectKind.Mist, PoserEffectKind.Sparkles, PoserEffectKind.Fireflies]);
        AddPresets(_fireworkActions, [PoserEffectKind.HandheldSparkler, PoserEffectKind.Fountain, PoserEffectKind.Peony, PoserEffectKind.Ring, PoserEffectKind.Willow]);
        AddItemAction(_effectActions, PoserItemKind.Haze);
        MenuAction(_effectActions, "Fireworks…", () => DisplayMenu(_fireworkActions, _menu.Position));
        MenuAction(_effectActions, AddCaption(PoserItemKind.Surface), () => DisplayMenu(_surfaceActions, _menu.Position));
        foreach (var kind in Enum.GetValues<PoserSurfaceKind>())
            MenuAction(_surfaceActions, PoserSurfaceSettings.Caption(kind), () => AddSurface(kind));
        MenuAction(_surfaceActions, "‹ Back", OpenEffectsMenu);
        MenuAction(_effectActions, "‹ Back", BackToHierarchyMenu);
        MenuAction(_fireworkActions, "‹ Back", OpenEffectsMenu);

        void AddItemAction(VBoxContainer menu, PoserItemKind kind)
        {
            MenuAction(menu, AddCaption(kind), () => AddFromMenu(kind));
        }

        void AddPresets(VBoxContainer menu, ReadOnlySpan<PoserEffectKind> presets)
        {
            foreach (var preset in presets)
                MenuAction(menu, PoserEffectSettings.Caption(preset), () => AddEffect(preset));
        }

        void DismissOutside(InputEvent input)
        {
            if (input is InputEventMouseButton { Pressed: true } or InputEventScreenTouch { Pressed: true })
            {
                _menuLayer.AcceptEvent();
                CloseHierarchyMenu();
            }
        }
    }

    private Button MenuAction(VBoxContainer choices, string caption, Action action)
    {
        var button = new Button { Text = caption, Alignment = HorizontalAlignment.Left };
        button.AddThemeStyleboxOverride("normal", _menuNormal);
        button.AddThemeStyleboxOverride("hover", _menuHover);
        button.AddThemeStyleboxOverride("pressed", _menuHover);
        choices.AddChild(button);
        button.Pressed += action;

        return button;
    }

    private void OpenHierarchyMenu(Vector2 treePosition)
    {
        var row = _tree.GetItemAtPosition(treePosition);
        var target = row is not null && HitsHierarchyItem(row, treePosition) ? RowId(row) : Guid.Empty;
        ShowHierarchyMenu(_tree.GetGlobalTransform() * treePosition, target);
    }

    private bool HitsHierarchyItem(TreeItem row, Vector2 position)
    {
        var cell = _tree.GetItemAreaRect(row, 0);
        var button = _tree.GetItemAreaRect(row, 0, 0);
        int depth = 1;
        for (var parent = row.GetParent(); parent != _treeRoot; parent = parent.GetParent())
            depth++;
        float indent = depth * _tree.GetThemeConstant("item_margin") + _tree.GetThemeConstant("inner_item_margin_left");
        var font = _tree.GetThemeFont("font");
        var label = font.GetStringSize(row.GetText(0), fontSize: _tree.GetThemeFontSize("font_size"));
        int iconWidth = row.GetIconMaxWidth(0);
        float contentWidth = iconWidth + _tree.GetThemeConstant("icon_h_separation") + label.X;
        bool rtl = _tree.IsLayoutRtl();
        float x = rtl ? cell.End.X - position.X : position.X - cell.Position.X;
        float available = rtl ? cell.End.X - button.End.X : button.Position.X - cell.Position.X;
        float height = Mathf.Max(iconWidth, label.Y);

        return x >= indent && x < Mathf.Min(indent + contentWidth, available - _tree.GetThemeConstant("button_margin")) && Mathf.Abs(position.Y - cell.GetCenter().Y) <= height / 2;
    }

    private void ShowHierarchyMenu(Vector2 globalPosition, Guid target)
    {
        _menuParent = target;
        bool group = _byId.TryGetValue(target, out var entry) && entry.Item.Kind == PoserItemKind.Group;
        _dissolveGroupAction.Visible = group;
        OpenMenu(target == Guid.Empty ? _addActions : _itemActions, globalPosition, _tree);
    }

    private void OpenMenu(VBoxContainer choices, Vector2 globalPosition, Control focusOwner)
    {
        EndInteraction();
        _menuFocusOwner = focusOwner;
        _previousMenuFocus = FocusBehaviorRecursive;
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;
        _menuLayer.Show();
        DisplayMenu(choices, _menuLayer.GetGlobalTransform().AffineInverse() * globalPosition);
    }

    private void OpenEffectsMenu()
    {
        DisplayMenu(_effectActions, _menu.Position);
    }

    private void BackToHierarchyMenu()
    {
        DisplayMenu(_menuParent == Guid.Empty ? _addActions : _itemActions, _menu.Position);
    }

    private void DisplayMenu(VBoxContainer choices, Vector2 position)
    {
        _addActions.Visible = choices == _addActions;
        _itemActions.Visible = choices == _itemActions;
        _effectActions.Visible = choices == _effectActions;
        _fireworkActions.Visible = choices == _fireworkActions;
        _surfaceActions.Visible = choices == _surfaceActions;
        _facialTrackActions.Visible = choices == _facialTrackActions;
        var first = choices.GetChild<Button>(0);
        var last = choices.GetChild<Button>(-1);
        first.FocusPrevious = first.FocusNeighborTop = first.GetPathTo(last);
        last.FocusNext = last.FocusNeighborBottom = last.GetPathTo(first);
        _menuLayer.FocusNeighborBottom = _menuLayer.GetPathTo(first);
        _menuLayer.FocusNeighborTop = _menuLayer.GetPathTo(last);
        _menu.ResetSize();
        _menu.Position = position.Clamp(Vector2.Zero, (Size - _menu.Size).Max(Vector2.Zero));
        _menuLayer.GrabFocus(hideFocus: true);
    }

    private void CloseHierarchyMenu()
    {
        if (!_menuLayer.Visible)
            return;
        _menuLayer.Hide();
        FocusBehaviorRecursive = _previousMenuFocus;
        _menuFocusOwner.GrabFocus(hideFocus: true);
        if (_facialTrackActions.Visible)
        {
            foreach (var button in _facialTrackActions.GetChildren())
            {
                _facialTrackActions.RemoveChild(button);
                button.QueueFree();
            }
        }
    }

    private void AddFromMenu(PoserItemKind kind)
    {
        var parent = _menuParent;
        _menuParent = Guid.Empty;
        CloseHierarchyMenu();
        switch (kind)
        {
            case PoserItemKind.Haze:
                AddItem(new PoserItem { Kind = kind, Name = AddCaption(kind), ParentId = parent, Position = new(0, 8, 0), Scale = new(32, 16, 32) });
                break;
            case PoserItemKind.Group:
                AddItem(new PoserItem { Kind = kind, Name = "Group", ParentId = parent });
                break;
            case PoserItemKind.Object:
                ChooseObject(parent);
                break;
            case PoserItemKind.Character:
                OpenCharacterBrowser(parent);
                break;
            case PoserItemKind.Light:
                AddLight(parent);
                break;
            case PoserItemKind.Camera:
                AddCamera(parent);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    private void AddEffect(PoserEffectKind preset)
    {
        var effect = PoserEffectSettings.Create(preset);
        var item = new PoserItem { Kind = PoserItemKind.Effect, Effect = effect, ParentId = _menuParent, Name = PoserEffectSettings.Caption(preset) };
        CloseHierarchyMenu();
        AddItem(item, CreateEffectVisual(effect));
    }

    private static PoserEffectVisual CreateEffectVisual(PoserEffectSettings effect)
    {
        var visual = new PoserEffectVisual();
        visual.Apply(effect);

        return visual;
    }

    private void Notice(string message)
    {
        _status.Text = message;
        _status.Show();
        _statusTime = 6;
    }

    private void ReturnToTitle()
    {
        Guard(() => Closed?.Invoke());
    }

    public override void _ExitTree()
    {
        RenderingServer.FramePreDraw -= PrepareStageDraw;
        GameSettings.Instance.ValueChanged -= RefreshGraphics;
        GameSettings.Instance.WindowSettingsApplied -= ResizeStage;
        EndInteraction();
        GetWindow().FocusExited -= EndInteraction;
        GetWindow().FocusExited -= CloseHierarchyMenu;
        _sceneAssets?.Delete(recursive: true);
        _sceneAssets = null;
    }

    private static MeshInstance3D Grid()
    {
        const int half = 20;
        const int spacing = 5;
        var mesh = new ImmediateMesh();
        var material = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new("626065") };
        mesh.SurfaceBegin(Mesh.PrimitiveType.Lines, material);
        for (int line = -half; line <= half; line++)
        {
            mesh.SurfaceAddVertex(new Vector3(line * spacing, 0, -half * spacing));
            mesh.SurfaceAddVertex(new Vector3(line * spacing, 0, half * spacing));
            mesh.SurfaceAddVertex(new Vector3(-half * spacing, 0, line * spacing));
            mesh.SurfaceAddVertex(new Vector3(half * spacing, 0, line * spacing));
        }
        mesh.SurfaceEnd();

        return new MeshInstance3D { Mesh = mesh, Layers = EditorLayer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }

    private static void SetEditorLayer(Node node)
    {
        if (node is VisualInstance3D visual)
            visual.Layers = EditorLayer;
        foreach (var child in node.GetChildren())
            SetEditorLayer(child);
    }
}
