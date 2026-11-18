using System.Buffers.Binary;
using System.Text;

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
    private const int PaletteSize = 40;
    private const int PatternOffset = 0x30;
    private const int OnePieceOffset = 0x48;
    private const int UnderwearOffset = 0x49;
    private const int SkirtOffset = 0x4a;
    private const int ShadowAdjustmentOffset = 0x4b;
    private const int SkirtFlagExemptStyle = 3;
    private const int BaseStyleMinimumColumns = 17;
    private const int RegisteredStyleMinimumColumns = 21;
    private const int BaseEditablePartsColumn = 5;
    private const int RegisteredEditablePartsColumn = 9;
    private const int EditablePartCount = 10;
    private const byte DefaultSocksSelection = 1;
    private const byte AlternateSocksSelection = 5;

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

    internal static void SetStyle(Span<byte> record, Style style)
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

    internal static byte[]? DefaultPalette(bool male, int style)
    {
        global::System.FormattableString paletteNameFormat = $"{(male ? 'S' : 'A')}00_{style:D2}_00_00.color";
        var name = FormattableString.Invariant(paletteNameFormat);
        var assets = Assets.Instance;

        return (assets.ReadMember("jg2p01_00_00", name) ?? assets.ReadRegisteredMember("jg2p01_", name))
            is { Length: PaletteSize } palette ? palette : null;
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

    internal sealed record Style(
        int Id,
        string Pack,
        bool OnePiece,
        bool Skirt,
        bool Underwear,
        byte Socks,
        byte IndoorShoes,
        byte OutdoorShoes,
        int EditableParts,
        bool SelectableSocks);

    internal static List<Style> Styles(RosterMember member)
    {
        bool male = member.Gender == 0;
        var styles = new Dictionary<int, Style>();
        var assets = Assets.Instance;
        global::System.FormattableString styleTableNameFormat = $"jg2p_00_{member.Gender:D2}_02_00.lst";
        string baseTable = FormattableString.Invariant(styleTableNameFormat);
        byte[]? baseBytes = assets.ReadMember("jg2p00_00_00", baseTable);
        foreach (var row in Rows(baseBytes))
        {
            if (row.Length < BaseStyleMinimumColumns || !int.TryParse(row[1], out int id) || id < 0)
            {
                continue;
            }

            global::System.Collections.Generic.Dictionary<int, global::WardrobeFile.Style> baseStyleIndex = styles;
            int baseStyleId = id;
            bool onePiece = row[2] != "0";
            bool skirt = row[3] != "0";
            bool underwear = row[11] != "0";
            byte socks = Socks(row[4]);
            byte indoorShoes = Selection(row[15]);
            byte outdoorShoes = Selection(row[16]);
            int editableParts = Parts(row, BaseEditablePartsColumn);
            bool selectableSocks = row[4] == "1";
            global::WardrobeFile.Style baseStyle = new Style(
                id,
                "jg2p06_00_00",
                onePiece,
                skirt,
                underwear,
                socks,
                indoorShoes,
                outdoorShoes,
                editableParts,
                selectableSocks);
            baseStyleIndex.TryAdd(baseStyleId, baseStyle);
        }

        const string registry = "jg2p_00_00_00_00.lst";
        foreach (var pack in assets.MemberPacks("jg2p01_", registry))
        {
            byte[]? registeredBytes = assets.ReadMember(pack, registry);
            foreach (var row in Rows(registeredBytes))
            {
                if (row.Length < RegisteredStyleMinimumColumns || row[2] != (male ? "3" : "4") ||
                    !int.TryParse(row[1], out int id) || id < 0)
                {
                    continue;
                }

                global::System.Collections.Generic.Dictionary<int, global::WardrobeFile.Style> registeredStyleIndex = styles;
                int registeredStyleId = id;
                bool onePiece = row[6] != "0";
                bool skirt = row[7] != "0";
                bool underwear = row[15] != "0";
                byte socks = Socks(row[8]);
                byte indoorShoes = Selection(row[19]);
                byte outdoorShoes = Selection(row[20]);
                int editableParts = Parts(row, RegisteredEditablePartsColumn);
                bool selectableSocks = row[8] == "1";
                global::WardrobeFile.Style registeredStyle = new Style(
                    id,
                    pack,
                    onePiece,
                    skirt,
                    underwear,
                    socks,
                    indoorShoes,
                    outdoorShoes,
                    editableParts,
                    selectableSocks);
                registeredStyleIndex.TryAdd(registeredStyleId, registeredStyle);
            }
        }

        return styles.Values.ToList();
    }

    private static byte Socks(string socksToken)
    {
        return socksToken == "2" ? AlternateSocksSelection : DefaultSocksSelection;
    }

    private static byte Selection(string shoeSelectionToken)
    {
        return byte.TryParse(shoeSelectionToken, out byte selection) ? selection : (byte)0;
    }

    private static int Parts(string[] row, int firstPartColumn)
    {
        int mask = 0;
        for (int part = 0; part < EditablePartCount; part++)
        {
            if (row[firstPartColumn + part] != "0")
            {
                mask |= 1 << part;
            }
        }

        return mask;
    }

    private static IEnumerable<string[]> Rows(byte[]? bytes)
    {
        return bytes is null ? [] :
        Encoding.ASCII.GetString(bytes)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(
                row => row.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
