using AAReborn.AssetLoading;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Rendering.Poser.Actors;
using AAReborn.Storage.Images;
using Godot;
using EditorInspector = AAReborn.Ui.Editors.EditorInspector;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private const uint CameraCullMask = ((1u << 20) - 1) & ~EditorLayer;
    private const double AnimatedPreviewInterval = 1.0 / 12;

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

    private Camera3D? _captureCamera;
    private bool _capturing;
    private bool _drawingPreview;
    private bool _editorDrawSuspended;
    private double _previewElapsed;
    private TextureRect? _previewImage;
    private CameraLens? _previewLens;
    private bool _previewPending;
    private bool _resumeAfterCapture;

    private void PrepareCameraPreview()
    {
        AddChild(_shotView);
        _shotView.World3D = _stage.World3D;
        _shotView.AddChild(_shotCamera);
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

    private void SnapControls(PoserCharacter actor)
    {
        var row = new HBoxContainer();
        _properties.AddChild(row);
        OptionButton picker = TargetPicker(row, "Camera to snap");
        picker.AddItem("Viewport");
        List<SceneEntry> cameras = [];

        foreach (SceneEntry candidate in _scene.Items.Values)
        {
            if (candidate.Item.Kind != PoserItemKind.Camera)
                continue;

            cameras.Add(candidate);
            picker.AddItem(candidate.Item.Name);
        }

        Command(row, "Snap to bone", Snap);

        void Snap()
        {
            SnapToBone(actor, picker.Selected == 0 ? null : cameras[picker.Selected - 1]);
        }
    }

    private void SnapToBone(PoserCharacter actor, SceneEntry? camera)
    {
        if (actor.BoneTransform(actor.SelectedJoint) is not { } joint)
            return;

        const float halfHeight = 1.5f;
        float fov = camera?.Item.Fov ?? _editor.Fov;
        Basis axes = (camera?.Pivot.GlobalBasis ?? _editor.GlobalBasis).Orthonormalized();
        Vector3 position = joint.Origin + axes.Z * (halfHeight / Mathf.Tan(Mathf.DegToRad(fov) / 2));

        if (camera is null)
        {
            if (_watchCamera)
                WatchPerformance(false);

            _editor.GlobalPosition = position;
            PresentGizmo();
        }
        else
        {
            Vector3 local = camera.Pivot.GetParent() is Node3D parent ? parent.ToLocal(position) : position;

            EditItem(camera.Item with
            {
                Position = local
            });
        }
    }
}