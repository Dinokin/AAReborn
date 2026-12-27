using AAReborn.Formats.Original;

namespace AAReborn.Gameplay.Actions.Dialogue;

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
        string[]? columns = OriginalTableFormat.ReadDialogueRow(table, rowIndex);

        return OriginalDialogueLines.ReadEncounterRow(columns ?? []);
    }
}