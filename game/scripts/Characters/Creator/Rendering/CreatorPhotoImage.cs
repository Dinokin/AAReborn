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
    internal Texture2D? Frame { get; init; }
    internal bool HasOverlay => Frame is not null || Badge != CoverBadgeCorner.None || CharacterName;
    internal uint NameColor { get; init; } = uint.MaxValue;
    internal static CoverStyle Default => new(CoverBadgeCorner.None, false, "");
}

internal static class CreatorPhotoImage
{
    // Transparent viewport pixels are premultiplied. PNG and Image.BlendRect expect straight alpha.
    internal static void RestoreStraightAlpha(Image image)
    {
        image.Convert(Image.Format.Rgba8);
        byte[] pixels = image.GetData();

        for (var offset = 0; offset < pixels.Length; offset += 4)
        {
            int alpha = pixels[offset + 3];

            if (alpha == byte.MaxValue)
                continue;

            for (int channel = offset; channel < offset + 3; channel++)
                pixels[channel] = alpha == 0 ? (byte)0 : (byte)Math.Min(byte.MaxValue, (pixels[channel] * byte.MaxValue + alpha / 2) / alpha);
        }

        image.SetData(image.GetWidth(), image.GetHeight(), false, Image.Format.Rgba8, pixels);
    }
}