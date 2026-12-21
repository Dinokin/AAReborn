using Godot;

namespace AAReborn.Ui;

internal static class UiLayout
{
    // Cover conventional ultrawides without cropping away the floor on super-ultrawide displays.
    internal const float MaximumCoverAspect = 24f / 10;
    internal static readonly Vector2 Frame = new(1280, 720);

    internal static ControlInsets GameplayInsets(Window window, int desktopInset = 12)
    {
        if (!OS.HasFeature("mobile"))
            return new ControlInsets(desktopInset, desktopInset, desktopInset, desktopInset);

        const int side = 40;
        const int vertical = 28;
        Rect2I safe = DisplayServer.GetDisplaySafeArea();
        Vector2I farEdge = DisplayServer.ScreenGetSize() - safe.End;
        Vector2 scale = window.GetStretchTransform().Scale;
        Vector2 minimum = new(side, vertical);
        Vector2 start = (safe.Position / scale).Ceil().Max(minimum);
        Vector2 end = (farEdge / scale).Ceil().Max(minimum);

        return new ControlInsets(start.X, start.Y, end.X, end.Y);
    }

    internal static void CenterFrame(Control control)
    {
        control.Size = Frame;
        control.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.Center, Control.LayoutPresetMode.KeepSize);
    }

    internal static void ExtendArtwork(TextureRect image)
    {
        image.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        image.Resized += () => FitArtwork(image);
        FitArtwork(image);
    }

    internal static void FitArtwork(TextureRect image)
    {
        if (image.Texture is not { } texture)
            return;

        if (image.StretchMode == TextureRect.StretchModeEnum.KeepAspectCovered)
        {
            image.Material = null;

            return;
        }

        if (image.Material is not ShaderMaterial material)
        {
            material = new ShaderMaterial
            {
                Shader = GD.Load<Shader>("res://game/shaders/ui/artwork_edges.gdshader")
            };

            image.Material = material;
        }

        Vector2 art = ArtworkSize(texture.GetSize());
        ArtworkFit fit = FitRoom(image.Size, art.X);
        art *= fit.Zoom;
        Vector2 origin = (image.Size - art) / 2 + fit.Offset;
        material.SetShaderParameter("image_rect", new Vector4(origin.X, origin.Y, art.X, art.Y));
        material.SetShaderParameter("canvas", image.Size);
    }

    internal static ArtworkFit FitRoom(Vector2 canvas, float width)
    {
        if (width <= Frame.X)
            return new ArtworkFit(1, Vector2.Zero);

        float coverWidth = Mathf.Min(canvas.X, canvas.Y * MaximumCoverAspect);

        float zoom = Mathf.Max(canvas.Y / Frame.Y, coverWidth / width);
        float excessHeight = Mathf.Max(0, Frame.Y * zoom - canvas.Y);

        return new ArtworkFit(zoom, new Vector2(0, excessHeight / 2));
    }

    internal static Vector2 ArtworkSize(Vector2 pixels) => new(Mathf.Max(Frame.X, Frame.Y * pixels.Aspect()), Frame.Y);

    // Convert authored coordinates to margins from the chosen anchors, even when opened in a larger window.
    internal static void Anchor(Control control, Control.LayoutPreset preset)
    {
        control.SetAnchorsPreset(preset, true);
        control.OffsetLeft -= Frame.X * control.AnchorLeft;
        control.OffsetTop -= Frame.Y * control.AnchorTop;
        control.OffsetRight -= Frame.X * control.AnchorRight;
        control.OffsetBottom -= Frame.Y * control.AnchorBottom;
    }

    internal readonly record struct ControlInsets(float Left, float Top, float Right, float Bottom);

    internal readonly record struct ArtworkFit(float Zoom, Vector2 Offset);
}