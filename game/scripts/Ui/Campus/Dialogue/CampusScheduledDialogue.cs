using AAReborn.Content.Original;
using AAReborn.Gameplay.Events;

namespace AAReborn.Ui.Campus.Dialogue;

internal static class CampusScheduledDialogue
{
    private const int MaximumMessageLines = 3;

    internal static string[] Read(byte[] table, int messageRow)
    {
        return OriginalScheduledMessages.ReadMessage(table, messageRow)
            .Take(MaximumMessageLines)
            .ToArray();
    }

    internal static string[] Read(byte[] table, CampusHomeroomSelection selection)
    {
        IEnumerable<string> MessageLines()
        {
            foreach (string line in OriginalScheduledMessages.ReadMessage(table, selection.Row))
                yield return line;

            if (selection.AdditionalRow is { } row && OriginalScheduledMessages.ReadMessage(table, row).FirstOrDefault() is { } extra)
                yield return extra;
        }

        var lines = MessageLines().Take(MaximumMessageLines).ToArray();
        // Native 454650 substitutes only the first @ found across the message lines.
        for (int messageLineIndex = 0; messageLineIndex < lines.Length; messageLineIndex++)
        {
            int marker = lines[messageLineIndex].IndexOf('@');
            if (marker < 0)
            {
                continue;
            }

            lines[messageLineIndex] = lines[messageLineIndex][..marker] + selection.ReplacementName + lines[messageLineIndex][(marker + 1)..];
            break;
        }

        return lines;
    }
}
