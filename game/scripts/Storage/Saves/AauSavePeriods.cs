using System.Globalization;
using System.Text.RegularExpressions;

internal static partial class AauSavePeriods
{
    private const int MaxConfigBytes = 4 * 1024 * 1024;
    private const int RegexTimeoutMilliseconds = 1000;

    private readonly record struct TableField(string Key, int ValueIndex);

    internal static CampusPeriod? Read(string dataDirectory, string filename)
    {
        string? installation = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(dataDirectory));
        if (string.IsNullOrEmpty(installation))
            return null;

        string configPath = Path.Combine(installation, "AAUnlimited", "savedconfig.lua");
        try
        {
            using var config = File.Open(configPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (config.Length > MaxConfigBytes)
                return null;

            using var reader = new StreamReader(config);

            return ReadConfig(reader.ReadToEnd(), filename);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or RegexMatchTimeoutException)
        {
            return null;
        }
    }

    private static CampusPeriod? ReadConfig(string config, string filename)
    {
        string[] tokens = ConfigTokens().Matches(config)
            .Where(token => !token.Groups["comment"].Success)
            .Select(token => token.Value)
            .ToArray();
        for (int index = 0; index + 2 < tokens.Length; index++)
        {
            // The generated file assigns mods at top level and quotes nested string keys.
            if (tokens[index] == "mods" && tokens[index + 1] == "=" && tokens[index + 2] == "{")
                return ReadModules(tokens, index + 2, filename);
        }

        return null;
    }

    private static CampusPeriod? ReadModules(string[] tokens, int modulesTable, string filename)
    {
        foreach (var module in TableFields(tokens, modulesTable))
        {
            int table = module.ValueIndex;
            if (FindField(tokens, table, "1") is not { } name || tokens[name] != "\"extsave\"")
                continue;

            if (FindField(tokens, table, "\"disabled\"") is { } disabled && tokens[disabled] is not ("false" or "nil"))
                return null;

            if (FindField(tokens, table, "\"period\"") is { } remember && tokens[remember] != "1")
                return null;

            // AAU's %q leaves printable filenames from ClassSaveStore.ValidName unchanged inside the quotes.
            if (FindField(tokens, table, "\"cfg\"") is not { } periods ||
                FindField(tokens, periods, $"\"{filename}\"") is not { } savedPeriod ||
                !int.TryParse(tokens[savedPeriod], NumberStyles.None, CultureInfo.InvariantCulture, out int periodId))
            {
                return null;
            }

            var period = (CampusPeriod)periodId;

            return Enum.IsDefined(period) && period != CampusPeriod.Home ? period : null;
        }

        return null;
    }

    private static int? FindField(string[] tokens, int table, string key)
    {
        foreach (var field in TableFields(tokens, table))
        {
            if (field.Key == key)
                return field.ValueIndex;
        }

        return null;
    }

    private static IEnumerable<TableField> TableFields(string[] tokens, int table)
    {
        if (tokens[table] != "{")
            yield break;

        // AAU's table.dump writes every entry as [key]=value, including array indices.
        int index = table + 1;
        while (index + 4 < tokens.Length && tokens[index] == "[" && tokens[index + 2] == "]" && tokens[index + 3] == "=")
        {
            int valueIndex = index + 4;
            int end = SkipValue(tokens, valueIndex);
            if (end >= tokens.Length || tokens[end] is not ("," or ";" or "}"))
                yield break;

            yield return new(tokens[index + 1], valueIndex);
            index = end + 1;
            if (tokens[end] == "}")
                yield break;
        }
    }

    private static int SkipValue(string[] tokens, int start)
    {
        if (tokens[start] != "{")
            return start + 1;

        int depth = 1;
        for (int index = start + 1; index < tokens.Length; index++)
        {
            switch (tokens[index])
            {
                case "{":
                    depth++;
                    break;
                case "}":
                    depth--;
                    if (depth == 0)
                        return index + 1;

                    break;
                default:
                    break;
            }
        }

        return tokens.Length;
    }

    [GeneratedRegex("""
        (?<comment>--\[(?<equals>=*)\[.*?\]\k<equals>\]|--[^\r\n]*)
        | "(?:\\.|[^"\\])*" | '(?:\\.|[^'\\])*'
        | [A-Za-z_]\w* | [+-]?[0-9][\w.+-]* | \S
        """, RegexOptions.IgnorePatternWhitespace | RegexOptions.Singleline | RegexOptions.CultureInvariant, RegexTimeoutMilliseconds)]
    private static partial Regex ConfigTokens();
}
