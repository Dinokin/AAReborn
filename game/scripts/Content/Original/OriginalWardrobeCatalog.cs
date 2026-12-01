using System.Collections.Immutable;
using System.Text;
using AAReborn.Formats.Original;

namespace AAReborn.Content.Original;

internal static class OriginalWardrobeCatalog
{
    private const int BaseStyleMinimumColumns = 17;
    private const int RegisteredStyleMinimumColumns = 21;
    private const int BaseEditablePartsColumn = 5;
    private const int RegisteredEditablePartsColumn = 9;
    private const int EditablePartCount = 10;
    private const byte DefaultSocksSelection = 1;
    private const byte AlternateSocksSelection = 5;

    internal static ImmutableArray<uint>? DefaultPalette(bool male, int style, Func<string, string, byte[]?> readMember, Func<string, string, byte[]?> readRegisteredMember)
    {
        FormattableString paletteNameFormat = $"{(male ? 'S' : 'A')}00_{style:D2}_00_00.color";
        var name = FormattableString.Invariant(paletteNameFormat);

        return (readMember("jg2p01_00_00", name) ?? readRegisteredMember("jg2p01_", name))
            is { Length: WardrobeFile.PaletteSize } palette ? WardrobeFile.ReadPalette(palette) : null;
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

    internal static List<Style> Styles(int gender, Func<string, string, byte[]?> readMember, Func<string, string, IEnumerable<string>> memberPacks)
    {
        bool male = gender == 0;
        var styles = new Dictionary<int, Style>();
        FormattableString styleTableNameFormat = $"jg2p_00_{gender:D2}_02_00.lst";
        string baseTable = FormattableString.Invariant(styleTableNameFormat);
        byte[]? baseBytes = readMember("jg2p00_00_00", baseTable);
        foreach (var row in Rows(baseBytes))
        {
            if (row.Length < BaseStyleMinimumColumns || !int.TryParse(row[1], out int id) || id < 0)
            {
                continue;
            }

            styles.TryAdd(id, ReadStyle(row, id, "jg2p06_00_00", BaseEditablePartsColumn));
        }

        const string registry = "jg2p_00_00_00_00.lst";
        foreach (var pack in memberPacks("jg2p01_", registry))
        {
            byte[]? registeredBytes = readMember(pack, registry);
            foreach (var row in Rows(registeredBytes))
            {
                if (row.Length < RegisteredStyleMinimumColumns || row[2] != (male ? "3" : "4") ||
                    !int.TryParse(row[1], out int id) || id < 0)
                {
                    continue;
                }

                styles.TryAdd(id, ReadStyle(row, id, pack, RegisteredEditablePartsColumn));
            }
        }

        return styles.Values.ToList();
    }

    private static Style ReadStyle(string[] row, int id, string pack, int editableParts)
    {
        string socks = row[editableParts - 1];

        return new(id, pack, row[editableParts - 3] != "0", row[editableParts - 2] != "0",
            row[editableParts + 6] != "0", Socks(socks), Selection(row[editableParts + 10]),
            Selection(row[editableParts + 11]), Parts(row, editableParts), socks == "1");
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

    private const int CarrierCodePage = 932;

    internal static IEnumerable<string> CarrierModels(byte[] bytes, int slot)
    {
        foreach (string row in CodePagesEncodingProvider.Instance.GetEncoding(CarrierCodePage)!.GetString(bytes).Split('\n'))
        {
            var columns = row.TrimEnd('\r').Split('\t');
            if (columns.Length > 5 && int.TryParse(columns[1], out int id) && id == slot)
                yield return columns[5];
        }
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
