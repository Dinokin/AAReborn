using System.Buffers.Binary;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original;

namespace AAReborn.Formats.Reborn;

internal static class ClothingPresetFormat
{
    internal const int FileSize = 1 + WardrobeFile.RecordSize;
    private const int PresetHeaderBytes = 8;
    private const int PresetFlagsOffset = 9;
    private const int PresetPaletteOffset = 12;
    private const int PresetShadowOffset = 76;
    private const int RecordFlagsOffset = 0x48;
    private const int RecordShadowOffset = 0x4b;
    private const int RecordSkirtOffset = 0x4a;
    private const int MaleOnePieceStyle = 2;
    private const int FemaleSkirtStyleLimit = 4;

    internal static WardrobeOutfit? Decode(ReadOnlySpan<byte> packed, byte gender)
    {
        if (packed.Length != FileSize || gender > 1 || packed[0] != gender)
        {
            return null;
        }

        Span<byte> record = stackalloc byte[WardrobeFile.RecordSize];
        packed[1..PresetFlagsOffset].CopyTo(record);
        // Standalone presets put the three garment flags before the palette.
        var flags = packed[PresetFlagsOffset..PresetPaletteOffset];
        var flagsDestination = record[RecordFlagsOffset..];
        flags.CopyTo(flagsDestination);
        var palette = packed[PresetPaletteOffset..PresetShadowOffset];
        var paletteDestination = record[PresetHeaderBytes..];
        palette.CopyTo(paletteDestination);
        var shadows = packed[PresetShadowOffset..];
        var shadowDestination = record[RecordShadowOffset..];
        shadows.CopyTo(shadowDestination);

        int style = BinaryPrimitives.ReadInt32LittleEndian(record);
        if (gender == 0 && style == MaleOnePieceStyle)
        {
            record[RecordFlagsOffset] = 1;
        }

        if (gender == 1 && style < FemaleSkirtStyleLimit)
        {
            record[RecordSkirtOffset] = style == 0 ? (byte)1 : (byte)0;
        }

        return WardrobeFile.DecodeOutfit(record);
    }

    internal static byte[] Encode(WardrobeOutfit outfit, byte gender)
    {
        Span<byte> record = stackalloc byte[WardrobeFile.RecordSize];
        WardrobeFile.WriteOutfit(record, outfit);
        var packed = new byte[FileSize];
        packed[0] = gender;
        var header = record[..PresetHeaderBytes];
        var headerDestination = packed.AsSpan(1);
        header.CopyTo(headerDestination);
        var flags = record[RecordFlagsOffset..RecordShadowOffset];
        var flagsDestination = packed.AsSpan(PresetFlagsOffset);
        flags.CopyTo(flagsDestination);
        var palette = record[PresetHeaderBytes..RecordFlagsOffset];
        var paletteDestination = packed.AsSpan(PresetPaletteOffset);
        palette.CopyTo(paletteDestination);
        var shadows = record[RecordShadowOffset..];
        var shadowDestination = packed.AsSpan(PresetShadowOffset);
        shadows.CopyTo(shadowDestination);

        return packed;
    }
}
