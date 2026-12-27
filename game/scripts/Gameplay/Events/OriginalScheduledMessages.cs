using AAReborn.AssetLoading;
using AAReborn.Formats.Original;

namespace AAReborn.Gameplay.Events;

internal static class OriginalScheduledMessages
{
    internal static byte[]? ReadTable(Func<string, string, byte[]?> readMember) => readMember(OriginalTableFiles.Play, "jg2_00_00_03.lst");

    internal static IEnumerable<string> ReadMessage(byte[] table, int row)
    {
        return ReadRow(table, row).TakeWhile(cell => cell is not ("-1" or "" or "0"));
    }

    private static IEnumerable<string> ReadRow(byte[] table, int messageRow)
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