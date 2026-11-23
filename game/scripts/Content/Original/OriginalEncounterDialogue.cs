using AAReborn.Formats.Original;

namespace AAReborn.Content.Original;

internal static class OriginalEncounterDialogue
{
    internal static OriginalDialogueRow ReadScript(byte[]? table, int rowIndex)
    {
        var columns = OriginalTableFormat.ReadDialogueRows(table).Skip(rowIndex).FirstOrDefault();

        return OriginalDialogueLines.ReadEncounterRow(columns ?? []);
    }
}
