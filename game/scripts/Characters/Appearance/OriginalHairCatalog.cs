using AAReborn.AssetLoading;
using AAReborn.Formats.Original;

namespace AAReborn.Characters.Appearance;

internal static class OriginalHairCatalog
{
    private const int HairModelColumn = 2;
    private const int HairArchiveColumn = 1;
    private const int HairMinimumColumnCount = 4;
    private const int HairRegistryMinimumColumnCount = 10;
    private const int RegistryIdColumn = 1;
    private const int HairRegistryArchiveColumn = 5;
    private const int RegistryModelColumn = 6;
    private const int MaximumHairId = byte.MaxValue;
    private const int HairRowCount = 256;

    internal static byte[]? ReadStock(int kind) => Assets.Instance.ReadSharedMember(OriginalTableFiles.Maker, FormattableString.Invariant($"jg2e_00_02_{kind:D2}_00.lst"));

    internal static IEnumerable<Row> Stock(byte[]? bytes)
    {
        if (bytes is null)
            yield break;

        string[] lines = OriginalTableFormat.DecodeShiftJis(bytes).Split('\n');

        for (var index = 1; index < lines.Length && index <= HairRowCount; index++)
        {
            string[] columns = lines[index].Split('\t');

            if (columns.Length >= HairMinimumColumnCount && columns[HairModelColumn].EndsWith(".xx", StringComparison.OrdinalIgnoreCase))
                yield return new Row(index - 1, columns[HairArchiveColumn], columns[HairModelColumn], columns[3]);
        }
    }

    internal static IEnumerable<Row> Extensions(int kind)
    {
        foreach (string pack in Assets.Instance.MemberPacks(FormattableString.Invariant($"jg2e02_{kind:D2}_"), OriginalTableFiles.Registry))
        {
            if (Assets.Instance.ReadMember(pack, OriginalTableFiles.Registry, true) is not { } bytes)
                continue;

            foreach (string line in OriginalTableFormat.DecodeShiftJis(bytes).Split('\n'))
            {
                string[] columns = line.TrimEnd('\r').Split('\t');

                if (columns.Length >= HairRegistryMinimumColumnCount && int.TryParse(columns[RegistryIdColumn], out int id) && id is > 0 and <= MaximumHairId && columns[RegistryModelColumn].EndsWith(".xx", StringComparison.OrdinalIgnoreCase))
                    yield return new Row(id, columns[HairRegistryArchiveColumn], columns[RegistryModelColumn], columns[9]);
            }
        }
    }

    internal sealed record Row(int Id, string Archive, string Model, string Motion);
}