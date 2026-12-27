using AAReborn.Poser;
using AAReborn.Rendering;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Poser;
using AAReborn.Settings;
using AAReborn.Ui.Editors;
using Godot;
using CharacterDrawOrder = AAReborn.Rendering.Characters.Shared.Materials.CharacterDrawOrder;
using EditorInspector = AAReborn.Ui.Editors.EditorInspector;
using Environment = Godot.Environment;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen : Control
{
    private const int PanelGap = 6;
    private const int HierarchyMenuWidth = 129;
    private const uint EditorLayer = PoserCamera.EditorLayer;
    private readonly VBoxContainer _addActions = new();

    private readonly Camera3D _editor = new()
    {
        Name = "EditorCamera",
        Far = PoserItem.CameraFarDistance,
        Current = true
    };

    private readonly Control _editorUi = new()
    {
        Name = "EditorUI",
        MouseFilter = MouseFilterEnum.Ignore
    };

    private readonly ModelRuleGizmo _gizmo = new();

    private readonly EditorInspector _inspector = new()
    {
        Name = "Inspector",
        Docked = true,
        Visible = false
    };

    private readonly VBoxContainer _itemActions = new();

    private readonly PanelContainer _menu = new()
    {
        Name = "HierarchyMenu",
        CustomMinimumSize = new Vector2(HierarchyMenuWidth, 0),
        MouseFilter = MouseFilterEnum.Stop
    };

    private readonly Control _menuLayer = new()
    {
        Visible = false,
        MouseFilter = MouseFilterEnum.Stop,
        FocusMode = FocusModeEnum.All,
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Enabled
    };

    private readonly StyleBoxEmpty _menuNormal = new();

    private readonly PoserStage<SceneEntry> _scene = new();

    private readonly LineEdit _search = new()
    {
        PlaceholderText = "Search hierarchy",
        AccessibilityName = "Search hierarchy",
        ClearButtonEnabled = true,
        SizeFlagsHorizontal = SizeFlags.ExpandFill
    };

    private readonly Tree _tree = new()
    {
        Name = "SceneHierarchy",
        HideRoot = true,
        AllowRmbSelect = false
    };

    private readonly TextureRect _view = new()
    {
        Name = "EditorView",
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize
    };

    private Button _dissolveGroupAction = null!;
    private PopupMenu _editMenu = null!;
    private Control? _menuFocusOwner;
    private StyleBox _menuHover = null!;
    private FocusBehaviorRecursiveEnum _previousMenuFocus;
    private Label _status = null!;
    private double _statusTime;
    private TreeItem _treeRoot = null!;
    private SubViewport _stage => _scene.View;
    private VBoxContainer _properties => _buildingPanel ?? _inspector.Properties;
    internal event Action? Closed;

    public override void _Ready()
    {
        Window window = GetWindow();
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        TextureFilter = TextureFilterEnum.Linear;
        Theme = EditorTheme.MakeTheme();
        StyleStudio();
        AddChild(_stage);
        _stage.AddChild(_editor);
        RenderingServer.FramePreDraw += PrepareStageDraw;

        _stage.AddChild(new CharacterDrawOrder
        {
            SortingCamera = SortingCamera
        });

        _editor.Position = new Vector3(0, 11, 35);
        _editor.LookAt(new Vector3(0, 7, 0));

        _stage.World3D.Environment = new Environment
        {
            BackgroundMode = Environment.BGMode.Color,
            BackgroundColor = new Color("47464b"),
            AmbientLightSource = Environment.AmbientSource.Color,
            AmbientLightColor = Colors.White,
            AmbientLightEnergy = PoserLighting.DefaultAmbientEnergy
        };

        _stage.AddChild(_gizmo);
        SetEditorLayer(_gizmo);
        _stage.AddChild(Grid());

        var background = new ColorRect
        {
            Color = EditorTheme.InputFill,
            MouseFilter = MouseFilterEnum.Ignore
        };

        AddChild(background);
        background.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_view);
        _view.Texture = _stage.GetTexture();
        _view.Size = Size;
        _view.GuiInput += StageInput;
        _view.MouseExited += ClearStageHover;
        AddChild(_editorUi);
        _editorUi.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _view.AddChild(_markers);
        _markers.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _markers.Draw += DrawJointMarkers;
        PrepareCameraPreview();
        InitializePlayer();
        BuildPlayerControls();

        var toolbar = new PanelContainer
        {
            Name = "SceneToolbar",
            Position = new Vector2(EditorTheme.FloatingInset, EditorTheme.FloatingInset)
        };

        _editorUi.AddChild(toolbar);
        BuildStudioBar(EditorToolbar.ToolbarRow(toolbar));

        var hierarchy = new PanelContainer
        {
            Name = "HierarchyPanel"
        };

        _editorUi.AddChild(hierarchy);
        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", EditorTheme.PropertiesSeparation);
        hierarchy.AddChild(stack);
        var searchBar = new HBoxContainer();
        stack.AddChild(searchBar);

        var add = new Button
        {
            Text = "+",
            TooltipText = "Add item",
            AccessibilityName = "Add item"
        };

        searchBar.AddChild(add);
        searchBar.AddChild(_search);
        add.Pressed += OpenAddMenu;
        _search.TextChanged += FilterHierarchy;
        _tree.SizeFlagsVertical = SizeFlags.ExpandFill;
        stack.AddChild(_tree);
        _tree.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        _tree.AddThemeConstantOverride("draw_guides", 0);
        _tree.AddThemeConstantOverride("v_separation", 2);
        _tree.AddThemeConstantOverride("h_separation", 6);
        _treeRoot = _tree.CreateItem();
        _tree.ButtonClicked += ToggleRowVisibility;
        _tree.ItemSelected += TreeSelection;
        _tree.GuiInput += HierarchyInput;
        _tree.SetDragForwarding(Callable.From<Vector2, Variant>(DragItem), Callable.From<Vector2, Variant, bool>(CanDropItem), Callable.From<Vector2, Variant>(DropItem));

        _status = new Label
        {
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false
        };

        _editorUi.AddChild(_status);
        _status.AddThemeStyleboxOverride("normal", Theme.GetStylebox("panel", "PanelContainer"));
        _status.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomLeft);
        _status.GrowVertical = GrowDirection.Begin;
        _status.OffsetLeft = EditorTheme.FloatingInset;
        _status.OffsetBottom = -EditorTheme.FloatingInset;
        BuildHierarchyMenu();
        BuildCleanViewControls();
        ApplyViewportSettings(_stage);
        ApplyViewportSettings(_shotView);
        GameSettings.Instance.ValueChanged += RefreshGraphics;
        BuildStudio(toolbar, hierarchy);
        _view.Resized += ResizeStage;
        window.FocusExited += QueuePopupFit;
        window.FocusEntered += QueuePopupFit;
        window.FocusExited += EndInteraction;
        window.FocusExited += CloseHierarchyMenu;
        EditorTheme.BindEditorLayout(this, Layout, !EditorTheme.Mobile);
        RefreshInspector();
        RefreshHistory();

        void OpenAddMenu()
        {
            ShowHierarchyMenu(add.GlobalPosition + new Vector2(0, add.Size.Y), Guid.Empty);
        }

        void Layout()
        {
            QueuePopupFit();
            CloseHierarchyMenu();
            ResizeStage();
            FitStage();
        }
    }

    private Camera3D SortingCamera() => _captureCamera ?? (_drawingPreview ? _shotCamera : _watchCamera ? _performanceCamera : _editor);

    private void ResizeStage()
    {
        if (_view.Size.X < 1 || _view.Size.Y < 1)
            return;

        _stage.Size2DOverride = (Vector2I)_view.Size;
        _stage.Size = ViewportResolution.WindowPixels(GetWindow(), _view.Size);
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
            PoserItemKind.Group => "Add group",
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

        foreach (VBoxContainer actions in new[]
        {
            _addActions, _itemActions
        })
        {
            actions.AddThemeConstantOverride("separation", 0);
            _menu.AddChild(actions);
        }

        _menuHover = (StyleBox)GetThemeStylebox("hover", "PopupMenu").Duplicate();
        float verticalPadding = GetThemeConstant("v_separation", "PopupMenu") * 0.5f;

        foreach (StyleBox style in new[]
        {
            _menuNormal, _menuHover
        })
        {
            style.ContentMarginLeft = EditorTheme.PanelHorizontalMargin;
            style.ContentMarginRight = EditorTheme.PanelHorizontalMargin;
            style.ContentMarginTop = verticalPadding;
            style.ContentMarginBottom = verticalPadding;
        }

        AddItemAction(_addActions, PoserItemKind.Group);
        AddItemAction(_addActions, PoserItemKind.Object);
        AddItemAction(_addActions, PoserItemKind.Character);
        AddItemAction(_addActions, PoserItemKind.Light);
        AddItemAction(_addActions, PoserItemKind.Camera);
        AddItemAction(_itemActions, PoserItemKind.Group);
        MenuAction(_itemActions, "Duplicate", DuplicateFromMenu);
        _dissolveGroupAction = MenuAction(_itemActions, "Dissolve Group", DissolveFromMenu);
        MenuAction(_itemActions, "Remove", RemoveFromMenu);

        void AddItemAction(VBoxContainer menu, PoserItemKind kind)
        {
            MenuAction(menu, AddCaption(kind), () => AddFromMenu(kind));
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
        var button = new Button
        {
            Text = caption,
            Alignment = HorizontalAlignment.Left
        };

        button.AddThemeStyleboxOverride("normal", _menuNormal);
        button.AddThemeStyleboxOverride("hover", _menuHover);
        button.AddThemeStyleboxOverride("pressed", _menuHover);
        choices.AddChild(button);
        button.Pressed += action;

        return button;
    }

    private void OpenHierarchyMenu(Vector2 treePosition)
    {
        TreeItem? row = _tree.GetItemAtPosition(treePosition);
        Guid target = row is not null && HitsHierarchyItem(row, treePosition) ? RowId(row) : Guid.Empty;
        ShowHierarchyMenu(_tree.GetGlobalTransform() * treePosition, target);
    }

    private bool HitsHierarchyItem(TreeItem row, Vector2 position)
    {
        Rect2 cell = _tree.GetItemAreaRect(row, 0);
        Rect2 button = _tree.GetItemAreaRect(row, 0, 0);
        var depth = 1;

        for (TreeItem parent = row.GetParent(); parent != _treeRoot; parent = parent.GetParent())
            depth++;

        float indent = depth * _tree.GetThemeConstant("item_margin") + _tree.GetThemeConstant("inner_item_margin_left");
        Font font = _tree.GetThemeFont("font");
        Vector2 label = font.GetStringSize(row.GetText(0), fontSize: _tree.GetThemeFontSize("font_size"));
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
        bool group = _scene.Items.TryGetValue(target, out SceneEntry? entry) && entry.Item.Kind == PoserItemKind.Group;
        _dissolveGroupAction.Visible = group;
        OpenMenu(target == Guid.Empty ? _addActions : _itemActions, globalPosition, _tree);
    }

    private void OpenMenu(VBoxContainer choices, Vector2 globalPosition, Control focusOwner)
    {
        EndInteraction();
        _menuFocusOwner = focusOwner is Button && !focusOwner.HasFocus(true) ? null : focusOwner;
        _previousMenuFocus = FocusBehaviorRecursive;
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;
        _menuLayer.Show();
        DisplayMenu(choices, _menuLayer.GetGlobalTransform().AffineInverse() * globalPosition);
    }

    private void DisplayMenu(VBoxContainer choices, Vector2 position)
    {
        _addActions.Visible = choices == _addActions;
        _itemActions.Visible = choices == _itemActions;
        Button first = choices.GetChild<Button>(0);
        Button last = choices.GetChild<Button>(-1);
        first.FocusPrevious = first.FocusNeighborTop = first.GetPathTo(last);
        last.FocusNext = last.FocusNeighborBottom = last.GetPathTo(first);
        _menuLayer.FocusNeighborBottom = _menuLayer.GetPathTo(first);
        _menuLayer.FocusNeighborTop = _menuLayer.GetPathTo(last);
        _menu.ResetSize();
        _menu.Position = position.Clamp(Vector2.Zero, (Size - _menu.Size).Max(Vector2.Zero));
        _menuLayer.GrabFocus(true);
    }

    private void CloseHierarchyMenu()
    {
        if (!_menuLayer.Visible)
            return;

        _menuLayer.Hide();
        FocusBehaviorRecursive = _previousMenuFocus;
        _menuFocusOwner?.GrabFocus(true);
    }

    private void AddFromMenu(PoserItemKind kind)
    {
        Guid parent = _menuParent;
        _menuParent = Guid.Empty;
        CloseHierarchyMenu();

        switch (kind)
        {
            case PoserItemKind.Group:
                AddItem(new PoserItem
                {
                    Kind = kind,
                    Name = "Group",
                    ParentId = parent
                });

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
        SaveLayout(LastLayout);
        RenderingServer.FramePreDraw -= PrepareStageDraw;
        GameSettings.Instance.ValueChanged -= RefreshGraphics;
        EndInteraction();
        Window window = GetWindow();
        window.FocusExited -= QueuePopupFit;
        window.FocusEntered -= QueuePopupFit;
        window.FocusExited -= EndInteraction;
        window.FocusExited -= CloseHierarchyMenu;
        RestoreWindowFilter(window);
        _sceneAssets?.Dispose();
        _sceneAssets = null;
    }

    private static MeshInstance3D Grid()
    {
        const int half = 20;
        const int spacing = 5;
        var mesh = new ImmediateMesh();

        var material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = new Color("626065")
        };

        mesh.SurfaceBegin(Mesh.PrimitiveType.Lines, material);

        for (int line = -half; line <= half; line++)
        {
            mesh.SurfaceAddVertex(new Vector3(line * spacing, 0, -half * spacing));
            mesh.SurfaceAddVertex(new Vector3(line * spacing, 0, half * spacing));
            mesh.SurfaceAddVertex(new Vector3(-half * spacing, 0, line * spacing));
            mesh.SurfaceAddVertex(new Vector3(half * spacing, 0, line * spacing));
        }

        mesh.SurfaceEnd();

        return new MeshInstance3D
        {
            Mesh = mesh,
            Layers = EditorLayer,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
    }

    private static void SetEditorLayer(Node node)
    {
        if (node is VisualInstance3D visual)
            visual.Layers = EditorLayer;

        foreach (Node child in node.GetChildren())
            SetEditorLayer(child);
    }
}