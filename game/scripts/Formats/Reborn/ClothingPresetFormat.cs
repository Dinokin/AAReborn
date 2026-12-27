using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Formats.Reborn;

internal static class ClothingPresetFormat
{
    internal const int FileSize = 1 + WardrobeFormat.RecordSize;
    private const int PresetHeaderBytes = 8;
    private const int PresetFlagsOffset = 9;
    private const int PresetPaletteOffset = 12;
    private const int PresetShadowOffset = 76;
    private const int RecordFlagsOffset = 0x48;
    private const int RecordShadowOffset = 0x4b;

    internal static bool MatchesGender(ReadOnlySpan<byte> packed, byte gender) => packed.Length == FileSize && gender <= 1 && packed[0] == gender;

    internal static WardrobeOutfit? Decode(ReadOnlySpan<byte> packed, byte gender)
    {
        if (!MatchesGender(packed, gender))
            return null;

        Span<byte> record = stackalloc byte[WardrobeFormat.RecordSize];
        packed[1..PresetFlagsOffset].CopyTo(record);
        // Standalone presets put the three garment flags before the palette.
        ReadOnlySpan<byte> flags = packed[PresetFlagsOffset..PresetPaletteOffset];
        Span<byte> flagsDestination = record[RecordFlagsOffset..];
        flags.CopyTo(flagsDestination);
        ReadOnlySpan<byte> palette = packed[PresetPaletteOffset..PresetShadowOffset];
        Span<byte> paletteDestination = record[PresetHeaderBytes..];
        palette.CopyTo(paletteDestination);
        ReadOnlySpan<byte> shadows = packed[PresetShadowOffset..];
        Span<byte> shadowDestination = record[RecordShadowOffset..];
        shadows.CopyTo(shadowDestination);

        return WardrobeFormat.DecodeOutfit(record);
    }

    internal static byte[] Encode(WardrobeOutfit outfit, byte gender)
    {
        Span<byte> record = stackalloc byte[WardrobeFormat.RecordSize];
        WardrobeFormat.WriteOutfit(record, outfit);
        var packed = new byte[FileSize];
        packed[0] = gender;
        Span<byte> header = record[..PresetHeaderBytes];
        Span<byte> headerDestination = packed.AsSpan(1);
        header.CopyTo(headerDestination);
        Span<byte> flags = record[RecordFlagsOffset..RecordShadowOffset];
        Span<byte> flagsDestination = packed.AsSpan(PresetFlagsOffset);
        flags.CopyTo(flagsDestination);
        Span<byte> palette = record[PresetHeaderBytes..RecordFlagsOffset];
        Span<byte> paletteDestination = packed.AsSpan(PresetPaletteOffset);
        palette.CopyTo(paletteDestination);
        Span<byte> shadows = record[RecordShadowOffset..];
        Span<byte> shadowDestination = packed.AsSpan(PresetShadowOffset);
        shadows.CopyTo(shadowDestination);

        return packed;
    }
}