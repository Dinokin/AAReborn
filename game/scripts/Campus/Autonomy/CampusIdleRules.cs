internal readonly record struct CampusIdleChoice(int DurationMs, int SecondaryMs, int? TurnStep);

internal static class CampusIdleRules
{
    private const int FallenMinimumMilliseconds = 11000;
    private const int FallenDelayChoices = 4001;
    private const int StandingMinimumMilliseconds = 3000;
    private const int StandingDelayChoices = 3001;
    private const int TurnStepChoices = 8;
    private const int SecondaryMinimumMilliseconds = 3000;
    private const int SecondaryDelayChoices = 2001;

    // 5775D0 -> 577580/577460. Constants are instruction-owned, not PPX coefficients.
    internal static CampusIdleChoice Select(Func<int> draw, bool allowTurn, bool fallen)
    {
        int duration = fallen ? FallenMinimumMilliseconds + draw() % FallenDelayChoices : StandingMinimumMilliseconds + draw() % StandingDelayChoices;
        int? turn = !fallen && allowTurn ? draw() % TurnStepChoices : null;
        int secondary = SecondaryMinimumMilliseconds + draw() % SecondaryDelayChoices;

        return new(duration, secondary, turn);
    }
}
