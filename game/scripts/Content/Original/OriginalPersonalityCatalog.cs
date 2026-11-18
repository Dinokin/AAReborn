using System.Globalization;
using System.Text;

internal static class OriginalPersonalityCatalog
{
    private const int ShiftJisCodePage = 932;
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;

    internal static string ResourceCode(int personality)
    {
        if (Assets.Instance.ReadMember("jg2e00_00_00", "jg2e_00_01_00_00.lst") is not { } table)
            return "";

        using var reader = new StringReader(ShiftJis.GetString(table));
        while (reader.ReadLine() is { } line)
        {
            var columns = line.Split('\t');
            if (columns.Length > 1 && int.TryParse(columns[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) && id == personality)
                return columns[1];
        }

        return "";
    }
}
