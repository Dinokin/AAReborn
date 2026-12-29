using Godot;
using static AAReborn.Gameplay.Campus.OriginalCampusRooms;
using static AAReborn.Rendering.Rooms.CampusRoomArt;
using static AAReborn.Rendering.Rooms.RoomViewport;
using static Godot.Control;

namespace AAReborn.Rendering.Rooms;

internal static class RoomBackdrop
{
    internal static Control AddBackdropClip(Control parent)
    {
        var clip = new Control
        {
            MouseFilter = MouseFilterEnum.Ignore
        };

        parent.AddChild(clip);
        clip.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        return clip;
    }

    internal static void ClipBackdrop(Control backdrop, float coveredHeight)
    {
        // Godot rounds the clip position and height separately. Extend through the bottom pixel
        // even at fractional scales, and offset the child back to its original full rectangle.
        const int guard = 1;
        float top = Mathf.Max(0, Mathf.Floor(coveredHeight) - guard);
        float bottom = top > 0 ? guard : 0;
        Control clip = backdrop.GetParent<Control>();
        clip.ClipContents = top > 0;
        clip.OffsetTop = top;
        clip.OffsetBottom = bottom;
        backdrop.OffsetTop = -top;
        backdrop.OffsetBottom = -bottom;
    }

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

    internal static Control Create(CampusRoomArt art, RoomArtKey key, Action<Control, RoomArt>? bindLive, bool snapshot = false)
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
                RoomFrame home = AddPrivateBackdrop(art, layers, key);

                if (snapshot)
                    layers.Size = home.PhotoSize;

                return layers;
            }

            // Keep the live ordinary-room pass behind the encounter so background actors keep moving.
            if (bindLive is not null && art.LoadRoomArt(key, room) is { } current)
            {
                bindLive(layers, current);
                AddForegrounds(layers, current);

                return layers;
            }

            RoomFrame frame = RoomFrame.Original;

            foreach (Backdrop backdrop in room.Backdrops)
            {
                if (backdrop.Mode == BackdropMode.Foreground || art.LoadBackdrop(backdrop.File, key.Evening) is not { } texture)
                    continue;

                frame = AddBackdrop(layers, backdrop, texture, frame);
            }

            if (snapshot)
                layers.Size = frame.PhotoSize;

            if (snapshot && room.Model.Length > 0 && art.LoadRoomArt(key, room)?.Geometry is { } geometry)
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

    internal static bool AddForegrounds(Control parent, RoomArt art)
    {
        var hasForeground = false;

        foreach ((Backdrop backdrop, Texture2D texture) in art.Backdrops)
        {
            if (backdrop.Mode != BackdropMode.Foreground)
                continue;

            AddBackdrop(parent, backdrop, texture, art.Frame);
            hasForeground = true;
        }

        return hasForeground;
    }

    internal static TextureRect AddRoomImage(Control parent, RoomArt art, Control owner)
    {
        Texture2D? single = art.Background is null ? SingleBackground(art) : null;

        var material = new ShaderMaterial
        {
            Shader = GD.Load<Shader>(single is null ? "res://game/shaders/ui/room_composite.gdshader" : "res://game/shaders/ui/room_artwork.gdshader")
        };

        material.SetShaderParameter("room_scale", art.Frame.ProjectionScale);

        var image = new TextureRect
        {
            Name = "RoomGeometry",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore,
            Material = material
        };

        if (single is not null)
        {
            image.Texture = single;
            parent.AddChild(image);
            RoomArtwork.ExtendArtwork(image);
        }
        else
        {
            art.Background ??= CreateBackground(art, owner);
            BindBackground(image, art, owner);
            parent.AddChild(image);
            image.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        }

        return image;
    }

    private static Texture2D? SingleBackground(RoomArt art)
    {
        Texture2D? single = null;

        foreach ((Backdrop backdrop, Texture2D texture) in art.Backdrops)
        {
            if (backdrop.Mode == BackdropMode.Foreground)
                continue;

            if (single is not null || backdrop.Mode != BackdropMode.Base || backdrop.Bounds != new Rect2(Vector2.Zero, FrameSize))
                return null;

            single = texture;
        }

        return single;
    }

    private static SubViewport CreateBackground(RoomArt art, Control owner)
    {
        var viewport = new SubViewport
        {
            Disable3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled
        };

        var layers = new Control();
        viewport.AddChild(layers);
        RoomFrame frame = RoomFrame.Original;

        foreach ((Backdrop backdrop, Texture2D texture) in art.Backdrops)
        {
            if (backdrop.Mode != BackdropMode.Foreground)
                frame = AddBackdrop(layers, backdrop, texture, frame);
        }

        owner.AddChild(viewport);

        return viewport;
    }

    private static void BindBackground(TextureRect image, RoomArt art, Control owner)
    {
        SubViewport cached = art.Background!;
        Window window = owner.GetWindow();
        image.Texture = cached.GetTexture();
        image.TreeEntered += Attach;
        image.TreeExiting += Detach;

        void Attach()
        {
            art.BackgroundViews++;

            if (art.BackgroundViews != 1)
                return;

            art.ResizeBackground = Refresh;
            owner.Resized += art.ResizeBackground;
            window.SizeChanged += art.ResizeBackground;
            Refresh();
        }

        void Detach()
        {
            art.BackgroundViews--;

            if (art.BackgroundViews != 0)
                return;

            window.SizeChanged -= art.ResizeBackground;
            owner.Resized -= art.ResizeBackground;
            art.ResizeBackground = null;

            if (art.Background is null)
                cached.QueueFree();
        }

        void Refresh()
        {
            Vector2 canvas = owner.Size;

            if (canvas.X <= 0 || canvas.Y <= 0)
                return;

            Vector2I pixels = ViewportResolution.WindowPixels(window, canvas);
            Control layers = cached.GetChild<Control>(0);

            if (cached.Size == pixels && layers.Size == canvas)
                return;

            layers.Size = canvas;
            cached.Size = pixels;
            cached.GlobalCanvasTransform = Transform2D.Identity.Scaled(pixels / canvas);
            cached.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        }
    }

    internal static RoomFrame AddPrivateBackdrop(CampusRoomArt art, Control backdropParent, RoomArtKey key)
    {
        RoomFrame frame = RoomFrame.Original;

        foreach ((Backdrop backdrop, Texture2D texture) in art.LoadPrivateBackdrops(key))
            frame = AddBackdrop(backdropParent, backdrop, texture, frame);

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

            return RoomFrame.FromTexture(texture);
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
}