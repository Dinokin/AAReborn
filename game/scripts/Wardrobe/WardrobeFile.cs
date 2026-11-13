using System.Buffers.Binary;
using System.Text;

internal static class WardrobeFile
{
    internal const int Offset = 0xa57;
    internal const int SlotCount = (int)WardrobeSlot.Club + 1;
    internal const int RecordSize = 91;
    internal const int Size = SlotCount * RecordSize;

    internal static ReadOnlySpan<byte> Read(RosterMember member)
    {
        if (member.Wardrobe is { } edited)
        {
            return edited;
        }

        var card = member.NativeCard ?? throw new InvalidDataException("Character card data is missing.");

        return card.AsSpan(RosterCard.PreviewLength(card) + Offset, Size);
    }

    internal static int StyleId(ReadOnlySpan<byte> wardrobe, int useCase)
    {
        int offset = useCase * RecordSize;
        var record = wardrobe.Slice(offset, RecordSize);

        return BinaryPrimitives.ReadInt32LittleEndian(record);
    }

    internal static void SetStyle(Span<byte> record, Style style)
    {
        // The native style picker keeps the color palette and resets garment-specific selections.
        BinaryPrimitives.WriteInt32LittleEndian(record, style.Id);
        record[4] = 0;
        record[5] = style.Socks;
        record[6] = style.IndoorShoes;
        record[7] = style.OutdoorShoes;
        record[0x48] = style.OnePiece ? (byte)1 : (byte)0;
        record[0x49] = style.Underwear ? (byte)1 : (byte)0;
        record[0x4a] = style.Skirt && style.Id != 3 ? (byte)1 : (byte)0;
        ClearPatterns(record);
    }

    internal static byte[]? DefaultPalette(bool male, int style)
    {
        var name = FormattableString.Invariant($"{(male ? 'S' : 'A')}00_{style:D2}_00_00.color");
        var assets = Assets.Instance;

        return (assets.ReadMember("jg2p01_00_00", name) ?? assets.ReadRegisteredMember("jg2p01_", name))
            is { Length: 40 } palette ? palette : null;
    }

    internal static void ResetPalette(Span<byte> record, byte[] palette)
    {
        palette.CopyTo(record[8..]);
        ClearPatterns(record);
    }

    private static void ClearPatterns(Span<byte> record)
    {
        record[0x30..0x48].Clear();
        record[0x4b..].Clear();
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
        string baseTable = FormattableString.Invariant($"jg2p_00_{member.Gender:D2}_02_00.lst");
        foreach (var row in Rows(assets.ReadMember("jg2p00_00_00", baseTable)))
        {
            if (row.Length < 17 || !int.TryParse(row[1], out int id) || id < 0)
            {
                continue;
            }

            styles.TryAdd(id, new Style(
                id,
                "jg2p06_00_00",
                row[2] != "0",
                row[3] != "0",
                row[11] != "0",
                Socks(row[4]),
                Selection(row[15]),
                Selection(row[16]),
                Parts(row, 5),
                row[4] == "1"));
        }

        const string registry = "jg2p_00_00_00_00.lst";
        foreach (var pack in assets.MemberPacks("jg2p01_", registry))
        {
            foreach (var row in Rows(assets.ReadMember(pack, registry)))
            {
                if (row.Length < 21 || row[2] != (male ? "3" : "4") ||
                    !int.TryParse(row[1], out int id) || id < 0)
                {
                    continue;
                }

                styles.TryAdd(id, new Style(
                    id,
                    pack,
                    row[6] != "0",
                    row[7] != "0",
                    row[15] != "0",
                    Socks(row[8]),
                    Selection(row[19]),
                    Selection(row[20]),
                    Parts(row, 9),
                    row[8] == "1"));
            }
        }

        return styles.Values.ToList();
    }

    private static byte Socks(string value)
    {
        return value == "2" ? (byte)5 : (byte)1;
    }

    private static byte Selection(string value)
    {
        return byte.TryParse(value, out byte selection) ? selection : (byte)0;
    }

    private static int Parts(string[] row, int start)
    {
        int mask = 0;
        for (int part = 0; part < 10; part++)
        {
            if (row[start + part] != "0")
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
