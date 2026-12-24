using AAReborn.Formats.Original.Cards;
using Godot;

namespace AAReborn.Characters.Rendering;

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

    internal static ImageTexture? PngTexture(ReadOnlySpan<byte> bytes)
    {
        if (!RosterCard.IsBoundedPng(bytes, int.MaxValue))
            return null;

        using var image = new Image();

        return image.LoadPngFromBuffer(bytes) == Error.Ok ? ImageTexture.CreateFromImage(image) : null;
    }
}