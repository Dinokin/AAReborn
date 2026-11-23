using System.Globalization;
using System.Text;

namespace AAReborn.Formats.Original;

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
        return float.TryParse(cell, NumberStyles.Float, CultureInfo.InvariantCulture, out float coefficient) && float.IsFinite(coefficient) ? coefficient : MissingCoefficient;
    }
}
