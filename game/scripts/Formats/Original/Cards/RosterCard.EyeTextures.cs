using AAReborn.Characters.Appearance;

namespace AAReborn.Formats.Original.Cards;

public static partial class RosterCard
{
    private const int NativeEyeEnabledOffset = 0x454;
    private const int NativeHighlightEnabledOffset = 0x455;
    private const int NativeEyeNameOffset = 0x456;
    private const int NativeHighlightNameOffset = 0x55a;
    private const int NativeEyePathCount = 2;

    internal static NativeEyeTexturePaths ReadEyeTexturePaths(ReadOnlySpan<byte> payload)
    {
        var iris = payload[NativeEyeEnabledOffset] == 0 ? null : ReadCreatorText(payload.Slice(NativeEyeNameOffset, NativeNameBytes));
        var highlight = payload[NativeHighlightEnabledOffset] == 0 ? null : ReadCreatorText(payload.Slice(NativeHighlightNameOffset, NativeNameBytes));

        return new(iris, highlight);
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

    internal static void RestoreDisabledEyePaths(ReadOnlySpan<byte> original, Span<byte> payload)
    {
        // Native card saves open on the default style. Disabled eye buffers retain their imported padding.
        if (payload[NativeEyeEnabledOffset] == 0)
            original.Slice(NativeEyeNameOffset, NativeNameBytes).CopyTo(payload[NativeEyeNameOffset..]);

        if (payload[NativeHighlightEnabledOffset] == 0)
            original.Slice(NativeHighlightNameOffset, NativeNameBytes).CopyTo(payload[NativeHighlightNameOffset..]);
    }
}
