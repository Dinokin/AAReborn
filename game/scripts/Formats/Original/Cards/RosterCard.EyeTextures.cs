using AAReborn.Characters.Appearance;

namespace AAReborn.Formats.Original.Cards;

public static partial class RosterCard
{
    private const int NativeEyeEnabledOffset = 0x454;
    private const int NativeHighlightEnabledOffset = 0x455;
    private const int NativeEyeNameOffset = 0x456;
    private const int NativeHighlightNameOffset = 0x55a;
    private const int NativeEyePathCount = 2;
    private const int NativeEyeNamesBytes = NativeNameBytes * NativeEyePathCount;

    internal static NativeEyeTexturePaths ReadEyeTexturePaths(ReadOnlySpan<byte> payload)
    {
        string? iris = payload[NativeEyeEnabledOffset] == 0 ? null : ReadCreatorText(payload.Slice(NativeEyeNameOffset, NativeNameBytes));
        string? highlight = payload[NativeHighlightEnabledOffset] == 0 ? null : ReadCreatorText(payload.Slice(NativeHighlightNameOffset, NativeNameBytes));

        return new NativeEyeTexturePaths(iris, highlight);
    }

    internal static void ProjectStyleEyeTextureNames(ReadOnlySpan<byte> styleNames, Span<byte> payload)
    {
        CopyInvertedEyeTextureNames(styleNames, payload.Slice(NativeEyeNameOffset, NativeEyeNamesBytes));
    }

    internal static void CaptureStyleEyeTextureNames(ReadOnlySpan<byte> payload, Span<byte> styleNames)
    {
        CopyInvertedEyeTextureNames(payload.Slice(NativeEyeNameOffset, NativeEyeNamesBytes), styleNames);
    }

    private static void CopyInvertedEyeTextureNames(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        // AUDS stores the live character buffers. AA2 inverts both buffers in its card payload.
        for (var index = 0; index < source.Length; index++)
            destination[index] = (byte)(source[index] ^ byte.MaxValue);
    }

    private static void WriteEyeTexturePaths(Span<byte> payload, NativeEyeTexturePaths edits)
    {
        if (edits.Iris is { } iris)
        {
            payload[NativeEyeEnabledOffset] = iris.Length > 0 ? (byte)1 : (byte)0;
            WriteCreatorText(payload.Slice(NativeEyeNameOffset, NativeNameBytes), iris);
        }

        if (edits.Highlight is { } highlight)
        {
            payload[NativeHighlightEnabledOffset] = highlight.Length > 0 ? (byte)1 : (byte)0;
            WriteCreatorText(payload.Slice(NativeHighlightNameOffset, NativeNameBytes), highlight);
        }
    }
}