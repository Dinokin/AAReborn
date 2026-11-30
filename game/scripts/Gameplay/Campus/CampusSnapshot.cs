using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using Godot;

namespace AAReborn.Gameplay.Campus;

internal sealed record CampusSnapshot(CampusPeriodCheckpoint Clock, CampusWorldCheckpoint World, CampusAutonomyCheckpoint Autonomy, CampusPlayerCheckpoint Player)
{
    internal required CampusSocialCheckpoint Social { get; init; }
    internal required CampusSessionCheckpoint Session { get; init; }
    internal required CampusPresentationCheckpoint VisibleState { get; init; }
}

internal sealed record CampusSessionCheckpoint(double PlaytimeMs, CampusRandomState Random, IReadOnlyDictionary<int, Guid> CharacterIds, IReadOnlyDictionary<int, Guid> RemovedCharacterIds);

internal sealed record CampusPlayerCheckpoint(CampusPlayerActivitiesCheckpoint Activities, CampusPlayerTravelActionsCheckpoint Travel, int PeriodNewcomer, bool PregnancyExpulsionPending)
{
    internal bool AutoPlayerControl { get; init; }
}

internal sealed record CampusPlayerTravelActionsCheckpoint
{
    internal Transform3D? ClothesArrival { get; init; }
    internal Transform3D? ClubDeskArrival { get; init; }
    internal Transform3D? StatueArrival { get; init; }
    internal CampusEncounterRequest? SpecialDoorEncounter { get; init; }
    internal CampusEncounterRequest? SkipClassEncounter { get; init; }
    internal CampusEncounterRequest? GroupEncounterApproach { get; init; }
}
