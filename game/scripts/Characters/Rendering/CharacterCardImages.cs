using Godot;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Characters.Rendering;

internal sealed record CharacterRenderCard(RosterMember Member)
{
    internal bool PreserveModuleDecalLayers { get; init; }
    internal bool PreserveModuleSkirtBranches { get; init; }
}

internal static class CharacterCardImages
{
    private const int MaximumCoverDimension = 1024;

    internal static Texture2D? CoverTexture(RosterMember member)
    {
        return member.NativeCard is { } bytes ? PngTexture(bytes, MaximumCoverDimension) : null;
    }

    internal static ImageTexture? PortraitTexture(string encoded)
    {
        if (encoded.Length == 0)
        {
            return null;
        }

        byte[] portraitBytes = Marshalls.Base64ToRaw(encoded);

        return PngTexture(portraitBytes, RosterCard.MaximumPortraitDimension);
    }

    private static ImageTexture? PngTexture(byte[] bytes, int maxDimension)
    {
        if (!RosterCard.IsBoundedPng(bytes, maxDimension))
        {
            return null;
        }

        using var image = new Image();

        return image.LoadPngFromBuffer(bytes) == Error.Ok ? ImageTexture.CreateFromImage(image) : null;
    }
}
