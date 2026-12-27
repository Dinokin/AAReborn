using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace AAReborn.Formats.Original;

internal readonly record struct OriginalCoefficientTableLayout(string Name, int Rows, int Columns, bool SkipIndex = false);

internal static class OriginalTableFormat
{
    private const int ShiftJisCodePage = 932;
    private const float MissingCoefficient = -1;
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;

    private static readonly ConditionalWeakTable<byte[], int[]> DialogueOffsets = new();

    internal static string DecodeShiftJis(ReadOnlySpan<byte> table) => ShiftJis.GetString(table);

    internal static string[] ReadAsciiLines(byte[] table, StringSplitOptions options = StringSplitOptions.None) => Encoding.ASCII.GetString(table).Split('\n', options);

    internal static string[] ReadWhitespaceColumns(string line) => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    internal static Range? FindRow(ReadOnlySpan<byte> table, int index, bool splitCarriageReturns = false)
    {
        if (index < 0)
            return null;

        var start = 0;

        for (var row = 0; start <= table.Length; row++)
        {
            ReadOnlySpan<byte> tail = table[start..];
            int newline = splitCarriageReturns ? tail.IndexOfAny((byte)'\r', (byte)'\n') : tail.IndexOf((byte)'\n');

            if (row == index)
                return start..(newline < 0 ? table.Length : start + newline);

            if (newline < 0)
                break;

            start += newline + 1;

            if (splitCarriageReturns && table[start - 1] == '\r' && start < table.Length && table[start] == '\n')
                start++;
        }

        return null;
    }

    internal static ReadOnlySpan<byte> Column(ReadOnlySpan<byte> row, int index)
    {
        if (index < 0)
            throw new IndexOutOfRangeException();

        for (var column = 0; column < index; column++)
        {
            int separator = row.IndexOf((byte)'\t');

            if (separator < 0)
                return [];

            row = row[(separator + 1)..];
        }

        int end = row.IndexOf((byte)'\t');

        return end < 0 ? row : row[..end];
    }

    internal static IEnumerable<string> ReadLines(byte[]? bytes)
    {
        if (bytes is null)
            yield break;

        using var reader = new StringReader(ShiftJis.GetString(bytes));

        while (reader.ReadLine() is { } line)
            yield return line;
    }

    private static int[] IndexDialogue(byte[] table)
    {
        var starts = new List<int>();
        var offset = 0;

        while (offset < table.Length)
        {
            starts.Add(offset);
            int newline = table.AsSpan(offset).IndexOfAny((byte)'\r', (byte)'\n');

            if (newline < 0)
                break;

            offset += newline + 1;

            if (table[offset - 1] == '\r' && offset < table.Length && table[offset] == '\n')
                offset++;
        }

        return starts.ToArray();
    }

    internal static string[]? ReadDialogueRow(byte[]? table, int index)
    {
        if (table is null || index < 0 || table.Length == 0)
            return null;

        if (index == 0)
            return DecodeRow(table);

        int[] starts = DialogueOffsets.GetValue(table, IndexDialogue);

        if (index >= starts.Length)
            return null;

        return DecodeRow(table.AsSpan(starts[index]));

        static string[] DecodeRow(ReadOnlySpan<byte> row)
        {
            int end = row.IndexOfAny((byte)'\r', (byte)'\n');

            if (end >= 0)
                row = row[..end];

            return ShiftJis.GetString(row.TrimEnd((byte)0)).Split('\t');
        }
    }

    internal static IEnumerable<string[]> ReadDialogueRows(byte[]? bytes)
    {
        foreach (string line in ReadLines(bytes))
            yield return line.TrimEnd('\0').Split('\t');
    }

    internal static IEnumerable<string[]> ReadEncounterRows(byte[] bytes)
    {
        foreach (string line in ReadLines(bytes))
            yield return line.Split('\t', StringSplitOptions.TrimEntries);
    }

    internal static float[][] ReadPlannerFactors(byte[] bytes)
    {
        ReadOnlySpan<char> source = Encoding.ASCII.GetString(bytes);
        var rows = new List<float[]>(source.Count('\n') + 1);

        foreach (Range range in source.Split('\n'))
        {
            if (range.Start.Value == range.End.Value)
                continue;

            ReadOnlySpan<char> line = source[range].TrimEnd("\r\t");
            var cells = new float[line.Count('\t') + 1];
            var column = 0;

            foreach (Range field in line.Split('\t'))
                cells[column++] = ReadFiniteFloat(line[field]) ?? MissingCoefficient;

            rows.Add(cells);
        }

        return rows.ToArray();
    }

    internal static float[][] ReadStrictCoefficients(byte[] bytes, OriginalCoefficientTableLayout layout)
    {
        ReadOnlySpan<char> source = Encoding.ASCII.GetString(bytes);
        var rowCount = 0;

        foreach (Range range in source.Split('\n'))
        {
            if (!source[range].Trim().IsEmpty)
                rowCount++;
        }

        if (rowCount != layout.Rows)
            throw new InvalidDataException($"Invalid row count in {layout.Name}.");

        var coefficients = new float[rowCount][];
        int firstCoefficientField = layout.SkipIndex ? 1 : 0;
        var row = 0;

        foreach (Range range in source.Split('\n'))
        {
            ReadOnlySpan<char> line = source[range].Trim();

            if (line.IsEmpty)
                continue;

            if (line.Count('\t') + 1 != layout.Columns + firstCoefficientField)
                throw new InvalidDataException($"Invalid column count in {layout.Name} at row {row}.");

            var rowCoefficients = new float[layout.Columns];
            int column = -firstCoefficientField;

            foreach (Range field in line.Split('\t'))
            {
                if (column >= 0)
                    rowCoefficients[column] = ReadFiniteFloat(line[field]) ?? throw new InvalidDataException($"Invalid coefficient in {layout.Name} at row {row}.");

                column++;
            }

            coefficients[row++] = rowCoefficients;
        }

        return coefficients;
    }

    internal static int[] ReadCommandCosts(byte[] costTableBytes)
    {
        return Encoding.ASCII.GetString(costTableBytes).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(costText => int.Parse(costText, CultureInfo.InvariantCulture)).ToArray();
    }

    internal static float? ReadFiniteFloat(ReadOnlySpan<char> field) => float.TryParse(field, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) && float.IsFinite(number) ? number : null;
}