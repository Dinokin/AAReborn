using AAReborn.Formats.Original.Cards;
using Godot;

namespace AAReborn.Characters.Rendering;

internal static class CharacterCardImages
{
    internal static Texture2D? CoverTexture(RosterMember member) => member.NativeCard is { } bytes ? PngTexture(bytes) : null;

    internal static ImageTexture? PortraitTexture(string encoded)
    {
        if (encoded.Length == 0)
            return null;

        byte[] portraitBytes = Marshalls.Base64ToRaw(encoded);

        return PngTexture(portraitBytes);
    }

    private static ImageTexture? PngTexture(byte[] bytes)
    {
        if (!RosterCard.IsBoundedPng(bytes, int.MaxValue))
            return null;

        using var image = new Image();

        return image.LoadPngFromBuffer(bytes) == Error.Ok ? ImageTexture.CreateFromImage(image) : null;
    }
}