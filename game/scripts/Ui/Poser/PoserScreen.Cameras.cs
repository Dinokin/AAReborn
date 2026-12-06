using AAReborn.Poser;
using AAReborn.Storage.Screenshots;
using AAReborn.Ui.Creator;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly SubViewport _shotView = new() { Name = "CameraPreviewViewport", RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
    private readonly Camera3D _shotCamera = new() { Far = 10000, Current = true, CullMask = CameraCullMask };
    private const uint CameraCullMask = ((1u << 20) - 1) & ~EditorLayer;
    private TextureRect? _previewImage;
    private Camera3D? _captureCamera;
    private bool _capturing;
    private bool _previewPending;
    private bool _drawingPreview;
    private bool _editorDrawSuspended;

    private void PrepareCameraPreview()
    {
        AddChild(_shotView);
        _shotView.World3D = _stage.World3D;
        _shotView.AddChild(_shotCamera);
    }

    private void PrepareStageDraw()
    {
        // AA2 alpha sorting changes mesh offsets in the shared world. Draw each view with its own ordering.
        _drawingPreview = !_drawingPreview && _previewPending && _previewImage is not null && _captureCamera is null;
        bool suspend = _captureCamera is not null || _drawingPreview;
        if (suspend != _editorDrawSuspended)
        {
            _stage.RenderTargetUpdateMode = suspend ? SubViewport.UpdateMode.Disabled : SubViewport.UpdateMode.WhenVisible;
            _editorDrawSuspended = suspend;
        }
        if (_drawingPreview)
        {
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
        Number("Field of view", item.Fov, new(1, 179, 0.1), ChangeLens);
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

        void ChangeHeight(double height)
        {
            EditItem(CurrentItem with { Output = CurrentItem.Output with { Y = (int)height } });
        }
    }

    private void UpdatePreview()
    {
        if (_selected?.Item is not { Kind: PoserItemKind.Camera } item || _previewImage is null)
        {
            _previewPending = false;
            return;
        }
        float fitScale = (float)EditorInspector.ContentWidth / Mathf.Max(item.Output.X, item.Output.Y);
        float scale = Mathf.Max(fitScale, (float)PoserItem.MinimumOutputDimension / Mathf.Min(item.Output.X, item.Output.Y));
        var size = new Vector2I(Mathf.RoundToInt(item.Output.X * scale), Mathf.RoundToInt(item.Output.Y * scale));
        _shotView.Size = size;
        _previewImage.CustomMinimumSize = new(0, Mathf.Max(1, Mathf.RoundToInt(item.Output.Y * fitScale)));
        _shotCamera.Transform = _selected.Pivot.GlobalTransform.Orthonormalized();
        _shotCamera.Fov = item.Fov;
        _previewPending = true;
    }

    private async void TakePhoto()
    {
        if (_capturing || _selected?.Item is not { Kind: PoserItemKind.Camera } item)
            return;

        _capturing = true;
        var capture = new SubViewport { World3D = _stage.World3D, Size = item.Output, RenderTargetUpdateMode = SubViewport.UpdateMode.Once };
        AddChild(capture);
        _captureCamera = new Camera3D { Transform = _selected.Pivot.GlobalTransform.Orthonormalized(), Fov = item.Fov, Far = _editor.Far, CullMask = CameraCullMask, Current = true };
        capture.AddChild(_captureCamera);
        try
        {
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
            if (IsInstanceValid(capture))
                capture.QueueFree();
        }
    }

    private void AddLight(Guid parent)
    {
        var item = new PoserItem { ParentId = parent, Kind = PoserItemKind.Light, Name = "Light", Position = new(0, 12, 4), Rotation = new(-45, 25, 0) };
        AddItem(item, LightVisual(item));
    }

    private static Light3D LightVisual(PoserItem item)
    {
        Light3D light = item.LightKind switch
        {
            PoserLightKind.Directional => new DirectionalLight3D(),
            PoserLightKind.Point => new OmniLight3D { OmniRange = 35 },
            _ => throw new InvalidDataException("Unknown light type.")
        };
        ApplyLight(light, item);
        var marker = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 0.28f, Height = 0.56f },
            Layers = EditorLayer,
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = Colors.LightYellow },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        light.AddChild(marker);

        return light;
    }

    private static void ApplyLight(Light3D light, PoserItem item)
    {
        light.LightColor = item.LightColor;
        light.LightEnergy = item.Intensity;
    }

    private void LightInspector(PoserItem item)
    {
        var kind = new OptionButton { AccessibilityName = "Light type", CustomMinimumSize = new(0, CreatorScreen.CreatorControlHeight) };
        kind.AddItem("Directional", (int)PoserLightKind.Directional);
        kind.AddItem("Point", (int)PoserLightKind.Point);
        kind.Select(kind.GetItemIndex((int)item.LightKind));
        _properties.AddChild(kind);
        kind.ItemSelected += ChangeKind;
        var color = new ColorPickerButton { Color = item.LightColor, Text = "Light color", EditAlpha = false, CustomMinimumSize = new(0, CreatorScreen.CreatorControlHeight) };
        _properties.AddChild(color);
        color.ColorChanged += ChangeColor;
        Number("Intensity", item.Intensity, new(0, 64, 0.05), ChangeIntensity);

        void ChangeKind(long index)
        {
            EditItem(CurrentItem with { LightKind = (PoserLightKind)kind.GetItemId((int)index) });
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
