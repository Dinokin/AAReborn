using Godot;

namespace AAReborn.Rendering.Rooms;

internal static class RoomArtwork
{
    // Cover conventional ultrawides without cropping away the floor on super-ultrawide displays.
    internal const float MaximumCoverAspect = 24f / 10;
    internal static readonly Vector2 Frame = new(1280, 720);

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

    internal readonly record struct ArtworkFit(float Zoom, Vector2 Offset);
}