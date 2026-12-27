using AAReborn.AssetLoading;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Rendering.Poser.Actors;
using AAReborn.Settings;
using AAReborn.Storage.Images;
using AAReborn.Ui.Editors;
using Godot;
using EditorInspector = AAReborn.Ui.Editors.EditorInspector;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private const uint CameraCullMask = ((1u << 20) - 1) & ~EditorLayer;
    private const double AnimatedPreviewInterval = 1.0 / 12;
    private const float MaximumIntensitySlider = 1000;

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
        VBoxContainer content = EditorDialogs.PopulateEditorPopover(overlay, _inspector, new Vector2(EditorColorControls.ColorPopoverWidth, 0), _inspector.GlobalPosition.Y - GlobalPosition.Y);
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
        GameSettings.ApplyAntialiasing(viewport, GameSettings.Instance.ActiveAntialiasing);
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
            item = item.RelativeTo(parent, _scene.Items[parent].Pivot.GlobalTransform.AffineInverse() * _editor.GlobalTransform);

        AddItem(item);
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
            ScreenshotFile.SavedImage result = ScreenshotFile.Save(image, Assets.Files);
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
        var captureHolds = new List<PoserCharacter>(_scene.Characters.Count);

        if (playing)
            _clock.Soundtrack.Stop();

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
            PoserCamera.ApplyCameraLens(_captureCamera, camera.Item, ref captureLens);
        }

        capture.AddChild(_captureCamera);

        try
        {
            // Editing or replacing a still can leave just that character live while playback is paused.
            _scene.HoldPhysics(true, captureHolds);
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
                    actor.HoldPhysics(false);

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

        AddItem(item);
    }

    private void UpdateAmbientLight()
    {
        _ambientDirty = false;
        PoserLighting.ApplyAmbient(_scene.Items, _stage.World3D.Environment);

        if (!_playing)
            _previewPending = true;
    }

    private void LightInspector(PoserItem item)
    {
        var kind = new OptionButton
        {
            AccessibilityName = "Light type",
            CustomMinimumSize = new Vector2(0, EditorTheme.EditorControlHeight)
        };

        foreach (PoserLightKind type in Enum.GetValues<PoserLightKind>())
            kind.AddItem(type.ToString(), (int)type);

        kind.Select(kind.GetItemIndex((int)item.LightKind));
        _properties.AddChild(kind);
        kind.ItemSelected += ChangeKind;
        EditorColorControls.ColorControlRow lightColor = EditorColorControls.BuildColorField(_properties, "Light color", new EditorColorControls.ColorFieldBinding("Light color", item.LightColor, ChangeColor), OpenLightPicker);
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
}