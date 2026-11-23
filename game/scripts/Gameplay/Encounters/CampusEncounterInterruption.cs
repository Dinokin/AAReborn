using Godot;

namespace AAReborn.Gameplay.Encounters;

internal sealed record CampusEncounterInterruption(
    int ObserverSeat,
    int ActionId,
    int TargetSeat,
    int OtherSeat);
