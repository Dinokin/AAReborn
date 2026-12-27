using Godot;
using static AAReborn.Content.Original.OriginalCampusRooms;
using static AAReborn.Rendering.CampusRoomArt;
using static Godot.Control;

namespace AAReborn.Rendering;

internal static class RoomBackdrop
{
    private const float RoomCameraFar = 10000;

    private static readonly CanvasItemMaterial RoomComposite = new()
    {
        BlendMode = CanvasItemMaterial.BlendModeEnum.PremultAlpha
    };

    internal static SubViewport CreateBackdropSnapshot(Node parent, int roomId)
    {
        var viewport = new SubViewport
        {
            Size = FrameSize,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Once,
            OwnWorld3D = true
        };

        parent.AddChild(viewport);

        var art = new CampusRoomArt();

        try
        {
            Control layers = Create(art, new RoomArtKey(roomId, false), null, true);
            viewport.AddChild(layers);
            viewport.Size = (Vector2I)layers.Size;
            // Release the source art after drawing, keeping only the captured texture.
            layers.TreeExiting += art.ClearRoomArt;
            RenderingServer.Singleton.Connect(RenderingServer.SignalName.FramePostDraw, new Callable(layers, Node.MethodName.QueueFree), (uint)GodotObject.ConnectFlags.OneShot);

            return viewport;
        }
        catch
        {
            art.ClearRoomArt();
            viewport.QueueFree();

            throw;
        }
    }

    internal static Control Create(CampusRoomArt art, RoomArtKey key, Action<Control>? bindLive, bool snapshot = false)
    {
        var layers = new Control
        {
            Name = "CampusBackdrop",
            MouseFilter = MouseFilterEnum.Ignore
        };

        try
        {
            if (!art.CampusRooms.Rooms.TryGetValue(key.RoomId, out Room? room))
            {
                RoomFrame home = AddPrivateBackdrop(art, layers, key.RoomId, key.Evening);

                if (snapshot)
                    layers.Size = home.PhotoSize;

                return layers;
            }

            RoomFrame frame = OriginalFrame;

            foreach (Backdrop backdrop in room.Backdrops)
            {
                if (backdrop.Mode == BackdropMode.Foreground || art.LoadBackdrop(backdrop.File, key.Evening) is not { } texture)
                    continue;

                frame = AddBackdrop(layers, backdrop, texture, frame);
            }

            if (snapshot)
                layers.Size = frame.PhotoSize;

            // 4F1850 retains the live ordinary-room pass behind the scene. Sharing
            // its viewport texture keeps moving background actors live; duplicating
            // their current meshes here freezes both movement and animation.
            if (bindLive is not null)
            {
                bindLive(layers);
            }
            else if (snapshot && room.Model.Length > 0 && art.LoadRoomArt(key, room)?.Geometry is { } geometry)
            {
                SubViewport viewport = AddViewport(layers, frame, frame.PhotoSize);
                viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
                Camera3D camera = MakeCamera(room.Camera);
                viewport.AddChild(camera);
                FitCamera(layers, camera, frame);
                viewport.AddChild(geometry.Duplicate());
            }

            foreach (Backdrop backdrop in room.Backdrops)
            {
                if (backdrop.Mode == BackdropMode.Foreground && art.LoadBackdrop(backdrop.File, key.Evening) is { } texture)
                    AddBackdrop(layers, backdrop, texture, frame);
            }

            return layers;
        }
        catch
        {
            layers.Free();

            throw;
        }
    }

    internal static RoomFrame AddPrivateBackdrop(CampusRoomArt art, Control backdropParent, int destination, bool evening)
    {
        RoomFrame frame = OriginalFrame;

        foreach (Backdrop backdrop in ReadPrivateBackdrops(destination))
        {
            if (art.LoadBackdrop(backdrop.File, evening) is not { } texture)
                continue;

            frame = AddBackdrop(backdropParent, backdrop, texture, frame);
        }

        return frame;
    }

    internal static RoomFrame AddBackdrop(Control parent, Backdrop backdrop, Texture2D texture, RoomFrame frame)
    {
        var image = new TextureRect
        {
            Name = Path.GetFileNameWithoutExtension(backdrop.File),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            Texture = texture,
            Position = backdrop.Bounds.Position,
            Size = backdrop.Bounds.Size,
            MouseFilter = MouseFilterEnum.Ignore
        };

        parent.AddChild(image);

        if (backdrop.Mode == BackdropMode.Base && backdrop.Bounds == new Rect2(Vector2.Zero, FrameSize))
        {
            RoomArtwork.ExtendArtwork(image);

            return ArtworkFrame(texture);
        }

        // Preserve the artwork's own layer alignment independently of the walking projection.
        RoomFrame overlay = new(frame.OverlaySource ?? frame.Source, frame.Width);

        // Wide foregrounds keep their inner edge fixed at the original overlap.
        float extra = backdrop.Bounds.Size.Y * texture.GetSize().Aspect() - backdrop.Bounds.Size.X;

        if (extra > 1 && (backdrop.Bounds.Position.X == 0 || backdrop.Bounds.End.X == FrameSize.X))
        {
            image.Size += new Vector2(extra, 0);

            if (backdrop.Bounds.Position.X == 0)
                image.Position -= new Vector2(backdrop.Bounds.End.X == FrameSize.X ? extra / 2 : extra, 0);
        }

        Rect2 bounds = new(image.Position, image.Size);
        parent.Resized += FitLayer;
        FitLayer();

        void FitLayer()
        {
            Rect2 fitted = overlay.Fit(parent.Size);
            Vector2 stretch = fitted.Size / RoomArtwork.Frame;
            image.Position = parent.Size / 2 + fitted.Position + bounds.Position * stretch;
            image.Size = bounds.Size * stretch;
        }

        if (backdrop.Mode == BackdropMode.Additive)
        {
            image.Material = new CanvasItemMaterial
            {
                BlendMode = CanvasItemMaterial.BlendModeEnum.Add
            };
        }
        else if (backdrop.Mode == BackdropMode.Foreground && extra > 1 && (backdrop.Bounds.Position.Y == 0 || backdrop.Bounds.End.Y == FrameSize.Y))
        {
            var edges = new ShaderMaterial
            {
                Shader = GD.Load<Shader>("res://game/shaders/ui/foreground_edges.gdshader")
            };

            edges.SetShaderParameter("height", bounds.Size.Y * overlay.Source.Size.Y / FrameSize.Y);
            edges.SetShaderParameter("extend_top", backdrop.Bounds.Position.Y == 0);
            edges.SetShaderParameter("extend_bottom", backdrop.Bounds.End.Y == FrameSize.Y);
            image.Material = edges;
        }

        return frame;
    }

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

    private static SubViewport AddViewport(Control parent, RoomFrame frame, Vector2I logicalSize)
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

    internal static void BindViewport(TextureRect viewportImage, SubViewport viewport)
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
            Near = RoomCameraNear,
            Far = RoomCameraFar,
            Fov = frame.Fov,
            KeepAspect = Camera3D.KeepAspectEnum.Height
        };

        camera.Transform = frame.Transform;

        return camera;
    }
}