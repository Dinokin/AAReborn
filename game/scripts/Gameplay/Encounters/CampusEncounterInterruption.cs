namespace AAReborn.Gameplay.Encounters;

internal sealed record CampusEncounterInterruption(int ObserverSeat, int ActionId, int TargetSeat, int OtherSeat);
internal sealed record CampusEncounterInterruptionResult(CampusEncounterInterruption Interruption, int Response, int Choice, int? WinnerSeat, bool Restart);