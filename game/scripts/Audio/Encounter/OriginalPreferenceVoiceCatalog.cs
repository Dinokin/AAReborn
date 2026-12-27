using AAReborn.AssetLoading;
using AAReborn.Formats.Original;

namespace AAReborn.Audio.Encounter;

internal sealed record PreferenceVoiceEntry(string Key, int VoiceId, string[] Links, int RestrictedVocabulary, int Expression, int SelfParts, int PartnerParts, int FirstExperience, int FemalePair, string Stem);

internal static class OriginalPreferenceVoiceCatalog
{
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

    internal static PreferenceVoiceEntry[]? Load() => Assets.Instance.ReadMember(OriginalTableFiles.Encounters, "H_TasteHitVoice.lst") is { } table ? Read(table) : null;

    private static PreferenceVoiceEntry[] Read(byte[] tableBytes)
    {
        string text = OriginalTableFormat.DecodeShiftJis(tableBytes);
        var entries = new List<PreferenceVoiceEntry>();

        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1))
        {
            string[] preferenceRow = line.TrimEnd('\r').Split('\t', StringSplitOptions.TrimEntries);

            if (preferenceRow.Length < MinimumColumnCount || !int.TryParse(preferenceRow[VoiceIdColumn], out int voiceId))
                continue;

            string[] linkedKeys = preferenceRow[LinksColumn] == "-" ? [] : preferenceRow[LinksColumn].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            int selfPartMask = OriginalEncounterVoiceCatalog.ParseOptionalPartMask(preferenceRow[SelfPartsColumn]);
            int partnerPartMask = OriginalEncounterVoiceCatalog.ParseOptionalPartMask(preferenceRow[PartnerPartsColumn]);

            entries.Add(new PreferenceVoiceEntry(preferenceRow[KeyColumn], voiceId, linkedKeys, OriginalEncounterVoiceCatalog.ParseOptionalRequirement(preferenceRow[VocabularyColumn]), OriginalEncounterVoiceCatalog.ParseOptionalRequirement(preferenceRow[ExpressionColumn]), selfPartMask, partnerPartMask, OriginalEncounterVoiceCatalog.ParseOptionalRequirement(preferenceRow[FirstExperienceColumn]), OriginalEncounterVoiceCatalog.ParseOptionalRequirement(preferenceRow[FemalePairColumn]),
                preferenceRow[StemColumn]));
        }

        return entries.ToArray();
    }
}