using System.Runtime.InteropServices;
using AAReborn.Poser;
using AAReborn.Rendering;
using AAReborn.Rendering.Poser;
using AAReborn.Settings;
using AAReborn.Storage.Screenshots;
using AAReborn.Ui.Creator;
using Godot;
using Array = Godot.Collections.Array;
using Environment = Godot.Environment;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private const uint CameraCullMask = ((1u << 20) - 1) & ~EditorLayer;
    private const double AnimatedPreviewInterval = 1.0 / 12;
    private const float DefaultAmbientEnergy = 0.8f;
    private const float MaximumIntensitySlider = 1000;
    private const float InverseSquareFalloff = 2f;

    private const float GuideLength = 2.5f;
    private const int GuideSides = 4;
    private const int GuideSegments = 32;
    private const int ArrowVertices = (1 + GuideSides) * 2;
    private const int ConeVertices = (GuideSegments + GuideSides) * 2;
    private static readonly StringName PoserAmbientLight = "poser_ambient_light";

    private readonly Camera3D _shotCamera = new()
    {
        Far = PoserItem.CameraFarDistance,
        Current = true,
        CullMask = CameraCullMask
    };

    private readonly SubViewport _shotView = new()
    {
        Name = "CameraPreviewViewport",
        RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled
    };

    private bool _ambientDirty = true;
    private Camera3D? _captureCamera;
    private bool _capturing;
    private Button? _colorSwatch;
    private bool _drawingPreview;
    private bool _editorDrawSuspended;
    private Control? _lightPopover;
    private double _previewElapsed;
    private TextureRect? _previewImage;
    private CameraLens? _previewLens;
    private bool _previewPending;
    private FocusBehaviorRecursiveEnum _previousColorFocus;
    private bool _resumeAfterCapture;
    private bool _swatchHadVisibleFocus;

    private void OpenLightPicker(Button swatch, ColorPicker picker)
    {
        EndInteraction();
        _colorSwatch = swatch;
        _swatchHadVisibleFocus = swatch.HasFocus(true);
        _previousColorFocus = FocusBehaviorRecursive;
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;

        var overlay = new Control
        {
            Name = "LightColorPopover",
            MouseFilter = MouseFilterEnum.Stop,
            FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Enabled
        };

        _lightPopover = overlay;
        AddChild(overlay);
        overlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        overlay.GuiInput += Dismiss;
        VBoxContainer content = CreatorScreen.PopulateEditorPopover(overlay, _inspector, new Vector2(CreatorScreen.ColorPopoverWidth, 0), _inspector.GlobalPosition.Y - GlobalPosition.Y);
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

        if (_swatchHadVisibleFocus)
            _colorSwatch.GrabFocus();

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
        if (group == "sound" && key is "bgm_enabled" or "bgm_volume")
        {
            ApplySequenceVolume();

            return;
        }

        if (GameSettings.IsShadowSetting(group, key))
        {
            bool shadows = GameSettings.ShadowsEnabled;

            if (_celestialLight is not null)
                _celestialLight.ShadowEnabled = shadows;

            foreach (SceneEntry entry in _byId.Values)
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
            ApplyCameraLens(_shotCamera, Inspected.Item, ref _previewLens);
            _shotView.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            _previewPending = false;
        }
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

    private static MeshInstance3D CameraMarker(PoserItem item) => new()
    {
        Mesh = Frustum(item),
        Layers = EditorLayer,
        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
    };

    private static ImmediateMesh Frustum(PoserItem item)
    {
        const float depth = 1.6f;
        float halfHeight = depth * Mathf.Tan(Mathf.DegToRad(item.Fov) / 2);
        float halfWidth = halfHeight * item.Output.X / item.Output.Y;
        Vector3[] corners = [new(-halfWidth, halfHeight, -depth), new(halfWidth, halfHeight, -depth), new(halfWidth, -halfHeight, -depth), new(-halfWidth, -halfHeight, -depth)];
        var mesh = new ImmediateMesh();

        var material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = new Color("e7b877")
        };

        mesh.SurfaceBegin(Mesh.PrimitiveType.Lines, material);

        for (var corner = 0; corner < corners.Length; corner++)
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
        SliderField("Field of view", item.Fov, new NumberRange(PoserItem.MinimumFov, PoserItem.MaximumFov, 0.1), ChangeLens);
        Number("Focus distance", item.FocusDistance, new NumberRange(PoserItem.MinimumFocusDistance, PoserItem.CameraFarDistance, 0.05), ChangeFocus);
        SliderField("Blur strength", item.BlurStrength, new NumberRange(0, 1, 0.01), ChangeBlur);
        Number("Output width", item.Output.X, new NumberRange(PoserItem.MinimumOutputDimension, PoserItem.MaximumOutputDimension, 1), ChangeWidth);
        Number("Output height", item.Output.Y, new NumberRange(PoserItem.MinimumOutputDimension, PoserItem.MaximumOutputDimension, 1), ChangeHeight);

        _previewImage = new TextureRect
        {
            Name = "CameraPreview",
            Texture = _shotView.GetTexture(),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore
        };

        _properties.AddChild(_previewImage);
        ToggleField("Scene cover camera", _coverCamera == item.Id, SetCover);
        ActionButton("Take photo", TakePhoto);

        void SetCover(bool enabled)
        {
            _coverCamera = enabled ? item.Id : Guid.Empty;
            _savedStep = -1;
        }

        UpdatePreview();

        void ChangeLens(double lens)
        {
            EditItem(CurrentItem with
            {
                Fov = (float)lens
            });
        }

        void ChangeWidth(double width)
        {
            EditItem(CurrentItem with
            {
                Output = CurrentItem.Output with
                {
                    X = (int)width
                }
            });
        }

        void ChangeFocus(double distance)
        {
            EditItem(CurrentItem with
            {
                FocusDistance = (float)distance
            });
        }

        void ChangeBlur(double strength)
        {
            EditItem(CurrentItem with
            {
                BlurStrength = (float)strength
            });
        }

        void ChangeHeight(double height)
        {
            EditItem(CurrentItem with
            {
                Output = CurrentItem.Output with
                {
                    Y = (int)height
                }
            });
        }
    }

    private static void ApplyCameraLens(Camera3D camera, PoserItem item, ref CameraLens? applied)
    {
        CameraLens? previous = applied;
        applied = new CameraLens(item.Fov, item.FocusDistance, item.BlurStrength);

        if (previous is null)
        {
            camera.Projection = Camera3D.ProjectionType.Perspective;
            camera.KeepAspect = Camera3D.KeepAspectEnum.Height;
        }

        if (previous?.Fov != item.Fov)
            camera.Fov = item.Fov;

        if (previous?.BlurStrength == item.BlurStrength && (item.BlurStrength == 0 || previous.Value.FocusDistance == item.FocusDistance))
            return;

        if (item.BlurStrength == 0)
        {
            camera.Attributes = null;

            return;
        }

        const float sharpHalfWidthRatio = 0.05f;
        const float blurTransitionRatio = 0.25f;

        CameraAttributesPractical lens = camera.Attributes as CameraAttributesPractical ??
            new CameraAttributesPractical
            {
                DofBlurNearEnabled = true,
                DofBlurFarEnabled = true
            };

        float transition = item.FocusDistance * blurTransitionRatio;
        lens.DofBlurNearDistance = item.FocusDistance * (1 - sharpHalfWidthRatio);
        lens.DofBlurFarDistance = item.FocusDistance * (1 + sharpHalfWidthRatio);
        lens.DofBlurNearTransition = transition;
        lens.DofBlurFarTransition = transition;
        lens.DofBlurAmount = item.BlurStrength;
        camera.Attributes = lens;
    }

    private static void RestoreCamera(Camera3D camera, Camera3D? editor, bool clearLens = true)
    {
        if (clearLens)
            camera.Attributes = null;

        if (editor is null)
            return;

        camera.GlobalTransform = editor.GlobalTransform;
        camera.Projection = editor.Projection;
        camera.Fov = editor.Fov;
    }

    private void UpdatePreview()
    {
        if (Inspected?.Item is not { Kind: PoserItemKind.Camera } item || _previewImage is null)
        {
            _previewPending = false;

            return;
        }

        float fitScale = (float)EditorInspector.ContentWidth / Mathf.Max(item.Output.X, item.Output.Y);
        float scale = Mathf.Max(fitScale, (float)PoserItem.MinimumOutputDimension / Mathf.Min(item.Output.X, item.Output.Y));
        var size = new Vector2I(Mathf.RoundToInt(item.Output.X * scale), Mathf.RoundToInt(item.Output.Y * scale));
        _shotView.Size = size;
        _previewImage.CustomMinimumSize = new Vector2(0, Mathf.Max(1, Mathf.RoundToInt(item.Output.Y * fitScale)));
        _previewPending = true;
    }

    private async void TakePhoto()
    {
        if (_capturing || Inspected is not { Item.Kind: PoserItemKind.Camera } camera)
            return;

        try
        {
            using Image image = await CaptureImage(camera, camera.Item.Output);
            ScreenshotFile.SavedImage result = ScreenshotFile.Save(image);
            Notice(result.Status == Error.Ok ? $"Saved photo to {result.Path}" : $"Could not save photo ({result.Status}).");
        }
        catch (Exception error) when (IsFileError(error))
        {
            Notice(error.Message);
        }
    }

    private async Task<Image> CaptureImage(SceneEntry? camera, Vector2I size)
    {
        _capturing = true;
        bool playing = _playing;
        bool heldAtCapture = _heldPerformance;
        var captureHolds = new List<PoserCharacter>(_sceneCharacters.Count);

        if (playing)
            _soundtrack.Stop();

        var capture = new SubViewport
        {
            World3D = _stage.World3D,
            Size = size,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Once
        };

        ApplyViewportSettings(capture);
        AddChild(capture);
        Camera3D source = _watchCamera ? _performanceCamera : _editor;

        _captureCamera = new Camera3D
        {
            Transform = camera?.Pivot.GlobalTransform.Orthonormalized() ?? source.GlobalTransform,
            Far = source.Far,
            Near = source.Near,
            Fov = source.Fov,
            KeepAspect = source.KeepAspect,
            Attributes = camera is null ? source.Attributes : null,
            CullMask = CameraCullMask,
            Current = true
        };

        if (camera is not null)
        {
            CameraLens? captureLens = null;
            ApplyCameraLens(_captureCamera, camera.Item, ref captureLens);
        }

        capture.AddChild(_captureCamera);

        try
        {
            // Editing or replacing a still can leave just that character live while playback is paused.
            HoldPhysics(true, captureHolds);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

            if (!IsInsideTree() || !IsInstanceValid(capture))
                throw new IOException("The scene was closed during capture.");

            Image? image = capture.GetTexture().GetImage();

            if (image is null || image.IsEmpty())
            {
                image?.Dispose();

                throw new IOException("Could not render the camera image.");
            }

            return image;
        }
        finally
        {
            _captureCamera = null;
            _capturing = false;

            if (heldAtCapture || !_heldPerformance)
                foreach (PoserCharacter actor in captureHolds)
                    actor.SequenceRig.Physics.Secondary.Runtime?.Hold(false);

            // FramePostDraw runs before PNG encoding and file I/O. Resume audio at the next update.
            _resumeAfterCapture = playing && _playing;

            if (IsInstanceValid(capture))
                capture.QueueFree();
        }
    }

    private void AddLight(Guid parent)
    {
        var item = new PoserItem
        {
            ParentId = parent,
            Kind = PoserItemKind.Light,
            Name = "Light",
            Position = new Vector3(0, 12, 4),
            Rotation = new Vector3(-45, 25, 0)
        };

        AddItem(item, LightVisual(item));
    }

    private static DirectionalLight3D CreateDirectionalLight() =>
        // Keep the first cascades on the cast and set even in shots with a distant background.
        new()
        {
            DirectionalShadowMaxDistance = PoserItem.CameraFarDistance,
            DirectionalShadowSplit1 = 48f / PoserItem.CameraFarDistance,
            DirectionalShadowSplit2 = 256f / PoserItem.CameraFarDistance,
            DirectionalShadowSplit3 = 1_500f / PoserItem.CameraFarDistance,
            DirectionalShadowBlendSplits = true,
            DirectionalShadowFadeStart = 0.98f
        };

    private static Node3D LightVisual(PoserItem item)
    {
        Node3D visual = item.LightKind switch
        {
            PoserLightKind.Directional => CreateDirectionalLight(),
            PoserLightKind.Point => new OmniLight3D
            {
                OmniAttenuation = InverseSquareFalloff
            },
            PoserLightKind.Spot => new SpotLight3D
            {
                SpotAngle = item.Fov / 2
            },
            PoserLightKind.Environment => new Node3D(),
            _ => throw new InvalidDataException("Unknown light type.")
        };

        if (visual is Light3D light)
            ApplyLight(light, item);

        var marker = new MeshInstance3D
        {
            Mesh = item.LightKind is PoserLightKind.Directional or PoserLightKind.Spot
                ? BeamGuide(item.LightKind, item.Fov)
                : new SphereMesh
                {
                    Radius = 0.28f,
                    Height = 0.56f
                },
            Layers = EditorLayer,
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = Colors.LightYellow
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };

        visual.AddChild(marker);

        return visual;
    }

    private static ArrayMesh BeamGuide(PoserLightKind kind, float fov)
    {
        bool spot = kind == PoserLightKind.Spot;
        var vertices = new Vector3[ArrowVertices + (spot ? ConeVertices : 0)];
        Vector3 tip = Vector3.Forward * GuideLength;
        vertices[1] = tip;

        for (var side = 0; side < GuideSides; side++)
        {
            var radial = new Vector3(Mathf.Cos(side * Mathf.Pi / 2), Mathf.Sin(side * Mathf.Pi / 2), 0);
            vertices[2 + side * 2] = tip;
            vertices[3 + side * 2] = tip * 0.74f + radial * 0.27f;
        }

        var mesh = new ArrayMesh();

        if (spot)
        {
            FillCone(vertices.AsSpan(ArrowVertices), fov);
            // Region uploads leave the original bounds unchanged. Include all cone angles.
            mesh.CustomAabb = new Aabb(new Vector3(-GuideLength, -GuideLength, -GuideLength), new Vector3(2 * GuideLength, 2 * GuideLength, GuideLength));
        }

        using var arrays = new Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Lines, arrays, flags: spot ? Mesh.ArrayFormat.FlagUseDynamicUpdate : 0);

        return mesh;
    }

    private static void FillCone(Span<Vector3> vertices, float fov)
    {
        float angle = Mathf.DegToRad(fov / 2);
        Vector3 center = Vector3.Forward * GuideLength * Mathf.Cos(angle);
        float radius = GuideLength * Mathf.Sin(angle);
        Vector3 previous = center + Vector3.Right * radius;
        var vertex = 0;

        for (var index = 1; index <= GuideSegments; index++)
        {
            float phase = Mathf.Tau * index / GuideSegments;
            Vector3 point = center + radius * new Vector3(Mathf.Cos(phase), Mathf.Sin(phase), 0);
            vertices[vertex++] = previous;
            vertices[vertex++] = point;

            if (index % (GuideSegments / GuideSides) == 0)
            {
                vertices[vertex++] = Vector3.Zero;
                vertices[vertex++] = point;
            }

            previous = point;
        }
    }

    private static void ApplyCone(SpotLight3D spot, float fov)
    {
        spot.SpotAngle = fov / 2;

        Span<Vector3> vertices = stackalloc Vector3[ConeVertices];
        FillCone(vertices, fov);
        var mesh = (ArrayMesh)spot.GetChild<MeshInstance3D>(0).Mesh;
        mesh.SurfaceUpdateVertexRegion(0, ArrowVertices * 3 * sizeof(float), MemoryMarshal.AsBytes(vertices));
    }

    private static void ApplyLight(Light3D light, PoserItem item, PoserItem? previous = null)
    {
        if (previous?.CastShadows != item.CastShadows)
            light.ShadowEnabled = item.CastShadows && GameSettings.ShadowsEnabled;

        if (previous?.LightColor != item.LightColor)
            light.LightColor = item.LightColor;

        if (previous?.Intensity != item.Intensity)
        {
            if (previous?.Intensity < 0 != item.Intensity < 0)
                light.LightNegative = item.Intensity < 0;

            light.LightEnergy = Mathf.Abs(item.Intensity);
        }

        if (previous?.LightRange == item.LightRange)
            return;

        if (light is SpotLight3D spot)
            spot.SpotRange = item.LightRange;
        else if (light is OmniLight3D point)
            point.OmniRange = item.LightRange;
    }

    private void UpdateAmbientLight()
    {
        _ambientDirty = false;
        double red = 0, green = 0, blue = 0;
        var authored = false;

        foreach (SceneEntry entry in _byId.Values)
        {
            PoserItem settings = entry.Item;

            if (settings.Kind != PoserItemKind.Light || settings.LightKind != PoserLightKind.Environment)
                continue;

            authored = true;

            if (!entry.Pivot.IsVisibleInTree())
                continue;

            Color color = settings.LightColor.SrgbToLinear();
            red += (double)color.R * settings.Intensity;
            green += (double)color.G * settings.Intensity;
            blue += (double)color.B * settings.Intensity;
        }

        double energy = Math.Max(0, Math.Max(red, Math.Max(green, blue)));
        Color tint = energy > 0 ? new Color((float)(Math.Max(red, 0) / energy), (float)(Math.Max(green, 0) / energy), (float)(Math.Max(blue, 0) / energy)) : Colors.White;
        Environment environment = _stage.World3D.Environment;
        environment.AmbientLightColor = tint.LinearToSrgb();
        environment.AmbientLightEnergy = authored ? (float)Math.Min(energy, float.MaxValue) : DefaultAmbientEnergy;
        Vector3 characterAmbient = authored ? new Vector3(tint.R, tint.G, tint.B) * (float)Math.Min(energy / DefaultAmbientEnergy, float.MaxValue) : Vector3.One;
        RenderingServer.GlobalShaderParameterSet(PoserAmbientLight, characterAmbient);

        if (!_playing)
            _previewPending = true;
    }

    private void LightInspector(PoserItem item)
    {
        var kind = new OptionButton
        {
            AccessibilityName = "Light type",
            CustomMinimumSize = new Vector2(0, CreatorScreen.CreatorControlHeight)
        };

        foreach (PoserLightKind type in Enum.GetValues<PoserLightKind>())
            kind.AddItem(type.ToString(), (int)type);

        kind.Select(kind.GetItemIndex((int)item.LightKind));
        _properties.AddChild(kind);
        kind.ItemSelected += ChangeKind;
        CreatorScreen.ColorControlRow lightColor = CreatorScreen.BuildColorField(_properties, "Light color", new CreatorScreen.ColorFieldBinding("Light color", item.LightColor, ChangeColor), OpenLightPicker);
        SpinBox intensity = SliderField("Intensity", item.Intensity, new NumberRange(0, MaximumIntensitySlider, .01, true), ChangeIntensity);
        AlignLightInputs(lightColor.Hex, intensity);

        if (item.LightKind != PoserLightKind.Environment)
        {
            var shadows = new CheckButton
            {
                Text = "Cast shadows",
                ButtonPressed = item.CastShadows,
                TooltipText = "Light shadows also require shadows to be enabled in graphics settings."
            };

            var row = new HBoxContainer();
            _properties.AddChild(row);
            shadows.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(shadows);
            shadows.Toggled += ChangeShadows;
        }

        if (item.LightKind is PoserLightKind.Spot or PoserLightKind.Point)
            Number("Range", item.LightRange, new NumberRange(.01, PoserItem.CameraFarDistance, .01), ChangeRange);

        if (item.LightKind == PoserLightKind.Spot)
            SliderField("Field of view", item.Fov, new NumberRange(PoserItem.MinimumFov, PoserItem.MaximumFov, .1), ChangeCone);

        void ChangeKind(long index)
        {
            EditItem(CurrentItem with
            {
                LightKind = (PoserLightKind)kind.GetItemId((int)index)
            });

            RefreshInspector();
        }

        void ChangeCone(double fov)
        {
            EditItem(CurrentItem with
            {
                Fov = (float)fov
            });
        }

        void ChangeShadows(bool enabled)
        {
            EditItem(CurrentItem with
            {
                CastShadows = enabled
            });
        }

        void ChangeRange(double distance)
        {
            EditItem(CurrentItem with
            {
                LightRange = (float)distance
            });
        }

        void ChangeColor(Color tint)
        {
            EditItem(CurrentItem with
            {
                LightColor = tint
            });
        }

        void ChangeIntensity(double amount)
        {
            EditItem(CurrentItem with
            {
                Intensity = (float)amount
            });
        }
    }

    private readonly record struct CameraLens(float Fov, float FocusDistance, float BlurStrength);
}