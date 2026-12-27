using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Ui;

internal static class PeriodCursor
{
    internal const int MaximumHue = 240;
    internal const float DegreesPerTurn = 360f;

    internal static Texture2D Create(Texture2D cursor, int hue)
    {
        using Image image = cursor.GetImage();
        float normalizedHue = hue / DegreesPerTurn;
        var tint = Color.FromHsv(normalizedHue, 1, 1);

        if (image.GetFormat() == Image.Format.Rgba8 && !image.HasMipmaps())
        {
            const int rgbaBytes = 4;
            const int rgbChannels = 3;
            using var mapped = new NativeRendering.ImagePixels(image);
            Span<byte> pixels = mapped.Pixels;

            for (var offset = 0; offset < pixels.Length; offset += rgbaBytes)
            {
                for (var channel = 0; channel < rgbChannels; channel++)
                {
                    float tinted = pixels[offset + channel] / (float)byte.MaxValue * tint[channel];
                    pixels[offset + channel] = (byte)(tinted * byte.MaxValue + 0.5f);
                }
            }
        }
        else
        {
            int width = image.GetWidth();
            int height = image.GetHeight();

            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                    image.SetPixel(x, y, image.GetPixel(x, y) * tint);
            }
        }

        return ImageTexture.CreateFromImage(image);
    }
}