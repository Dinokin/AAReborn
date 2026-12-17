using AAReborn.Formats.Original;

namespace AAReborn.Content.Original;

internal static class OriginalEncounterDialogue
{
    internal static IEnumerable<string> DismissalCaptions(IEnumerable<string> captions)
    {
        return captions.Where(caption => caption is not ("" or "0" or "-1"));
    }

    internal static IEnumerable<string> PhaseCaptions(IEnumerable<string> captions)
    {
        return captions.TakeWhile(caption => caption is not ("" or "-1"));
    }

    internal static OriginalDialogueRow ReadScript(byte[]? table, int rowIndex)
    {
        string[]? columns = OriginalTableFormat.ReadLines(table).Skip(rowIndex).FirstOrDefault()?.TrimEnd('\0').Split('\t');

        return OriginalDialogueLines.ReadEncounterRow(columns ?? []);
    }
}