using System.Text;
using System.Text.RegularExpressions;
using AAReborn.Formats;

using AAReborn.Storage.Installation;

namespace AAReborn.AssetLoading;

internal readonly record struct SubtitleSubstitutions(string? SubjectName = null, string? InitiatorItem = null, string? RecipientItem = null, string? MeetingRoomName = null);

internal sealed class SubtitleCatalog
{
    private static readonly UTF8Encoding SubtitleEncoding = new(false, true);
    internal static SubtitleCatalog Empty { get; } = new(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

    private readonly Dictionary<string, string> _entries;

    private SubtitleCatalog(Dictionary<string, string> entries)
    {
        _entries = entries;
    }

    internal static SubtitleCatalog Load(IInstallationFiles installation, Func<string, byte[]?> readFile)
    {
        string[] files;
        try
        {
            files = installation.FilesIn(Path.Combine(Path.GetDirectoryName(installation.DataDirectory) ?? "", "AAReborn", "subtitles")).Where(file => Path.GetExtension(file).Equals(".txt", StringComparison.OrdinalIgnoreCase)).ToArray();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Empty;
        }

        // DEVIATION: original used filesystem order and case-sensitive keys; now uses ordinal order and case-insensitive keys. Reason: stable precedence and the voice resolver's casing rules.
        Array.Sort(files, StringComparer.Ordinal);
        var entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            string text;
            try
            {
                if (readFile(file) is not { } bytes)
                    continue;

                text = SubtitleEncoding.GetString(bytes);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or DecoderFallbackException)
            {
                continue;
            }

            using var reader = new StringReader(text);
            while (reader.ReadLine() is { } line)
                if (SubtitleFile.ParseLine(line) is { } subtitle)
                    entries[subtitle.VoiceMemberName] = subtitle.Text;
        }

        return new SubtitleCatalog(entries);
    }

    internal string? Find(string voiceMemberName, SubtitleSubstitutions substitutions = default)
    {
        if (!_entries.TryGetValue(voiceMemberName, out var text))
            return null;

        // DEVIATION: original reused the last resolved subject; now uses the current line's subject. Reason: concurrent speakers have independent topics.
        // DEVIATION: original only substituted the subject marker; now also fills trade and meeting markers. Reason: show the selected items and room in campus requests.
        var caption = Regex.Replace(text, "[@$#*]", ResolveMarker);

        return string.IsNullOrWhiteSpace(caption) ? null : caption;

        string ResolveMarker(Match marker)
        {
            return marker.ValueSpan[0] switch
            {
                '@' => substitutions.SubjectName ?? "",
                '$' => substitutions.InitiatorItem ?? "$",
                '#' => substitutions.RecipientItem ?? "#",
                '*' => substitutions.MeetingRoomName ?? "*",
                _ => marker.Value
            };
        }
    }
}
