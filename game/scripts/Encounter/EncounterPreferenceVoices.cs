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

    internal EncounterPreferenceVoices(byte[] tableBytes)
    {
        var text = CodePagesEncodingProvider.Instance.GetEncoding(TableCodePage)!.GetString(tableBytes);
        _entries = text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Skip(1)
            .Select(
                line => line.TrimEnd('\r').Split('\t', StringSplitOptions.TrimEntries))
            .Where(
                preferenceRow => preferenceRow.Length >= MinimumColumnCount && int.TryParse(preferenceRow[VoiceIdColumn], out _))
            .Select(
                preferenceRow =>
                {
                    string entryKey = preferenceRow[KeyColumn];
                    int voiceId = int.Parse(preferenceRow[VoiceIdColumn]);
                    string[] linkedKeys = preferenceRow[LinksColumn] == "-" ? [] : preferenceRow[LinksColumn].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    int vocabularyRequirement = ParseRequirementValue(preferenceRow[VocabularyColumn]);
                    int expressionRequirement = ParseRequirementValue(preferenceRow[ExpressionColumn]);
                    int selfPartMask = preferenceRow[SelfPartsColumn] == "-" ? -1 : EncounterVoiceTable.Parts(preferenceRow[SelfPartsColumn]);
                    int partnerPartMask = preferenceRow[PartnerPartsColumn] == "-" ? -1 : EncounterVoiceTable.Parts(preferenceRow[PartnerPartsColumn]);
                    int firstExperienceRequirement = ParseRequirementValue(preferenceRow[FirstExperienceColumn]);
                    int femalePairRequirement = ParseRequirementValue(preferenceRow[FemalePairColumn]);

                    return new Entry(
                        entryKey,
                        voiceId,
                        linkedKeys,
                        vocabularyRequirement,
                        expressionRequirement,
                        selfPartMask,
                        partnerPartMask,
                        firstExperienceRequirement,
                        femalePairRequirement,
                        preferenceRow[StemColumn]);
                })
            .ToArray();
        _byKey = _entries.ToDictionary(
            preferenceEntry => preferenceEntry.Key,
            StringComparer.OrdinalIgnoreCase);
    }

    // 498E20 selects an eligible A entry, then one of its eligible linked B entries.
    // The owner queues the two records only if both are present (49AE40).
    internal VoicePair? Select(Context context, Func<int> draw)
    {
        var firstCandidates = _entries.Where(
            candidateEntry => candidateEntry.Key.StartsWith('A') && Matches(candidateEntry, context)).ToArray();
        if (firstCandidates.Length == 0)
        {
            return null;
        }

        var firstEntry = firstCandidates[(int)((uint)draw() % (uint)firstCandidates.Length)];
        var linked = firstEntry.Links.Where(
            _byKey.ContainsKey)
            .Select(
                linkedKey => _byKey[linkedKey])
            .Where(
                linkedEntry => Matches(linkedEntry, context))
            .ToArray();

        if (linked.Length == 0)
        {
            return null;
        }

        var secondEntry = linked[(int)((uint)draw() % (uint)linked.Length)];

        return new(firstEntry, secondEntry);
    }

    private static bool Matches(Entry entry, Context context)
    {
        return !(entry.RestrictedVocabulary == (int)OptionalFlag.Enabled && context.Compatibility > MaximumRestrictedVocabularyBand) &&
        Match(entry.Expression, context.Expression) &&
        (entry.SelfParts == -1 || (entry.SelfParts & context.SelfParts) != 0) &&
        (entry.PartnerParts == -1 || (entry.PartnerParts & context.PartnerParts) != 0) &&
        Match(entry.FirstExperience, context.FirstExperience) &&
        ((FemalePairRequirement)entry.FemalePair switch
        {
            FemalePairRequirement.Any => true,
            FemalePairRequirement.FemaleOnly => context.FemalePair,
            FemalePairRequirement.OppositeOnly => !context.FemalePair,
            _ => false,
        });
    }

    private static int ParseRequirementValue(string cellText)
    {
        return int.TryParse(cellText, out int requirementValue) ? requirementValue : (int)OptionalFlag.Unspecified;
    }

    private static bool Match(int expected, bool actualValue)
    {
        return expected == (int)OptionalFlag.Unspecified || (expected != (int)OptionalFlag.Disabled) == actualValue;
    }
}
