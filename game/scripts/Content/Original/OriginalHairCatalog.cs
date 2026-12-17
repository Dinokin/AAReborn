using System.Text;
using AAReborn.AssetLoading;

namespace AAReborn.Content.Original;

internal static class OriginalHairCatalog
{
    internal sealed record Row(int Id, string Archive, string Model, string Motion);
    private const string Registry = "jg2p_00_00_00_00.lst";
    private const int ShiftJisCodePage = 932;
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;
    private const int HairModelColumn = 2;
    private const int HairArchiveColumn = 1;
    private const int HairMinimumColumnCount = 4;
    private const int HairRegistryMinimumColumnCount = 10;
    private const int RegistryIdColumn = 1;
    private const int HairRegistryArchiveColumn = 5;
    private const int RegistryModelColumn = 6;
    private const int MaximumHairId = byte.MaxValue;
    private const int HairRowCount = 256;

    internal static byte[]? ReadStock(int kind)
    {
        return Assets.Instance.ReadMember("jg2e00_00_00", FormattableString.Invariant($"jg2e_00_02_{kind:D2}_00.lst"));
    }

    internal static IEnumerable<Row> Stock(byte[]? bytes)
    {
        if (bytes is null)
            yield break;

        var lines = ShiftJis.GetString(bytes).Split('\n');
        for (int index = 1; index < lines.Length && index <= HairRowCount; index++)
        {
            var columns = lines[index].Split('\t');
            if (columns.Length >= HairMinimumColumnCount && columns[HairModelColumn].EndsWith(".xx", StringComparison.OrdinalIgnoreCase))
                yield return new(index - 1, columns[HairArchiveColumn], columns[HairModelColumn], columns[3]);
        }
    }

    internal static IEnumerable<Row> Extensions(int kind)
    {
        foreach (string pack in Assets.Instance.MemberPacks(FormattableString.Invariant($"jg2e02_{kind:D2}_"), Registry))
        {
            if (Assets.Instance.ReadMember(pack, Registry, optional: true) is not { } bytes)
                continue;

            foreach (string line in ShiftJis.GetString(bytes).Split('\n'))
            {
                var columns = line.TrimEnd('\r').Split('\t');
                if (columns.Length >= HairRegistryMinimumColumnCount && int.TryParse(columns[RegistryIdColumn], out int id) && id is > 0 and <= MaximumHairId && columns[RegistryModelColumn].EndsWith(".xx", StringComparison.OrdinalIgnoreCase))
                    yield return new(id, columns[HairRegistryArchiveColumn], columns[RegistryModelColumn], columns[9]);
            }
        }
    }
}
