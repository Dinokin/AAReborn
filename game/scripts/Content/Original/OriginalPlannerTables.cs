using AAReborn.Formats.Original;

namespace AAReborn.Content.Original;

internal readonly record struct OriginalActionColumns(
    int ActionFactorColumn,
    int Recipient,
    int? About,
    int? AboutSelf);

internal static class OriginalPlannerTables
{
    private const int PlannerTargetColumnCount = 109;
    private const int PlannerColumnMinimumFields = 3;
    private const int PlannerColumnDataStart = 2;
    private const string CoefficientArchive = "jg2p00_00_00";

    internal static float[][] Read(string suffix, Func<string, string, byte[]?> readMember)
    {
        var bytes = readMember(CoefficientArchive, $"jg2_01_{suffix}.lst");

        return bytes is null ? [] : OriginalTableFormat.ReadPlannerFactors(bytes);
    }

    internal static Dictionary<int, OriginalActionColumns> ReadActionColumns(Func<int, bool> isOrdinary, Func<string, string, byte[]?> readMember, bool preferLast = false)
    {
        var rows = Read("05_08", readMember);
        var columns = new Dictionary<int, OriginalActionColumns>();
        for (int ordinal = 0; ordinal < rows.Length; ordinal++)
        {
            var mappingRow = rows[ordinal];
            if (mappingRow.Length < PlannerColumnMinimumFields || mappingRow[0] != (int)mappingRow[0])
            {
                continue;
            }

            int actionId = (int)mappingRow[0];
            if (!isOrdinary(actionId) || mappingRow[1] is not (0 or 1 or 2))
            {
                continue;
            }

            int selectorColumnCount = (int)mappingRow[1] + 1;
            if (mappingRow.Length < selectorColumnCount + PlannerColumnDataStart || mappingRow.Skip(PlannerColumnDataStart)
                .Take(selectorColumnCount)
                .Any(
                    selectorColumn => selectorColumn is < 0 or >= PlannerTargetColumnCount || selectorColumn != (int)selectorColumn))
            {
                continue;
            }

            int actionFactorColumn = ordinal;
            int recipientFactorColumn = (int)mappingRow[2];
            int? topicFactorColumn = selectorColumnCount > 1 ? (int)mappingRow[3] : null;
            int? selfTopicFactorColumn = selectorColumnCount > 2 ? (int)mappingRow[4] : null;
            var columnMapping = new OriginalActionColumns(
                actionFactorColumn,
                recipientFactorColumn,
                topicFactorColumn,
                selfTopicFactorColumn);
            if (preferLast)
                columns[actionId] = columnMapping;
            else
                columns.TryAdd(actionId, columnMapping);
        }

        return columns;
    }
}
