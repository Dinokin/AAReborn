namespace AAReborn.Gameplay.Class;

internal enum EncounterCounterKind
{
    PairEncounters = 0,
    VaginalContacts = 1,
    AnalContacts = 2,
    ProtectionUses = 3,
    CombinedClimaxes = 4,
    SharedClimaxes = 5,
    WeightedFinishes = 6,
    InternalFinishes = 7,
    AnalFinishes = 8,
    OralFinishes = 9,
    OwnerRouteFlags = 10,
    RiskyInternalFinishes = 11,
    OtherRouteFlags = 12,
    VaginalRefusals = 13,
    AnalRefusals = 14,
    IntelligenceAssessment = 15,
    StrengthAssessment = 16,
    ClubAssessment = 17,
    IntelligenceRank = 18,
    StrengthRank = 19,
    EncounterTotal = 20,
    UniquePartners = 21
}

internal sealed record EncounterCounterProgress(EncounterCounterKind Kind, int? CounterpartSeat, int Count);
