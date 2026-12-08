using AAReborn.Poser;
using AAReborn.Rendering;
using AAReborn.Rendering.Poser;
using AAReborn.Settings;
using AAReborn.Storage.Screenshots;
using AAReborn.Ui.Creator;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly SubViewport _shotView = new() { Name = "CameraPreviewViewport", RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
    private readonly Camera3D _shotCamera = new() { Far = PoserItem.CameraFarDistance, Current = true, CullMask = CameraCullMask };
    private static readonly bool SupportsDepthOfField = RenderingServer.GetCurrentRenderingMethod() is "forward_plus" or "mobile";
    private const uint CameraCullMask = ((1u << 20) - 1) & ~EditorLayer;
    private TextureRect? _previewImage;
    private Camera3D? _captureCamera;
    private bool _capturing;
    private bool _previewPending;
    private bool _reflectionPreviewPending;
    private const double EffectPreviewInterval = 1.0 / 12;
    private bool _animatePreview;
    private double _previewElapsed;
    private bool _drawingPreview;
    private bool _editorDrawSuspended;
    private const float DefaultAmbientEnergy = 0.8f;
    private static readonly StringName PoserAmbientLight = "poser_ambient_light";
    private const float MaximumIntensitySlider = 1000;
    private bool _ambientDirty = true;
    private Control? _lightPopover;
    private Button? _colorSwatch;
    private FocusBehaviorRecursiveEnum _previousColorFocus;

    private void OpenLightPicker(Button swatch, ColorPicker picker)
    {
        EndInteraction();
        _colorSwatch = swatch;
        _previousColorFocus = FocusBehaviorRecursive;
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;
        var overlay = new Control { Name = "LightColorPopover", MouseFilter = MouseFilterEnum.Stop, FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Enabled };
        _lightPopover = overlay;
        AddChild(overlay);
        overlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        overlay.GuiInput += Dismiss;
        var content = CreatorScreen.PopulateEditorPopover(overlay, _inspector, new(CreatorScreen.ColorPopoverWidth, 0), _inspector.Position.Y + _inspector.Tabs.Position.Y);
        content.AddChild(picker);

        void Dismiss(InputEvent input)
        {
            if (input is InputEventMouseButton { Pressed: true } or InputEventScreenTouch { Pressed: true })
            {
                overlay.AcceptEvent();
                CloseLightPicker();
            }
        }
    }

    private void CloseLightPicker()
    {
        if (_lightPopover is not { } overlay)
            return;
        _lightPopover = null;
        FocusBehaviorRecursive = _previousColorFocus;
        overlay.Hide();
        overlay.QueueFree();
        _colorSwatch!.SetPressedNoSignal(false);
        _colorSwatch.GrabFocus(hideFocus: true);
        _colorSwatch = null;
    }

    private void PrepareCameraPreview()
    {
        AddChild(_shotView);
        _shotView.World3D = _stage.World3D;
        _shotView.AddChild(_shotCamera);
    }

    private static void ApplyViewportSettings(SubViewport viewport)
    {
        ViewportResolution.ApplyAntialiasing(viewport, GameSettings.Instance.ActiveAntialiasing);
        viewport.PositionalShadowAtlasSize = GameSettings.EnabledShadowMapSize;
    }

    private void RefreshGraphics(string group, string key)
    {
        if (GameSettings.IsShadowSetting(group, key))
        {
            bool shadows = GameSettings.ShadowsEnabled;
            if (_celestialLight is not null)
                _celestialLight.ShadowEnabled = shadows;
            foreach (var entry in _byId.Values)
                if (entry.Visual is Light3D light)
                    light.ShadowEnabled = shadows && entry.Item.CastShadows;
        }
        else if ((group, key) != ("additional", GameSettings.AntialiasingKey))
        {
            if ((group, key) is ("system", "show_outlines" or "show_body_detail") or ("additional", GameSettings.ReflectionResolutionKey))
                _previewPending = true;
            return;
        }

        ApplyViewportSettings(_stage);
        ApplyViewportSettings(_shotView);
        _previewPending = true;
    }

    private void PrepareStageDraw()
    {
        if (_ambientDirty)
            UpdateAmbientLight();
        // AA2 alpha sorting changes mesh offsets in the shared world. Draw each view with its own ordering.
        _drawingPreview = _editorUi.Visible && !_drawingPreview && (_previewPending || _reflectionPreviewPending) && _previewImage is not null && _captureCamera is null;
        bool suspend = _captureCamera is not null || _drawingPreview;
        if (suspend != _editorDrawSuspended)
        {
            _stage.RenderTargetUpdateMode = suspend ? SubViewport.UpdateMode.Disabled : SubViewport.UpdateMode.WhenVisible;
            _editorDrawSuspended = suspend;
        }
        if (_drawingPreview)
        {
            _shotView.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            // Screen-space reflections sample this viewport's previous color buffer.
            _reflectionPreviewPending = _previewPending && ForwardPlus && _environment.ScreenSpaceReflections;
            _previewPending = false;
        }
        PrepareSurfaceReflections(SortingCamera());
    }

    private void AddCamera(Guid parent)
    {
        var item = new PoserItem
        {
            Kind = PoserItemKind.Camera,
            Name = "Camera",
            Position = _editor.Position,
            Rotation = _editor.RotationDegrees
        };
        if (parent != Guid.Empty)
            item = item.RelativeTo(parent, _byId[parent].Pivot.GlobalTransform.AffineInverse() * _editor.GlobalTransform);
        AddItem(item, CameraMarker(item));
    }

    private static MeshInstance3D CameraMarker(PoserItem item)
    {
        return new MeshInstance3D { Mesh = Frustum(item), Layers = EditorLayer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }

    private static ImmediateMesh Frustum(PoserItem item)
    {
        const float depth = 1.6f;
        float halfHeight = depth * Mathf.Tan(Mathf.DegToRad(item.Fov) / 2);
        float halfWidth = halfHeight * item.Output.X / item.Output.Y;
        Vector3[] corners = [new(-halfWidth, halfHeight, -depth), new(halfWidth, halfHeight, -depth), new(halfWidth, -halfHeight, -depth), new(-halfWidth, -halfHeight, -depth)];
        var mesh = new ImmediateMesh();
        var material = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new("e7b877") };
        mesh.SurfaceBegin(Mesh.PrimitiveType.Lines, material);
        for (int corner = 0; corner < corners.Length; corner++)
        {
            mesh.SurfaceAddVertex(Vector3.Zero);
            mesh.SurfaceAddVertex(corners[corner]);
            mesh.SurfaceAddVertex(corners[corner]);
            mesh.SurfaceAddVertex(corners[(corner + 1) % corners.Length]);
        }
        mesh.SurfaceEnd();

        return mesh;
    }

    private void CameraInspector(PoserItem item)
    {
        SliderField("Field of view", item.Fov, new(PoserItem.MinimumFov, PoserItem.MaximumFov, 0.1), ChangeLens);
        if (SupportsDepthOfField)
        {
            Number("Focus distance", item.FocusDistance, new(PoserItem.MinimumFocusDistance, PoserItem.CameraFarDistance, 0.05), ChangeFocus);
            SliderField("Blur strength", item.BlurStrength, new(0, 1, 0.01), ChangeBlur);
        }
        else
        {
            _properties.AddChild(new Label { Text = "Camera focus requires Forward+ or Mobile rendering.", AutowrapMode = TextServer.AutowrapMode.WordSmart });
        }
        Number("Output width", item.Output.X, new(PoserItem.MinimumOutputDimension, PoserItem.MaximumOutputDimension, 1), ChangeWidth);
        Number("Output height", item.Output.Y, new(PoserItem.MinimumOutputDimension, PoserItem.MaximumOutputDimension, 1), ChangeHeight);
        _previewImage = new TextureRect
        {
            Name = "CameraPreview",
            Texture = _shotView.GetTexture(),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _properties.AddChild(_previewImage);
        ActionButton("Take photo", TakePhoto);
        UpdatePreview();

        void ChangeLens(double lens)
        {
            EditItem(CurrentItem with { Fov = (float)lens });
        }

        void ChangeWidth(double width)
        {
            EditItem(CurrentItem with { Output = CurrentItem.Output with { X = (int)width } });
        }

        void ChangeFocus(double distance)
        {
            EditItem(CurrentItem with { FocusDistance = (float)distance });
        }

        void ChangeBlur(double strength)
        {
            EditItem(CurrentItem with { BlurStrength = (float)strength });
        }

        void ChangeHeight(double height)
        {
            EditItem(CurrentItem with { Output = CurrentItem.Output with { Y = (int)height } });
        }
    }

    private static void ApplyCameraLens(Camera3D camera, PoserItem item)
    {
        camera.Projection = Camera3D.ProjectionType.Perspective;
        camera.KeepAspect = Camera3D.KeepAspectEnum.Height;
        camera.Fov = item.Fov;
        if (item.BlurStrength == 0 || !SupportsDepthOfField)
        {
            camera.Attributes = null;
            return;
        }

        const float sharpHalfWidthRatio = 0.05f;
        const float blurTransitionRatio = 0.25f;
        var lens = camera.Attributes as CameraAttributesPractical ?? new CameraAttributesPractical { DofBlurNearEnabled = true, DofBlurFarEnabled = true };
        lens.DofBlurNearDistance = item.FocusDistance * (1 - sharpHalfWidthRatio);
        lens.DofBlurFarDistance = item.FocusDistance * (1 + sharpHalfWidthRatio);
        lens.DofBlurNearTransition = item.FocusDistance * blurTransitionRatio;
        lens.DofBlurFarTransition = lens.DofBlurNearTransition;
        lens.DofBlurAmount = item.BlurStrength;
        camera.Attributes = lens;
    }

    private void UpdatePreview()
    {
        if (_selected?.Item is not { Kind: PoserItemKind.Camera } item || _previewImage is null)
        {
            _previewPending = false;
            _animatePreview = false;
            return;
        }
        float fitScale = (float)EditorInspector.ContentWidth / Mathf.Max(item.Output.X, item.Output.Y);
        float scale = Mathf.Max(fitScale, (float)PoserItem.MinimumOutputDimension / Mathf.Min(item.Output.X, item.Output.Y));
        var size = new Vector2I(Mathf.RoundToInt(item.Output.X * scale), Mathf.RoundToInt(item.Output.Y * scale));
        _shotView.Size = size;
        _previewImage.CustomMinimumSize = new(0, Mathf.Max(1, Mathf.RoundToInt(item.Output.Y * fitScale)));
        _shotCamera.Transform = _selected.Pivot.GlobalTransform.Orthonormalized();
        ApplyCameraLens(_shotCamera, item);
        _previewPending = true;
        _animatePreview = false;
        foreach (var entry in _byId.Values)
        {
            if (entry.Visual is PoserEffectVisual or PoserSurfaceVisual && entry.Visual.IsProcessing() && entry.Pivot.IsVisibleInTree())
            {
                _animatePreview = true;
                break;
            }
        }
    }

    private async void TakePhoto()
    {
        if (_capturing || _selected?.Item is not { Kind: PoserItemKind.Camera } item)
            return;

        _capturing = true;
        SetDancePhysics();
        if (_playing)
            _soundtrack.Stop();
        var capture = new SubViewport { World3D = _stage.World3D, Size = item.Output, RenderTargetUpdateMode = SubViewport.UpdateMode.Once };
        ApplyViewportSettings(capture);
        AddChild(capture);
        _captureCamera = new Camera3D { Transform = _selected.Pivot.GlobalTransform.Orthonormalized(), Far = _editor.Far, CullMask = CameraCullMask, Current = true };
        ApplyCameraLens(_captureCamera, item);
        capture.AddChild(_captureCamera);
        try
        {
            if (ForwardPlus && _environment.ScreenSpaceReflections)
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                if (!IsInsideTree() || !IsInstanceValid(capture))
                    return;
                capture.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            }
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (!IsInsideTree() || !IsInstanceValid(capture))
                return;

            using var image = capture.GetTexture().GetImage();
            if (image is null || image.IsEmpty())
            {
                Notice("Could not render the camera image.");
                return;
            }
            var result = ScreenshotFile.Save(image);
            Notice(result.Status == Error.Ok ? $"Saved photo to {result.Path}" : $"Could not save photo ({result.Status}).");
        }
        finally
        {
            _captureCamera = null;
            _capturing = false;
            SetDancePhysics();
            if (_playing)
                SyncMusic();
            if (IsInstanceValid(capture))
                capture.QueueFree();
        }
    }

    private void AddLight(Guid parent)
    {
        var item = new PoserItem { ParentId = parent, Kind = PoserItemKind.Light, Name = "Light", Position = new(0, 12, 4), Rotation = new(-45, 25, 0) };
        AddItem(item, LightVisual(item));
    }

    private static DirectionalLight3D CreateDirectionalLight()
    {
        // Keep the first cascades on the cast and set even in shots with a distant background.
        return new DirectionalLight3D
        {
            DirectionalShadowMaxDistance = PoserItem.CameraFarDistance,
            DirectionalShadowSplit1 = 48f / PoserItem.CameraFarDistance,
            DirectionalShadowSplit2 = 256f / PoserItem.CameraFarDistance,
            DirectionalShadowSplit3 = 1_500f / PoserItem.CameraFarDistance,
            DirectionalShadowBlendSplits = true,
            DirectionalShadowFadeStart = 0.98f
        };
    }

    private static Node3D LightVisual(PoserItem item)
    {
        Node3D visual = item.LightKind switch
        {
            PoserLightKind.Directional => CreateDirectionalLight(),
            PoserLightKind.Point => new OmniLight3D(),
            PoserLightKind.Spot => new SpotLight3D { SpotAngle = item.Fov / 2 },
            PoserLightKind.Environment => new Node3D(),
            _ => throw new InvalidDataException("Unknown light type.")
        };
        if (visual is Light3D light)
        {
            light.ShadowEnabled = item.CastShadows && GameSettings.ShadowsEnabled;
            ApplyLight(light, item);
        }
        var marker = new MeshInstance3D
        {
            Mesh = item.LightKind is PoserLightKind.Directional or PoserLightKind.Spot ? BeamGuide(item.LightKind, item.Fov) : new SphereMesh { Radius = 0.28f, Height = 0.56f },
            Layers = EditorLayer,
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = Colors.LightYellow },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        visual.AddChild(marker);

        return visual;
    }

    private static ImmediateMesh BeamGuide(PoserLightKind kind, float fov)
    {
        const float length = 2.5f;
        const int segments = 32;
        var mesh = new ImmediateMesh();
        mesh.SurfaceBegin(Mesh.PrimitiveType.Lines);
        var tip = Vector3.Forward * length;
        Line(Vector3.Zero, tip);
        for (int side = 0; side < 4; side++)
        {
            var radial = new Vector3(Mathf.Cos(side * Mathf.Pi / 2), Mathf.Sin(side * Mathf.Pi / 2), 0);
            Line(tip, tip * 0.74f + radial * 0.27f);
        }
        if (kind == PoserLightKind.Spot)
        {
            float angle = Mathf.DegToRad(fov / 2);
            var center = tip * Mathf.Cos(angle);
            float radius = length * Mathf.Sin(angle);
            var previous = center + Vector3.Right * radius;
            for (int index = 1; index <= segments; index++)
            {
                float phase = Mathf.Tau * index / segments;
                var point = center + radius * new Vector3(Mathf.Cos(phase), Mathf.Sin(phase), 0);
                Line(previous, point);
                if (index % (segments / 4) == 0)
                    Line(Vector3.Zero, point);
                previous = point;
            }
        }
        mesh.SurfaceEnd();
        return mesh;

        void Line(Vector3 start, Vector3 end)
        {
            mesh.SurfaceAddVertex(start);
            mesh.SurfaceAddVertex(end);
        }
    }

    private static void ApplyCone(SpotLight3D spot, float fov)
    {
        spot.SpotAngle = fov / 2;
        spot.GetChild<MeshInstance3D>(0).Mesh = BeamGuide(PoserLightKind.Spot, fov);
    }

    private static void ApplyLight(Light3D light, PoserItem item)
    {
        light.LightColor = item.LightColor;
        light.LightNegative = item.Intensity < 0;
        light.LightEnergy = Mathf.Abs(item.Intensity);
        if (light is SpotLight3D spot)
            spot.SpotRange = item.LightRange;
        else if (light is OmniLight3D point)
            point.OmniRange = item.LightRange;
    }

    private void UpdateAmbientLight()
    {
        _ambientDirty = false;
        double red = 0, green = 0, blue = 0;
        bool authored = false;
        bool haze = false;
        foreach (var entry in _byId.Values)
        {
            if (entry.Item.Kind == PoserItemKind.Haze && entry.Item.HazeDensity > 0 && entry.Pivot.IsVisibleInTree())
                haze = true;
            if (entry.Item.Kind != PoserItemKind.Light || entry.Item.LightKind != PoserLightKind.Environment)
                continue;
            authored = true;
            if (!entry.Pivot.IsVisibleInTree())
                continue;
            var color = entry.Item.LightColor.SrgbToLinear();
            red += (double)color.R * entry.Item.Intensity;
            green += (double)color.G * entry.Item.Intensity;
            blue += (double)color.B * entry.Item.Intensity;
        }
        double energy = Math.Max(0, Math.Max(red, Math.Max(green, blue)));
        var tint = energy > 0 ? new Color((float)(Math.Max(red, 0) / energy), (float)(Math.Max(green, 0) / energy), (float)(Math.Max(blue, 0) / energy)) : Colors.White;
        var environment = _stage.World3D.Environment;
        if (ForwardPlus && environment.VolumetricFogEnabled != haze)
        {
            environment.VolumetricFogDensity = 0;
            environment.VolumetricFogLength = HazeViewDistance;
            environment.VolumetricFogEnabled = haze;
        }
        environment.AmbientLightColor = tint.LinearToSrgb();
        environment.AmbientLightEnergy = authored ? (float)Math.Min(energy, float.MaxValue) : DefaultAmbientEnergy;
        var characterAmbient = authored ? new Vector3(tint.R, tint.G, tint.B) * (float)Math.Min(energy / DefaultAmbientEnergy, float.MaxValue) : Vector3.One;
        RenderingServer.GlobalShaderParameterSet(PoserAmbientLight, characterAmbient);
        _previewPending = true;
    }

    private void LightInspector(PoserItem item)
    {
        var kind = new OptionButton { AccessibilityName = "Light type", CustomMinimumSize = new(0, CreatorScreen.CreatorControlHeight) };
        foreach (var type in Enum.GetValues<PoserLightKind>())
            kind.AddItem(type.ToString(), (int)type);
        kind.Select(kind.GetItemIndex((int)item.LightKind));
        _properties.AddChild(kind);
        kind.ItemSelected += ChangeKind;
        CreatorScreen.BuildColorField(_properties, "Light color", new("Light color", item.LightColor, ChangeColor), OpenLightPicker);
        SliderField("Intensity", item.Intensity, new(0, MaximumIntensitySlider, .01, true), ChangeIntensity);
        if (item.LightKind != PoserLightKind.Environment)
        {
            var shadows = new CheckButton { Text = "Cast shadows", ButtonPressed = item.CastShadows, TooltipText = "Light shadows also require shadows to be enabled in graphics settings." };
            _properties.AddChild(shadows);
            shadows.Toggled += ChangeShadows;
        }
        if (item.LightKind is PoserLightKind.Spot or PoserLightKind.Point)
            Number("Range", item.LightRange, new(.01, PoserItem.CameraFarDistance, .01), ChangeRange);
        if (item.LightKind == PoserLightKind.Spot)
            SliderField("Field of view", item.Fov, new(PoserItem.MinimumFov, PoserItem.MaximumFov, .1), ChangeCone);

        void ChangeKind(long index)
        {
            EditItem(CurrentItem with { LightKind = (PoserLightKind)kind.GetItemId((int)index) });
            RefreshInspector();
        }

        void ChangeCone(double fov)
        {
            EditItem(CurrentItem with { Fov = (float)fov });
        }

        void ChangeShadows(bool enabled)
        {
            EditItem(CurrentItem with { CastShadows = enabled });
        }

        void ChangeRange(double distance)
        {
            EditItem(CurrentItem with { LightRange = (float)distance });
        }

        void ChangeColor(Color tint)
        {
            EditItem(CurrentItem with { LightColor = tint });
        }

        void ChangeIntensity(double amount)
        {
            EditItem(CurrentItem with { Intensity = (float)amount });
        }
    }
}
