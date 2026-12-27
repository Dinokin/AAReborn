using AAReborn.Gameplay.Campus;
using Godot;
using static AAReborn.Gameplay.Campus.OriginalCampusRooms;
using static Godot.Control;

namespace AAReborn.Rendering.Rooms;

internal static class RoomViewport
{
    private const float RoomCameraFar = 10000;

    private static readonly CanvasItemMaterial RoomComposite = new()
    {
        BlendMode = CanvasItemMaterial.BlendModeEnum.PremultAlpha
    };

    internal static void FitCamera(Control layers, Camera3D camera, RoomFrame frame)
    {
        float nearHeight = 2 * camera.Near * Mathf.Tan(Mathf.DegToRad(camera.Fov) / 2);
        layers.Resized += Resize;
        Resize();

        void Resize()
        {
            if (layers.Size.Y <= 0)
                return;

            Rect2 fitted = frame.Fit(layers.Size);
            float unitsPerPixel = nearHeight / fitted.Size.Y;
            Vector2 offset = fitted.GetCenter() * new Vector2(-unitsPerPixel * frame.ViewportWidthFactor, unitsPerPixel);

            float height = unitsPerPixel * layers.Size.Y * frame.ProjectionScale.Y;

            if (offset == Vector2.Zero)
                camera.SetPerspective(Mathf.RadToDeg(2 * Mathf.Atan(height / (2 * camera.Near))), camera.Near, camera.Far);
            else
                camera.SetFrustum(height, offset, camera.Near, camera.Far);
        }
    }

    internal static SubViewport AddViewport(Control parent, RoomFrame frame, Vector2I logicalSize)
    {
        TextureRect image = AddViewportImage(parent, frame);
        SubViewport viewport = CreateViewport();
        image.AddChild(viewport);
        ViewportResolution.FitWindow(viewport, logicalSize);
        BindViewport(image, viewport);

        return viewport;
    }

    internal static TextureRect AddViewportImage(Control parent, RoomFrame frame, string name = "RoomGeometry")
    {
        Vector2 margin = (Vector2.One - frame.ProjectionScale) / 2;

        var viewportImage = new TextureRect
        {
            Name = name,
            Material = RoomComposite,
            AnchorLeft = margin.X,
            AnchorRight = 1 - margin.X,
            AnchorTop = margin.Y,
            AnchorBottom = 1 - margin.Y,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore
        };

        parent.AddChild(viewportImage);

        return viewportImage;
    }

    internal static SubViewport CreateViewport() => new()
    {
        Size = FrameSize,
        OwnWorld3D = true,
        TransparentBg = true,
        RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible
    };

    private static void BindViewport(TextureRect viewportImage, SubViewport viewport)
    {
        viewportImage.Texture = viewport.GetTexture();
        viewportImage.VisibilityChanged += RefreshViewportUpdateMode;

        void RefreshViewportUpdateMode()
        {
            // WhenVisible waits until the texture has been sampled, leaving the first room frame undrawn.
            viewport.RenderTargetUpdateMode = viewportImage.IsVisibleInTree() ? SubViewport.UpdateMode.WhenParentVisible : SubViewport.UpdateMode.WhenVisible;
        }
    }

    internal static Camera3D MakeCamera(float[] cameraValues)
    {
        var frame = new RoomCameraFrame(cameraValues);

        var camera = new Camera3D
        {
            Name = "RoomCamera",
            Current = true,
            Near = RoomCameraFrame.Near,
            Far = RoomCameraFar,
            Fov = frame.Fov,
            KeepAspect = Camera3D.KeepAspectEnum.Height
        };

        camera.Transform = frame.Transform;

        return camera;
    }
}