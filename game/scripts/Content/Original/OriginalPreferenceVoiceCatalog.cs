using System.Text;
using AAReborn.Audio.Encounter;
using Entry = AAReborn.Audio.Encounter.EncounterPreferenceVoices.Entry;

namespace AAReborn.Content.Original;

internal static class OriginalPreferenceVoiceCatalog
{
    private const int TableCodePage = 932;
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

    internal static Entry[] Read(byte[] tableBytes)
    {
        var text = CodePagesEncodingProvider.Instance.GetEncoding(TableCodePage)!.GetString(tableBytes);
        return text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Skip(1)
            .Select(line => line.TrimEnd('\r').Split('\t', StringSplitOptions.TrimEntries))
            .Where(preferenceRow => preferenceRow.Length >= MinimumColumnCount && int.TryParse(preferenceRow[VoiceIdColumn], out _))
            .Select(preferenceRow =>
            {
                string entryKey = preferenceRow[KeyColumn];
                int voiceId = int.Parse(preferenceRow[VoiceIdColumn]);
                string[] linkedKeys = preferenceRow[LinksColumn] == "-" ? [] : preferenceRow[LinksColumn].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                int vocabularyRequirement = ParseRequirementValue(preferenceRow[VocabularyColumn]);
                int expressionRequirement = ParseRequirementValue(preferenceRow[ExpressionColumn]);
                int selfPartMask = preferenceRow[SelfPartsColumn] == "-" ? -1 : EncounterStyle.PartsMask(preferenceRow[SelfPartsColumn]);
                int partnerPartMask = preferenceRow[PartnerPartsColumn] == "-" ? -1 : EncounterStyle.PartsMask(preferenceRow[PartnerPartsColumn]);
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
    }

    private static int ParseRequirementValue(string text)
    {
        return int.TryParse(text, out int requirement) ? requirement : -1;
    }
}
