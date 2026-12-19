using System.Globalization;
using System.Text;

namespace AAReborn.Formats.Original;

internal readonly record struct OriginalCoefficientTableLayout(string Name, int Rows, int Columns, bool SkipIndex = false);

internal static class OriginalTableFormat
{
    private const int ShiftJisCodePage = 932;
    private const float MissingCoefficient = -1;
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;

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

    internal static string[]? ReadDialogueRow(ReadOnlySpan<byte> table, int index)
    {
        if (FindRow(table, index, true) is not { } range || range.Start.Value == table.Length)
            return null;

        return ShiftJis.GetString(table[range].TrimEnd((byte)0)).Split('\t');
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
        string[] lines = Encoding.ASCII.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries);

        return Array.ConvertAll(lines, ReadCoefficientRow);
    }

    internal static float[][] ReadStrictCoefficients(byte[] bytes, OriginalCoefficientTableLayout layout)
    {
        string[] lines = Encoding.ASCII.GetString(bytes).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        if (lines.Length != layout.Rows)
            throw new InvalidDataException($"Invalid row count in {layout.Name}.");

        var coefficients = new float[layout.Rows][];
        int firstCoefficientField = layout.SkipIndex ? 1 : 0;

        for (var row = 0; row < layout.Rows; row++)
        {
            string[] fields = lines[row].Split('\t');

            if (fields.Length != layout.Columns + firstCoefficientField)
                throw new InvalidDataException($"Invalid column count in {layout.Name} at row {row}.");

            var rowCoefficients = new float[layout.Columns];

            for (var column = 0; column < layout.Columns; column++)
                rowCoefficients[column] = ReadFiniteFloat(fields[column + firstCoefficientField]) ?? throw new InvalidDataException($"Invalid coefficient in {layout.Name} at row {row}.");

            coefficients[row] = rowCoefficients;
        }

        return coefficients;
    }

    internal static int[] ReadCommandCosts(byte[] costTableBytes)
    {
        return Encoding.ASCII.GetString(costTableBytes).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(costText => int.Parse(costText, CultureInfo.InvariantCulture)).ToArray();
    }

    private static float[] ReadCoefficientRow(string line)
    {
        string[] cells = line.TrimEnd('\r', '\t').Split('\t');

        return Array.ConvertAll(cells, ReadCoefficient);
    }

    private static float ReadCoefficient(string cell) => ReadFiniteFloat(cell) ?? MissingCoefficient;

    internal static float? ReadFiniteFloat(string field) => float.TryParse(field, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) && float.IsFinite(number) ? number : null;
}