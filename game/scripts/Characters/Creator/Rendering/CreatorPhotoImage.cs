using AAReborn.Characters.Rendering.Shared;
using Godot;

namespace AAReborn.Characters.Creator.Rendering;

internal enum CoverBadgeCorner : byte
{
    None = 0,
    TopLeft = 1,
    TopRight = 2,
    BottomLeft = 3,
    BottomRight = 4
}

internal readonly record struct CoverStyle(CoverBadgeCorner Badge, bool CharacterName, string Font)
{
    internal const int DefaultSize = 25;
    internal const int DefaultRotation = -10;
    internal int NameSize { get; init; } = DefaultSize;
    internal Vector2I Position { get; init; } = new(16, 220);
    internal int Rotation { get; init; } = DefaultRotation;
    internal bool HasOverlay => Badge != CoverBadgeCorner.None || CharacterName;
    internal uint NameColor { get; init; } = uint.MaxValue;
    internal static CoverStyle Default => new(CoverBadgeCorner.None, false, "");
}

internal static class CreatorPhotoImage
{
    internal static byte[] Import(Image image, bool portrait)
    {
        Vector2I output = portrait ? CreatorCardRenderer.PortraitOutputSize : CreatorCardRenderer.CoverOutputSize;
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
        Vector2I output = portrait ? CreatorCardRenderer.PortraitOutputSize : CreatorCardRenderer.CoverOutputSize;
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
        using var mapped = new NativeFace.ImagePixels(image);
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