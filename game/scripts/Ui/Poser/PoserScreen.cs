using AAReborn.Poser;
using AAReborn.Rendering;
using AAReborn.Rendering.Poser;
using AAReborn.Settings;
using AAReborn.Ui.Editors;
using Godot;
using CharacterDrawOrder = AAReborn.Rendering.Characters.Shared.Materials.CharacterDrawOrder;
using Environment = Godot.Environment;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen : Control
{
    private const uint EditorLayer = PoserCamera.EditorLayer;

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

    private readonly PoserStage<SceneEntry> _scene = new();

    private readonly TextureRect _view = new()
    {
        Name = "EditorView",
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize
    };

    private Label _status = null!;
    private double _statusTime;

    private SubViewport _stage => _scene.View;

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

        PanelContainer hierarchy = BuildHierarchy();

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
        GameSettings.Instance.ValueChanged += RefreshSettings;
        BuildStudio(toolbar, hierarchy);
        _view.Resized += ResizeStage;
        window.FocusExited += QueuePopupFit;
        window.FocusEntered += QueuePopupFit;
        window.FocusExited += EndInteraction;
        window.FocusExited += CloseHierarchyMenu;
        EditorTheme.BindEditorLayout(this, Layout, !EditorTheme.Mobile);
        RefreshInspector();
        RefreshHistory();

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
        GameSettings.Instance.ValueChanged -= RefreshSettings;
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

    private static void ApplyViewportSettings(SubViewport viewport)
    {
        GameSettings.ApplyAntialiasing(viewport, GameSettings.Instance.ActiveAntialiasing);
        viewport.PositionalShadowAtlasSize = GameSettings.EnabledShadowMapSize;
    }

    private void RefreshSettings(string group, string key)
    {
        if (group == "sound" && key is "bgm_enabled" or "bgm_volume")
        {
            ApplySequenceVolume();

            return;
        }

        if (GameSettings.IsShadowSetting(group, key))
        {
            bool shadows = GameSettings.ShadowsEnabled;

            _skyLighting.SetShadows(shadows);

            foreach (SceneEntry entry in _scene.Items.Values)
            {
                if (entry.Visual is Light3D light)
                    light.ShadowEnabled = shadows && entry.Item.CastShadows;
            }
        }
        else if ((group, key) != ("additional", GameSettings.AntialiasingKey))
        {
            if (group == "system" && key is "show_outlines" or "show_body_detail")
                _previewPending = true;

            return;
        }

        ApplyViewportSettings(_stage);
        ApplyViewportSettings(_shotView);
        _previewPending = true;
    }

    private void PrepareStageDraw()
    {
        if (_fitPopup)
            FitPopup();

        if (_ambientDirty)
            UpdateAmbientLight();

        // AA2 alpha sorting changes mesh offsets in the shared world. Draw each view with its own ordering.
        _drawingPreview = _editorUi.Visible && !_drawingPreview && _previewPending && _previewImage is not null && Inspected?.Item.Kind == PoserItemKind.Camera && _captureCamera is null;
        bool suspend = _captureCamera is not null || _drawingPreview;

        if (suspend != _editorDrawSuspended)
        {
            _stage.RenderTargetUpdateMode = suspend ? SubViewport.UpdateMode.Disabled : SubViewport.UpdateMode.WhenVisible;
            _editorDrawSuspended = suspend;
        }

        if (_drawingPreview)
        {
            _shotCamera.Transform = Inspected!.Pivot.GlobalTransform.Orthonormalized();
            PoserCamera.ApplyCameraLens(_shotCamera, Inspected.Item, ref _previewLens);
            _shotView.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            _previewPending = false;
        }
    }

    public override void _Process(double delta)
    {
        AdvancePerformance(delta);

        if (_cleanControls.Visible)
            FadeCleanControls(delta);

        bool twinkling = _environment.Sky == PoserSkyKind.Night && _environment.StarTwinkle > 0;

        if (twinkling)
            _skyLighting.AdvanceStars(delta);

        if ((_playing || twinkling) && _previewImage is not null)
        {
            _previewElapsed += delta;

            if (_previewElapsed >= AnimatedPreviewInterval)
            {
                _previewElapsed = 0;
                _previewPending = true;
            }
        }

        ProcessNavigation(delta);
        _scene.UpdateGaze(_editor);

        if (_statusTime > 0)
        {
            _statusTime -= delta;

            if (_statusTime <= 0)
                _status.Hide();
        }
    }
}