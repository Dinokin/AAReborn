using System.Text;

internal sealed class EncounterPreferenceVoices
{
    internal sealed record Entry(
        string Key,
        int VoiceId,
        string[] Links,
        int RestrictedVocabulary,
        int Expression,
        int SelfParts,
        int PartnerParts,
        int FirstExperience,
        int FemalePair,
        string Stem)
    {
        // 497E80 creates a non-looping type-12 record with native priority B (4).
        internal EncounterVoiceTable.Entry Voice
        {
            get
            {
                return new(
                    VoiceId,
                    Stem,
                    12,
                    false,
                    -1,
                    4,
                    false,
                    -1,
                    -1,
                    -1,
                    -1,
                    -1,
                    -1,
                    false,
                    []);
            }
        }
    }

    internal sealed record Context(
        int SelfParts,
        int PartnerParts,
        int Compatibility,
        bool Expression,
        bool FirstExperience,
        bool FemalePair);

    private readonly Entry[] _entries;
    private readonly Dictionary<string, Entry> _byKey;

    internal EncounterPreferenceVoices(byte[] bytes)
    {
        var text = CodePagesEncodingProvider.Instance.GetEncoding(932)!.GetString(bytes);
        _entries = text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Skip(1)
            .Select(
                line => line.TrimEnd('\r').Split('\t', StringSplitOptions.TrimEntries))
            .Where(
                row => row.Length >= 10 && int.TryParse(row[1], out _))
            .Select(
                row => new Entry(
                    row[0],
                    int.Parse(row[1]),
                    row[2] == "-" ? [] : row[2].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                    Flag(row[3]),
                    Flag(row[4]),
                    row[5] == "-" ? -1 : EncounterVoiceTable.Parts(row[5]),
                    row[6] == "-" ? -1 : EncounterVoiceTable.Parts(row[6]),
                    Flag(row[7]),
                    Flag(row[8]),
                    row[9]))
            .ToArray();
        _byKey = _entries.ToDictionary(
            entry => entry.Key,
            StringComparer.OrdinalIgnoreCase);
    }

    // 498E20 selects an eligible A entry, then one of its eligible linked B entries.
    // The owner queues the two records only if both are present (49AE40).
    internal (Entry First, Entry Second)? Select(Context context, Func<int> draw)
    {
        var first = _entries.Where(
            entry => entry.Key.StartsWith('A') && Matches(entry, context)).ToArray();
        if (first.Length == 0)
        {
            return null;
        }

        var selected = first[(int)((uint)draw() % (uint)first.Length)];
        var linked = selected.Links.Where(_byKey.ContainsKey)
            .Select(
                key => _byKey[key])
            .Where(
                entry => Matches(entry, context))
            .ToArray();

        return linked.Length == 0 ? null : (selected, linked[(int)((uint)draw() % (uint)linked.Length)]);
    }

    private static bool Matches(Entry entry, Context state)
    {
        return !(entry.RestrictedVocabulary == 1 && state.Compatibility > 2) &&
        Match(entry.Expression, state.Expression) &&
        (entry.SelfParts == -1 || (entry.SelfParts & state.SelfParts) != 0) &&
        (entry.PartnerParts == -1 || (entry.PartnerParts & state.PartnerParts) != 0) &&
        Match(entry.FirstExperience, state.FirstExperience) &&
        (entry.FemalePair == 1 || entry.FemalePair == -1 && state.FemalePair || entry.FemalePair == 0 && !state.FemalePair);
    }

    private static int Flag(string value)
    {
        return int.TryParse(value, out int number) ? number : -1;
    }

    private static bool Match(int expected, bool value)
    {
        return expected == -1 || (expected != 0) == value;
    }
}
