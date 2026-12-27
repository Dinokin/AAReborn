using AAReborn.Characters;
using AAReborn.Formats;
using AAReborn.Formats.Original.Cards;
using Godot;

namespace AAReborn.Rendering.Characters;

internal static class CharacterCardImages
{
    internal static ImageTexture? PortraitTexture(CardPortrait portrait)
    {
        if (portrait.Png is { } png)
            return PngTexture(png);

        string encoded = portrait.Encoded;

        if (encoded.Length == 0)
            return null;

        byte[] portraitBytes = Marshalls.Base64ToRaw(encoded);

        return PngTexture(portraitBytes);
    }

    internal static ImageTexture? CoverTexture(byte[] bytes)
    {
        try
        {
            return PngTexture(bytes.AsSpan(0, RosterCard.PreviewLength(bytes)));
        }
        catch (InvalidDataException)
        {
            return PngTexture(bytes);
        }
    }

    internal static ImageTexture WebpPreview(byte[] bytes, Vector2 previewSize)
    {
        using var image = new Image();

        if (image.LoadWebpFromBuffer(bytes) != Error.Ok)
            throw new InvalidDataException("Invalid WebP preview.");

        Vector2I size = image.GetSize();
        CoverAnimation.ResizePreview(image, size, CoverAnimation.FitPreview(size, previewSize), Image.Interpolation.Lanczos);

        return ImageTexture.CreateFromImage(image);
    }

    internal static ImageTexture? PngTexture(ReadOnlySpan<byte> bytes)
    {
        if (!RosterCard.IsBoundedPng(bytes, int.MaxValue))
            return null;

        using var image = new Image();

        return image.LoadPngFromBuffer(bytes) == Error.Ok ? ImageTexture.CreateFromImage(image) : null;
    }
}