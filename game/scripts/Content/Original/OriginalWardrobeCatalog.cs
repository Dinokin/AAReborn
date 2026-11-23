using System.Collections.Immutable;
using System.Text;
using AAReborn.Characters;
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
        global::System.FormattableString paletteNameFormat = $"{(male ? 'S' : 'A')}00_{style:D2}_00_00.color";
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

    internal static List<Style> Styles(RosterMember member, Func<string, string, byte[]?> readMember, Func<string, string, IEnumerable<string>> memberPacks)
    {
        bool male = member.Gender == 0;
        var styles = new Dictionary<int, Style>();
        global::System.FormattableString styleTableNameFormat = $"jg2p_00_{member.Gender:D2}_02_00.lst";
        string baseTable = FormattableString.Invariant(styleTableNameFormat);
        byte[]? baseBytes = readMember("jg2p00_00_00", baseTable);
        foreach (var row in Rows(baseBytes))
        {
            if (row.Length < BaseStyleMinimumColumns || !int.TryParse(row[1], out int id) || id < 0)
            {
                continue;
            }

            bool onePiece = row[2] != "0";
            bool skirt = row[3] != "0";
            bool underwear = row[11] != "0";
            byte socks = Socks(row[4]);
            byte indoorShoes = Selection(row[15]);
            byte outdoorShoes = Selection(row[16]);
            int editableParts = Parts(row, BaseEditablePartsColumn);
            bool selectableSocks = row[4] == "1";
            var baseStyle = new Style(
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
            styles.TryAdd(id, baseStyle);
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

                bool onePiece = row[6] != "0";
                bool skirt = row[7] != "0";
                bool underwear = row[15] != "0";
                byte socks = Socks(row[8]);
                byte indoorShoes = Selection(row[19]);
                byte outdoorShoes = Selection(row[20]);
                int editableParts = Parts(row, RegisteredEditablePartsColumn);
                bool selectableSocks = row[8] == "1";
                var registeredStyle = new Style(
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
                styles.TryAdd(id, registeredStyle);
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
