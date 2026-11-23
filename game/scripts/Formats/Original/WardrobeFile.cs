using System.Buffers.Binary;
using System.Collections.Immutable;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Formats.Original;

internal static class WardrobeFile
{
    internal const int Offset = 0xa57;
    internal const int SlotCount = CharacterAppearanceState.OutfitSlotCount;
    internal const int RecordSize = 91;
    internal const int Size = SlotCount * RecordSize;
    internal const int PaletteSize = WardrobeOutfit.PaletteColorCount * sizeof(uint);
    private const int LengthOffset = 4;
    private const int SocksOffset = 5;
    private const int IndoorShoesOffset = 6;
    private const int OutdoorShoesOffset = 7;
    private const int PaletteOffset = 8;
    private const int OnePieceOffset = 0x48;
    private const int UnderwearOffset = 0x49;
    private const int SkirtOffset = 0x4a;
    private const int PatternOffset = 0x30;
    private const int ShirtPatternOffset = 0x34;
    private const int HueOffset = 0x38;
    private const int LightnessOffset = 0x3c;
    private const int ShadowHueOffset = 0x4b;
    private const int ShadowLightnessOffset = 0x4f;
    private const int ShirtAdjustmentOffset = 8;

    internal static WardrobeOutfit[] Read(RosterMember member)
    {
        return member.Wardrobe?.ToArray() ?? Decode(NativeWardrobe(member));
    }

    internal static WardrobeOutfit ReadOutfit(RosterMember member, WardrobeSlot slot)
    {
        return DecodeOutfit(NativeWardrobe(member).Slice((int)slot * RecordSize, RecordSize));
    }

    private static ReadOnlySpan<byte> NativeWardrobe(RosterMember member)
    {
        byte[] card = member.NativeCard ?? throw new InvalidDataException("Character card data is missing.");
        int wardrobeOffset = RosterCard.PreviewLength(card) + Offset;

        return card.AsSpan(wardrobeOffset, Size);
    }

    internal static WardrobeOutfit[] Decode(ReadOnlySpan<byte> records)
    {
        var outfits = new WardrobeOutfit[SlotCount];
        for (int slot = 0; slot < outfits.Length; slot++)
            outfits[slot] = DecodeOutfit(records.Slice(slot * RecordSize, RecordSize));

        return outfits;
    }

    internal static WardrobeOutfit DecodeOutfit(ReadOnlySpan<byte> record)
    {
        return new WardrobeOutfit
        {
            Style = BinaryPrimitives.ReadInt32LittleEndian(record),
            SkirtLength = record[LengthOffset],
            Socks = record[SocksOffset],
            IndoorShoes = record[IndoorShoesOffset],
            OutdoorShoes = record[OutdoorShoesOffset],
            Palette = ReadPalette(record.Slice(PaletteOffset, PaletteSize)),
            SkirtPattern = ReadPattern(record, skirt: true),
            UnderwearPattern = ReadPattern(record, skirt: false),
            OnePieceFlag = record[OnePieceOffset],
            UnderwearFlag = record[UnderwearOffset],
            SkirtFlag = record[SkirtOffset]
        };
    }

    internal static ImmutableArray<uint> ReadPalette(ReadOnlySpan<byte> palette)
    {
        var colors = ImmutableArray.CreateBuilder<uint>(WardrobeOutfit.PaletteColorCount);
        for (int colorOffset = 0; colorOffset < PaletteSize; colorOffset += sizeof(uint))
            colors.Add(BinaryPrimitives.ReadUInt32LittleEndian(palette[colorOffset..]));

        return colors.MoveToImmutable();
    }

    internal static void Encode(WardrobeOutfit[] outfits, Span<byte> records)
    {
        for (int slot = 0; slot < outfits.Length; slot++)
            WriteOutfit(records.Slice(slot * RecordSize, RecordSize), outfits[slot]);
    }

    internal static void WriteOutfit(Span<byte> record, WardrobeOutfit outfit)
    {
        BinaryPrimitives.WriteInt32LittleEndian(record, outfit.Style);
        record[LengthOffset] = outfit.SkirtLength;
        record[SocksOffset] = outfit.Socks;
        record[IndoorShoesOffset] = outfit.IndoorShoes;
        record[OutdoorShoesOffset] = outfit.OutdoorShoes;
        for (int part = 0; part < outfit.Palette.Length; part++)
            BinaryPrimitives.WriteUInt32LittleEndian(record[(PaletteOffset + part * sizeof(uint))..], outfit.Palette[part]);

        WritePattern(record, skirt: true, outfit.SkirtPattern);
        WritePattern(record, skirt: false, outfit.UnderwearPattern);
        record[OnePieceOffset] = outfit.OnePieceFlag;
        record[UnderwearOffset] = outfit.UnderwearFlag;
        record[SkirtOffset] = outfit.SkirtFlag;
    }

    internal static WardrobePattern ReadPattern(ReadOnlySpan<byte> record, bool skirt)
    {
        int adjustmentOffset = skirt ? 0 : ShirtAdjustmentOffset;
        int patternOffset = skirt ? PatternOffset : ShirtPatternOffset;
        var pattern = record[patternOffset..];
        int id = BinaryPrimitives.ReadInt32LittleEndian(pattern);
        var hueBytes = record[(HueOffset + adjustmentOffset)..];
        int hue = BinaryPrimitives.ReadInt32LittleEndian(hueBytes);
        var lightnessBytes = record[(LightnessOffset + adjustmentOffset)..];
        int lightness = BinaryPrimitives.ReadInt32LittleEndian(lightnessBytes);
        var shadowHueBytes = record[(ShadowHueOffset + adjustmentOffset)..];
        int shadowHue = BinaryPrimitives.ReadInt32LittleEndian(shadowHueBytes);
        var shadowLightnessBytes = record[(ShadowLightnessOffset + adjustmentOffset)..];
        int shadowLightness = BinaryPrimitives.ReadInt32LittleEndian(shadowLightnessBytes);

        return new WardrobePattern(
            id,
            hue,
            lightness,
            shadowHue,
            shadowLightness);
    }

    internal static void WritePattern(Span<byte> record, bool skirt, WardrobePattern patternSettings)
    {
        // The card stores both texture adjustments before the selection flags and both shadow adjustments after.
        int adjustmentOffset = skirt ? 0 : ShirtAdjustmentOffset;
        int patternOffset = skirt ? PatternOffset : ShirtPatternOffset;
        var pattern = record[patternOffset..];
        BinaryPrimitives.WriteInt32LittleEndian(pattern, patternSettings.Id);
        var hue = record[(HueOffset + adjustmentOffset)..];
        BinaryPrimitives.WriteInt32LittleEndian(hue, patternSettings.Hue);
        var lightness = record[(LightnessOffset + adjustmentOffset)..];
        BinaryPrimitives.WriteInt32LittleEndian(lightness, patternSettings.Lightness);
        var shadowHue = record[(ShadowHueOffset + adjustmentOffset)..];
        BinaryPrimitives.WriteInt32LittleEndian(shadowHue, patternSettings.ShadowHue);
        var shadowLightness = record[(ShadowLightnessOffset + adjustmentOffset)..];
        BinaryPrimitives.WriteInt32LittleEndian(shadowLightness, patternSettings.ShadowLightness);
    }
}
