using Godot;

namespace AAReborn.Gameplay.Encounters;

internal sealed record CampusEncounterInterruptionResult(
    CampusEncounterInterruption Interruption,
    int Response,
    int Choice,
    int? WinnerSeat,
    bool Restart);
