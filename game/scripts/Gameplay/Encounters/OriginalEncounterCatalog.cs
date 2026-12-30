using AAReborn.AssetLoading;
using AAReborn.Formats.Original;

namespace AAReborn.Gameplay.Encounters;

internal static class OriginalEncounterCatalog
{
    private const int MinimumStyleColumns = 41;
    private const int CategoryColumn = 1;

    private static readonly Lock TableGate = new();
    private static byte[]? _styleSource;
    private static IReadOnlyList<EncounterStyle>? _styles;

    // These names and their order are the native category table at 0x477340.
    private static readonly string[] Categories =
    [
        "愛撫",
        "フェラ",
        "相互",
        "性器挿入",
        "アナル挿入",
        "愛撫絶頂",
        "フェラ絶頂",
        "性器挿入絶頂",
        "アナル挿入絶頂"
    ];

    internal static IReadOnlyList<EncounterStyle> LoadStyles(Func<string, string, byte[]?> readMember)
    {
        OriginalEncounterTables.TableSource table = OriginalEncounterTables.ReadSource("H_Style.lst", readMember);
        byte[] source = table.Bytes;

        lock (TableGate)
        {
            if (_styles is not null && (ReferenceEquals(source, _styleSource) || source.AsSpan().SequenceEqual(_styleSource)))
                return _styles;

            IReadOnlyList<EncounterStyle> styles = ParseStyles(source);
            _styleSource = table.Shared ? source : (byte[])source.Clone();
            _styles = styles;

            return styles;
        }
    }

    private static IReadOnlyList<EncounterStyle> ParseStyles(byte[] source)
    {
        var styles = new List<EncounterStyle>();

        foreach (string[] styleRow in OriginalTableFormat.ReadEncounterRows(source).Skip(1))
        {
            if (styleRow.Length == 1 && styleRow[0].Length == 0)
                continue;

            int categoryIndex = styleRow.Length >= MinimumStyleColumns ? Array.IndexOf(Categories, styleRow[CategoryColumn]) : -1;

            if (categoryIndex < 0 || styleRow[EncounterStyle.StemColumn].Length == 0)
            {
                var invalidStyleMessage = $"The original encounter style row {styles.Count + 1} is invalid.";

                throw new InvalidDataException(invalidStyleMessage);
            }

            var style = new EncounterStyle(styles.Count, categoryIndex, styleRow);
            styles.Add(style);
        }

        return styles.AsReadOnly();
    }
}