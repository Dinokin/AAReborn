internal readonly record struct CampusIdleChoice(int DurationMs, int SecondaryMs, int? TurnStep);

internal static class CampusIdleRules
{
    // 5775D0 -> 577580/577460. Constants are instruction-owned, not PPX coefficients.
    internal static CampusIdleChoice Select(Func<int> draw, bool allowTurn, bool fallen)
    {
        int duration = fallen ? 11000 + draw() % 4001 : 3000 + draw() % 3001;
        int? turn = !fallen && allowTurn ? draw() % 8 : null;
        int secondary = 3000 + draw() % 2001;

        return new(duration, secondary, turn);
    }
}
