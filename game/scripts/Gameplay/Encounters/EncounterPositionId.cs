namespace AAReborn.Gameplay.Encounters;

internal enum EncounterStyleCategory
{
    Caress = 0,
    Oral = 1,
    Mutual = 2,
    Vaginal = 3,
    Anal = 4,
    CaressClimax = 5,
    OralClimax = 6,
    VaginalClimax = 7,
    AnalClimax = 8
}

internal enum EncounterPairMode
{
    Mixed = 0,
    Female = 1,
    Male = 2,
}

internal readonly record struct EncounterPositionId(string Stem, string Name, EncounterStyleCategory Category);
