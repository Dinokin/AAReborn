using System.Globalization;

internal static class OriginalEncounterCatalog
{
    private const string Archive = "jg2p09_00_00";
    private const int MinimumStyleColumns = 41;
    private const int MaximumMotionSlots = 64;
    private const int MotionSlotColumn = 1;
    private const int CategoryColumn = 1;
    private const int StemColumn = 35;
    // These names and their order are the native category table at 0x477340.
    private static readonly string[] Categories =
        ["愛撫", "フェラ", "相互", "性器挿入", "アナル挿入", "愛撫絶頂", "フェラ絶頂", "性器挿入絶頂", "アナル挿入絶頂"];

    internal static IReadOnlyList<EncounterStyle> LoadStyles()
    {
        var styles = new List<EncounterStyle>();
        foreach (var styleRow in ReadRows("H_Style.lst").Skip(1))
        {
            if (styleRow.Length == 1 && styleRow[0].Length == 0)
            {
                continue;
            }

            int categoryIndex = styleRow.Length >= MinimumStyleColumns ? Array.IndexOf(Categories, styleRow[CategoryColumn]) : -1;
            if (categoryIndex < 0 || styleRow[StemColumn].Length == 0)
            {
                string invalidStyleMessage = $"The original encounter style row {styles.Count + 1} is invalid.";
                throw new InvalidDataException(invalidStyleMessage);
            }

            var style = new EncounterStyle(styles.Count, categoryIndex, styleRow);
            styles.Add(style);
        }

        return styles;
    }

    internal static int[] LoadMotionSlots(string section)
    {
        using var rows = ReadRows("H_Motion.lst").GetEnumerator();
        while (rows.MoveNext())
        {
            if (rows.Current is not [var name, var countText, ..] || name != section)
            {
                continue;
            }

            if (!int.TryParse(
                countText,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out int clipSlotCount) || clipSlotCount is < 1 or > MaximumMotionSlots)
            {
                break;
            }

            var slots = new int[clipSlotCount];
            for (int slotIndex = 0; slotIndex < slots.Length; slotIndex++)
            {
                if (!rows.MoveNext() || rows.Current.Length <= MotionSlotColumn ||
                    !int.TryParse(
                        rows.Current[MotionSlotColumn],
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out slots[slotIndex]) ||
                    !CharacterPose.IsClipIndex(slots[slotIndex]))
                {
                    string invalidSlotsMessage = $"The original encounter motion section '{section}' has invalid slots.";
                    throw new InvalidDataException(invalidSlotsMessage);
                }
            }

            return slots;
        }
        string missingSectionMessage = $"The original encounter motion section '{section}' is missing.";
        throw new InvalidDataException(missingSectionMessage);
    }

    internal static IEnumerable<string[]> ReadRows(string member)
    {
        var tableBytes = Assets.Instance.ReadMember(Archive, member) ??
            throw new FileNotFoundException($"Original encounter table '{member}' is missing.", member);

        return OriginalTableFormat.ReadEncounterRows(tableBytes);
    }
}
