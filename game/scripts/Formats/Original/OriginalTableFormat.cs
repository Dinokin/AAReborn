using System.Globalization;
using System.Text;

namespace AAReborn.Formats.Original;

internal readonly record struct OriginalCoefficientTableLayout(string Name, int Rows, int Columns, bool SkipIndex = false);

internal static class OriginalTableFormat
{
    private const int ShiftJisCodePage = 932;
    private const float MissingCoefficient = -1;
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;

    internal static IEnumerable<string> ReadLines(byte[]? bytes)
    {
        if (bytes is null)
            yield break;

        using var reader = new StringReader(ShiftJis.GetString(bytes));
        while (reader.ReadLine() is { } line)
            yield return line;
    }

    internal static IEnumerable<string[]> ReadDialogueRows(byte[]? bytes)
    {
        foreach (string line in ReadLines(bytes))
            yield return line.TrimEnd('\0').Split('\t');
    }

    internal static IEnumerable<string[]> ReadEncounterRows(byte[] bytes)
    {
        using var reader = new StringReader(ShiftJis.GetString(bytes));
        while (reader.ReadLine() is { } line)
            yield return line.Split('\t', StringSplitOptions.TrimEntries);
    }

    internal static float[][] ReadPlannerFactors(byte[] bytes)
    {
        var lines = Encoding.ASCII.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries);

        return Array.ConvertAll(lines, ReadCoefficientRow);
    }

    internal static float[][] ReadStrictCoefficients(byte[] bytes, OriginalCoefficientTableLayout layout)
    {
        var lines = Encoding.ASCII.GetString(bytes).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length != layout.Rows)
            throw new InvalidDataException($"Invalid row count in {layout.Name}.");

        var coefficients = new float[layout.Rows][];
        int firstCoefficientField = layout.SkipIndex ? 1 : 0;
        for (int row = 0; row < layout.Rows; row++)
        {
            var fields = lines[row].Split('\t');
            if (fields.Length != layout.Columns + firstCoefficientField)
                throw new InvalidDataException($"Invalid column count in {layout.Name} at row {row}.");

            var rowCoefficients = new float[layout.Columns];
            for (int column = 0; column < layout.Columns; column++)
                rowCoefficients[column] = ReadFiniteFloat(fields[column + firstCoefficientField]) ?? throw new InvalidDataException($"Invalid coefficient in {layout.Name} at row {row}.");

            coefficients[row] = rowCoefficients;
        }

        return coefficients;
    }

    internal static int[] ReadCommandCosts(byte[] costTableBytes)
    {
        return Encoding.ASCII.GetString(costTableBytes)
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(
                costText => int.Parse(costText, CultureInfo.InvariantCulture))
            .ToArray();
    }

    private static float[] ReadCoefficientRow(string line)
    {
        var cells = line.TrimEnd('\r', '\t').Split('\t');

        return Array.ConvertAll(cells, ReadCoefficient);
    }

    private static float ReadCoefficient(string cell)
    {
        return ReadFiniteFloat(cell) ?? MissingCoefficient;
    }

    internal static float? ReadFiniteFloat(string field)
    {
        return float.TryParse(field, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) && float.IsFinite(number) ? number : null;
    }
}
