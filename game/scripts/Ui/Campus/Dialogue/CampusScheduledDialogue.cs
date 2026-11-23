using AAReborn.Content.Original;
using AAReborn.Gameplay.Events;

namespace AAReborn.Ui.Campus.Dialogue;

internal static class CampusScheduledDialogue
{
    private const int MaximumMessageLines = 3;

    internal static string[] Read(byte[] table, int messageRow)
    {
        return OriginalScheduledMessages.ReadRow(table, messageRow)
            .Take(MaximumMessageLines)
            .TakeWhile(messageCell => messageCell is not ("-1" or "" or "0"))
            .ToArray();
    }

    internal static string[] Read(byte[] table, CampusHomeroomSelection selection)
    {
        var lines = Read(table, selection.Row).ToList();
        foreach (int additionalMessageRow in selection.AdditionalRows)
        {
            lines.AddRange(Read(table, additionalMessageRow).Take(1));
        }
        // Native 454650 substitutes only the first @ found across the message lines.
        for (int messageLineIndex = 0; messageLineIndex < lines.Count; messageLineIndex++)
        {
            int marker = lines[messageLineIndex].IndexOf('@');
            if (marker < 0)
            {
                continue;
            }

            lines[messageLineIndex] = lines[messageLineIndex][..marker] + selection.ReplacementName + lines[messageLineIndex][(marker + 1)..];
            break;
        }

        return lines.Take(MaximumMessageLines).ToArray();
    }
}
