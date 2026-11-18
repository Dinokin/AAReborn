using System.Buffers.Binary;

internal static class WardrobeFile
{
    internal const int Offset = 0xa57;
    internal const int SlotCount = (int)WardrobeSlot.Club + 1;
    internal const int RecordSize = 91;
    internal const int Size = SlotCount * RecordSize;
    private const int LengthOffset = 4;
    private const int SocksOffset = 5;
    private const int IndoorShoesOffset = 6;
    private const int OutdoorShoesOffset = 7;
    private const int PaletteOffset = 8;
    private const int PatternOffset = 0x30;
    private const int OnePieceOffset = 0x48;
    private const int UnderwearOffset = 0x49;
    private const int SkirtOffset = 0x4a;
    private const int ShadowAdjustmentOffset = 0x4b;
    private const int SkirtFlagExemptStyle = 3;

    internal static ReadOnlySpan<byte> Read(RosterMember member)
    {
        if (member.Wardrobe is { } edited)
        {
            return edited;
        }

        var card = member.NativeCard ?? throw new InvalidDataException("Character card data is missing.");

        int wardrobeOffset = RosterCard.PreviewLength(card) + Offset;

        return card.AsSpan(wardrobeOffset, Size);
    }

    internal static int StyleId(ReadOnlySpan<byte> wardrobe, int useCase)
    {
        int recordOffset = useCase * RecordSize;
        var record = wardrobe.Slice(recordOffset, RecordSize);

        return BinaryPrimitives.ReadInt32LittleEndian(record);
    }

    internal static bool HasSkirt(RosterMember member, int useCase)
    {
        int slot = (uint)useCase < SlotCount ? useCase : SlotCount - 1;
        var wardrobe = Read(member);
        int style = StyleId(wardrobe, slot);
        if (member.Gender == 1 && (uint)style < 4)
        {
            return style == 0;
        }

        return wardrobe[slot * RecordSize + SkirtOffset] != 0;
    }

    internal static void SetStyle(Span<byte> record, OriginalWardrobeCatalog.Style style)
    {
        // The native style picker keeps the color palette and resets garment-specific selections.
        BinaryPrimitives.WriteInt32LittleEndian(record, style.Id);
        record[LengthOffset] = 0;
        record[SocksOffset] = style.Socks;
        record[IndoorShoesOffset] = style.IndoorShoes;
        record[OutdoorShoesOffset] = style.OutdoorShoes;
        record[OnePieceOffset] = style.OnePiece ? (byte)1 : (byte)0;
        record[UnderwearOffset] = style.Underwear ? (byte)1 : (byte)0;
        record[SkirtOffset] = style.Skirt && style.Id != SkirtFlagExemptStyle ? (byte)1 : (byte)0;
        ClearPatterns(record);
    }

    internal static void ResetPalette(Span<byte> record, byte[] palette)
    {
        var paletteDestination = record[PaletteOffset..];
        palette.CopyTo(paletteDestination);
        ClearPatterns(record);
    }

    private static void ClearPatterns(Span<byte> record)
    {
        record[PatternOffset..OnePieceOffset].Clear();
        record[ShadowAdjustmentOffset..].Clear();
    }
}
