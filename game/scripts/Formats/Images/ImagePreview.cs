using Godot;

namespace AAReborn.Formats.Images;

internal static class ImagePreview
{
    internal static Vector2I Fit(Vector2I size, Vector2 previewSize)
    {
        float scale = Math.Min(previewSize.X / size.X, previewSize.Y / size.Y);

        if (scale >= 1)
            return size;

        return (Vector2I)((Vector2)size * scale).Round().Max(Vector2.One);
    }

    internal static void Resize(Image image, Vector2I source, Vector2I target, Image.Interpolation interpolation)
    {
        while (source.X >= target.X * 2 && source.Y >= target.Y * 2)
        {
            image.ShrinkX2();
            source /= 2;
        }

        if (source != target)
            image.Resize(target.X, target.Y, interpolation);
    }
}