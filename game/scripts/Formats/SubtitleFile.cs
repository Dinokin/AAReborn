using System.Text.RegularExpressions;

namespace AAReborn.Formats;

internal sealed record SubtitleEntry(string VoiceMemberName, string Text);

internal static class SubtitleFile
{
    private static readonly Regex SubtitleRow = new("""[ \t\f\v\r]*([A-Za-z0-9_.]+).+"(.*)"[ \t\f\v\r]*$""", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    internal static SubtitleEntry? ParseLine(string line)
    {
        Match match = SubtitleRow.Match(line);

        return match.Success ? new SubtitleEntry(match.Groups[1].Value, match.Groups[2].Value) : null;
    }
}