using AAReborn.Formats.Original;

namespace AAReborn.Content.Original;

internal static class OriginalScheduledMessages
{
    internal static IEnumerable<string> ReadMessage(byte[] table, int row)
    {
        return ReadRow(table, row).TakeWhile(cell => cell is not ("-1" or "" or "0"));
    }

    internal static IEnumerable<string> ReadRow(byte[] table, int messageRow)
    {
        if (OriginalTableFormat.ReadLines(table).ElementAtOrDefault(messageRow) is not { } line)
            yield break;

        var start = 0;
        int separator;

        while ((separator = line.IndexOf('\t', start)) >= 0)
        {
            yield return line[start..separator];

            start = separator + 1;
        }

        yield return line[start..];
    }
}