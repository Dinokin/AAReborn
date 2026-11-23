using System.Text;

namespace AAReborn.Content.Original;

internal static class OriginalScheduledMessages
{
    private const int ShiftJisCodePage = 932;

    internal static IEnumerable<string> ReadMessage(byte[] table, int row)
    {
        return ReadRow(table, row).TakeWhile(cell => cell is not ("-1" or "" or "0"));
    }

    internal static string[] ReadRow(byte[] table, int messageRow)
    {
        if (messageRow < 0)
        {
            return [];
        }

        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;
        string text = encoding.GetString(table);
        using var reader = new StringReader(text);
        for (int skippedRowIndex = 0; skippedRowIndex < messageRow; skippedRowIndex++)
        {
            if (reader.ReadLine() is null)
            {
                return [];
            }
        }

        if (reader.ReadLine() is not { } line)
        {
            return [];
        }

        return line.Split('\t');
    }
}
