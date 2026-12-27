using System.Globalization;
using AAReborn.AssetLoading;
using AAReborn.Formats.Original;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Content.Original;

internal static partial class OriginalEncounterCatalog
{
    private const string Archive = "jg2p09_00_00";
    private const int MinimumStyleColumns = 41;
    private const int MaximumMotionSlots = 64;
    private const int MotionSlotColumn = 1;

    private const int CategoryColumn = 1;

    private static readonly Lock TableGate = new();
    private static readonly Dictionary<string, int[]> MotionSections = new(StringComparer.Ordinal);
    private static byte[]? _motionSource;
    private static byte[]? _styleSource;
    private static IReadOnlyList<EncounterStyle>? _styles;

    // These names and their order are the native category table at 0x477340.
    private static readonly string[] Categories = ["愛撫", "フェラ", "相互", "性器挿入", "アナル挿入", "愛撫絶頂", "フェラ絶頂", "性器挿入絶頂", "アナル挿入絶頂"];

    internal static IReadOnlyList<EncounterStyle> LoadStyles(Func<string, string, byte[]?> readMember)
    {
        TableSource table = ReadCatalogTable("H_Style.lst", readMember);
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

    internal static int[] LoadMotionSlots(string section, Func<string, string, byte[]?> readMember)
    {
        TableSource table = ReadCatalogTable("H_Motion.lst", readMember);
        byte[] source = table.Bytes;

        lock (TableGate)
        {
            if (!ReferenceEquals(source, _motionSource) && (_motionSource is null || !source.AsSpan().SequenceEqual(_motionSource)))
            {
                _motionSource = table.Shared ? source : (byte[])source.Clone();
                MotionSections.Clear();
            }

            if (!MotionSections.TryGetValue(section, out int[]? slots))
            {
                slots = ParseMotionSlots(section, source);
                MotionSections.Add(section, slots);
            }

            return (int[])slots.Clone();
        }
    }

    private static int[] ParseMotionSlots(string section, byte[] source)
    {
        using IEnumerator<string[]> rows = OriginalTableFormat.ReadEncounterRows(source).GetEnumerator();

        while (rows.MoveNext())
        {
            if (rows.Current is not [var name, var countText, ..] || name != section)
                continue;

            if (!int.TryParse(countText, NumberStyles.None, CultureInfo.InvariantCulture, out int clipSlotCount) || clipSlotCount is < 1 or > MaximumMotionSlots)
                break;

            var slots = new int[clipSlotCount];

            for (var slotIndex = 0; slotIndex < slots.Length; slotIndex++)
            {
                if (!rows.MoveNext() || rows.Current.Length <= MotionSlotColumn || !int.TryParse(rows.Current[MotionSlotColumn], NumberStyles.Integer, CultureInfo.InvariantCulture, out slots[slotIndex]) || !XaAnimation.IsClipIndex(slots[slotIndex]))
                {
                    var invalidSlotsMessage = $"The original encounter motion section '{section}' has invalid slots.";

                    throw new InvalidDataException(invalidSlotsMessage);
                }
            }

            return slots;
        }

        var missingSectionMessage = $"The original encounter motion section '{section}' is missing.";

        throw new InvalidDataException(missingSectionMessage);
    }

    internal static IEnumerable<string[]> ReadRows(string member, Func<string, string, byte[]?> readMember) => OriginalTableFormat.ReadEncounterRows(ReadTable(member, readMember));

    private static TableSource ReadCatalogTable(string member, Func<string, string, byte[]?> readMember)
    {
        if (readMember.Target is Assets assets && readMember == assets.ReadMember)
        {
            byte[] bytes = assets.ReadSharedMember(Archive, member) ?? throw new FileNotFoundException($"Original encounter table '{member}' is missing.", member);

            return new TableSource(bytes, true);
        }

        return new TableSource(ReadTable(member, readMember), false);
    }

    private static byte[] ReadTable(string member, Func<string, string, byte[]?> readMember) => readMember(Archive, member) ?? throw new FileNotFoundException($"Original encounter table '{member}' is missing.", member);

    private readonly record struct TableSource(byte[] Bytes, bool Shared);
}