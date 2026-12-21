using AAReborn.Formats.Original;

namespace AAReborn.Content.Original;

internal readonly record struct OriginalActionColumns(int ActionFactorColumn, int Recipient, int? About, int? AboutSelf);

internal readonly record struct OriginalPlannerTables(Func<string, string, byte[]?> ReadMember, Dictionary<string, OriginalPlannerTables.Table>? Validated = null)
{
    private const int PlannerTargetColumnCount = 109;
    private const int PlannerColumnMinimumFields = 3;
    private const int PlannerColumnDataStart = 2;
    private const string CoefficientArchive = "jg2p00_00_00";

    internal float[][] Read(string suffix)
    {
        byte[]? bytes = ReadMember(CoefficientArchive, $"jg2_01_{suffix}.lst");

        if (bytes is null)
            return [];

        if (Validated is not null && Validated.TryGetValue(suffix, out Table? table) && bytes.AsSpan().SequenceEqual(table.Source))
            return table.Rows;

        float[][] rows = OriginalTableFormat.ReadPlannerFactors(bytes);

        if (Validated is not null)
            Validated[suffix] = new Table(bytes, rows);

        return rows;
    }

    internal static Dictionary<int, OriginalActionColumns> ReadActionColumns(float[][] rows, Func<int, bool> isOrdinary, bool preferLast = false)
    {
        var columns = new Dictionary<int, OriginalActionColumns>();

        for (var ordinal = 0; ordinal < rows.Length; ordinal++)
        {
            float[] mappingRow = rows[ordinal];

            if (mappingRow.Length < PlannerColumnMinimumFields || mappingRow[0] != (int)mappingRow[0])
                continue;

            var actionId = (int)mappingRow[0];

            if (!isOrdinary(actionId) || mappingRow[1] is not (0 or 1 or 2))
                continue;

            int selectorColumnCount = (int)mappingRow[1] + 1;

            if (mappingRow.Length < selectorColumnCount + PlannerColumnDataStart || mappingRow.Skip(PlannerColumnDataStart).Take(selectorColumnCount).Any(selectorColumn => selectorColumn is < 0 or >= PlannerTargetColumnCount || selectorColumn != (int)selectorColumn))
                continue;

            var recipientFactorColumn = (int)mappingRow[2];
            int? topicFactorColumn = selectorColumnCount > 1 ? (int)mappingRow[3] : null;
            int? selfTopicFactorColumn = selectorColumnCount > 2 ? (int)mappingRow[4] : null;
            var columnMapping = new OriginalActionColumns(ordinal, recipientFactorColumn, topicFactorColumn, selfTopicFactorColumn);

            if (preferLast)
                columns[actionId] = columnMapping;
            else
                columns.TryAdd(actionId, columnMapping);
        }

        return columns;
    }

    internal sealed record Table(byte[] Source, float[][] Rows);
}