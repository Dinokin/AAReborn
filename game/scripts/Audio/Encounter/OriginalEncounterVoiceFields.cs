using AAReborn.Gameplay.Encounters;

namespace AAReborn.Audio.Encounter;

internal static class OriginalEncounterVoiceFields
{
    internal static int ParseOptionalPartMask(string field) => field == "-" ? -1 : EncounterStyle.PartsMask(field);

    internal static int ParseOptionalRequirement(string field) => int.TryParse(field, out int requirement) ? requirement : (int)EncounterVoiceRequirement.Unspecified;
}