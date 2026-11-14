using System.Text;

internal sealed class EncounterPreferenceVoices
{
    private enum OptionalFlag
    {
        Unspecified = -1,
        Disabled = 0,
        Enabled = 1,
    }

    private enum FemalePairRequirement
    {
        FemaleOnly = -1,
        OppositeOnly = 0,
        Any = 1,
    }

    private const int TableCodePage = 932;
    private const int PreferenceVoicePriority = 4;
    private const int MaximumRestrictedVocabularyBand = 2;
    private const int KeyColumn = 0;
    private const int VoiceIdColumn = 1;
    private const int LinksColumn = 2;
    private const int VocabularyColumn = 3;
    private const int ExpressionColumn = 4;
    private const int SelfPartsColumn = 5;
    private const int PartnerPartsColumn = 6;
    private const int FirstExperienceColumn = 7;
    private const int FemalePairColumn = 8;
    private const int StemColumn = 9;
    private const int MinimumColumnCount = 10;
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
                    (int)EncounterVoiceKind.Preference,
                    false,
                    -1,
                    PreferenceVoicePriority,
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

    internal readonly record struct VoicePair(Entry First, Entry Second);

    private readonly Entry[] _entries;
    private readonly Dictionary<string, Entry> _byKey;

    internal EncounterPreferenceVoices(byte[] bytes)
    {
        var text = CodePagesEncodingProvider.Instance.GetEncoding(TableCodePage)!.GetString(bytes);
        _entries = text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Skip(1)
            .Select(
                line => line.TrimEnd('\r').Split('\t', StringSplitOptions.TrimEntries))
            .Where(
                row => row.Length >= MinimumColumnCount && int.TryParse(row[VoiceIdColumn], out _))
            .Select(
                row =>
                {
                    string computedKey10 = row[KeyColumn];
                    int computedVoiceId = int.Parse(row[VoiceIdColumn]);
                    string[] computedLinks = row[LinksColumn] == "-" ? [] : row[LinksColumn].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    int computedRestrictedVocabulary = Flag(row[VocabularyColumn]);
                    int computedExpression2 = Flag(row[ExpressionColumn]);
                    int computedSelfParts2 = row[SelfPartsColumn] == "-" ? -1 : EncounterVoiceTable.Parts(row[SelfPartsColumn]);
                    int computedPartnerParts2 = row[PartnerPartsColumn] == "-" ? -1 : EncounterVoiceTable.Parts(row[PartnerPartsColumn]);
                    int computedFirstExperience2 = Flag(row[FirstExperienceColumn]);
                    int computedFemalePair2 = Flag(row[FemalePairColumn]);

                    return new Entry(
                        computedKey10,
                        computedVoiceId,
                        computedLinks,
                        computedRestrictedVocabulary,
                        computedExpression2,
                        computedSelfParts2,
                        computedPartnerParts2,
                        computedFirstExperience2,
                        computedFemalePair2,
                        row[StemColumn]);
                })
            .ToArray();
        _byKey = _entries.ToDictionary(
            entry => entry.Key,
            StringComparer.OrdinalIgnoreCase);
    }

    // 498E20 selects an eligible A entry, then one of its eligible linked B entries.
    // The owner queues the two records only if both are present (49AE40).
    internal VoicePair? Select(Context context, Func<int> draw)
    {
        var first = _entries.Where(
            entry => entry.Key.StartsWith('A') && Matches(entry, context)).ToArray();
        if (first.Length == 0)
        {
            return null;
        }

        var selected = first[(int)((uint)draw() % (uint)first.Length)];
        var linked = selected.Links.Where(
            _byKey.ContainsKey)
            .Select(
                key => _byKey[key])
            .Where(
                entry => Matches(entry, context))
            .ToArray();

        if (linked.Length == 0)
        {
            return null;
        }

        var second = linked[(int)((uint)draw() % (uint)linked.Length)];

        return new(selected, second);
    }

    private static bool Matches(Entry entry, Context state)
    {
        return !(entry.RestrictedVocabulary == (int)OptionalFlag.Enabled && state.Compatibility > MaximumRestrictedVocabularyBand) &&
        Match(entry.Expression, state.Expression) &&
        (entry.SelfParts == -1 || (entry.SelfParts & state.SelfParts) != 0) &&
        (entry.PartnerParts == -1 || (entry.PartnerParts & state.PartnerParts) != 0) &&
        Match(entry.FirstExperience, state.FirstExperience) &&
        ((FemalePairRequirement)entry.FemalePair switch
        {
            FemalePairRequirement.Any => true,
            FemalePairRequirement.FemaleOnly => state.FemalePair,
            FemalePairRequirement.OppositeOnly => !state.FemalePair,
            _ => false,
        });
    }

    private static int Flag(string value)
    {
        return int.TryParse(value, out int number) ? number : (int)OptionalFlag.Unspecified;
    }

    private static bool Match(int expected, bool value)
    {
        return expected == (int)OptionalFlag.Unspecified || (expected != (int)OptionalFlag.Disabled) == value;
    }
}
