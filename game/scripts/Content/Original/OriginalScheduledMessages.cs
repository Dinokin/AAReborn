using AAReborn.Formats.Original;

namespace AAReborn.Content.Original;

internal static class OriginalScheduledMessages
{
    internal static IEnumerable<string> ReadMessage(byte[] table, int row)
    {
        return ReadRow(table, row).TakeWhile(cell => cell is not ("-1" or "" or "0"));
    }

    internal static string[] ReadRow(byte[] table, int messageRow)
    {
        return OriginalTableFormat.ReadLines(table).ElementAtOrDefault(messageRow)?.Split('\t') ?? [];
    }
}
