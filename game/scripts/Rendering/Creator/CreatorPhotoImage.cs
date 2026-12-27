using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Rendering.Creator;

internal static class CreatorPhotoImage
{
    private const int BlankPreviewDimension = 1;
    internal static readonly Vector2I CoverOutputSize = new(200, 300);
    internal static readonly Vector2I PortraitOutputSize = new(74, 90);

    internal static Vector2I OutputSize(bool portrait) => portrait ? PortraitOutputSize : CoverOutputSize;

    internal static byte[] BlankPreview()
    {
        using var image = Image.CreateEmpty(BlankPreviewDimension, BlankPreviewDimension, false, Image.Format.Rgba8);
        var background = new Color(0.2f, 0.23f, 0.28f);
        image.Fill(background);

        return image.SavePngToBuffer();
    }

    internal static byte[] Import(Image image, bool portrait)
    {
        Vector2I output = OutputSize(portrait);
        Vector2I dimensions = image.GetSize();
        float scale = Math.Min((float)output.X / dimensions.X, (float)output.Y / dimensions.Y);
        var fitted = new Vector2I(Math.Max(1, Mathf.RoundToInt(dimensions.X * scale)), Math.Max(1, Mathf.RoundToInt(dimensions.Y * scale)));
        image.Resize(fitted.X, fitted.Y, Image.Interpolation.Lanczos);

        if (fitted == output)
            return image.SavePngToBuffer();

        image.Convert(Image.Format.Rgba8);
        using var canvas = Image.CreateEmpty(output.X, output.Y, false, Image.Format.Rgba8);
        canvas.Fill(Colors.Transparent);
        canvas.BlitRect(image, new Rect2I(Vector2I.Zero, fitted), (output - fitted) / 2);

        return canvas.SavePngToBuffer();
    }

    internal static byte[] Crop(Image screen, Rect2I region, bool portrait, bool transparent)
    {
        using Image photo = screen.GetRegion(region);
        Vector2I output = OutputSize(portrait);
        photo.Resize(output.X, output.Y, Image.Interpolation.Lanczos);

        if (transparent)
            RestoreStraightAlpha(photo);

        return photo.SavePngToBuffer();
    }

    // Transparent viewport pixels are premultiplied. PNG and Image.BlendRect expect straight alpha.
    internal static void RestoreStraightAlpha(Image image)
    {
        image.ClearMipmaps();
        image.Convert(Image.Format.Rgba8);
        using var mapped = new NativeRendering.ImagePixels(image);
        Span<byte> pixels = mapped.Pixels;

        for (var offset = 0; offset < pixels.Length; offset += 4)
        {
            int alpha = pixels[offset + 3];

            if (alpha == byte.MaxValue)
                continue;

            for (int channel = offset; channel < offset + 3; channel++)
                pixels[channel] = alpha == 0 ? (byte)0 : (byte)Math.Min(byte.MaxValue, (pixels[channel] * byte.MaxValue + alpha / 2) / alpha);
        }
    }
}