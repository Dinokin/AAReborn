using System.Text;
using AAReborn.Formats;
using AAReborn.Storage.Installation;

namespace AAReborn.AssetLoading;

internal sealed class SubtitleCatalog
{
    private static readonly UTF8Encoding SubtitleEncoding = new(false, true);

    private readonly Dictionary<string, string> _entries;

    private SubtitleCatalog(Dictionary<string, string> entries) => _entries = entries;

    internal static SubtitleCatalog Empty { get; } = new(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

    internal static SubtitleCatalog Load(IInstallationFiles installation, Func<string, byte[]?> readFile)
    {
        string[] files;

        try
        {
            files = installation.FilesIn(Path.Combine(installation.GetRebornDirectory(), "subtitles")).Where(file => Path.GetExtension(file).Equals(".txt", StringComparison.OrdinalIgnoreCase)).ToArray();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Empty;
        }

        // DEVIATION: original used filesystem order and case-sensitive keys; now uses ordinal order and case-insensitive keys. Reason: stable precedence and the voice resolver's casing rules.
        Array.Sort(files, StringComparer.Ordinal);
        var entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (string file in files)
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
            {
                if (SubtitleFile.ParseLine(line) is { } subtitle)
                    entries[subtitle.VoiceMemberName] = subtitle.Text;
            }
        }

        return new SubtitleCatalog(entries);
    }

    internal string? Find(string voiceMemberName) => _entries.TryGetValue(voiceMemberName, out string? text) ? text : null;
}