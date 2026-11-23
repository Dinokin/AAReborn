using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.AI;

internal readonly record struct CampusIdleChoice(int DurationMs, int SecondaryMs, int? TurnStep);

internal readonly record struct CampusIdlePoseChoice(IdleGreetingPhase Phase, CampusGesture Gesture, int? DurationMs);

internal static class CampusIdleRules
{
    private const int FallenMinimumMilliseconds = 11000;
    private const int FallenDelayChoices = 4001;
    private const int StandingMinimumMilliseconds = 3000;
    private const int StandingDelayChoices = 3001;
    private const int TurnStepChoices = 8;
    private const int SecondaryMinimumMilliseconds = 3000;
    private const int SecondaryDelayChoices = 2001;

    private const int IdlePoseMinimumMilliseconds = 30000;
    private const int IdlePoseDelayChoices = 30001;
    private const int IdlePoseVirtueRollChoices = 100;
    private const int IdlePoseAlternativeRollChoices = 10;
    private const int IdlePoseAlternativeThreshold = 3;

    internal static CampusIdlePoseChoice? SelectGreetingPose(bool isolatedAndAroused, Func<int> readVirtue, Func<bool> angryAwayFromPlayer, Func<int> draw)
    {
        if (isolatedAndAroused)
        {
            int virtue = readVirtue();
            int roll = draw() % IdlePoseVirtueRollChoices;
            int maximumVirtueRollInclusive = virtue switch
            {
                0 => 99,
                1 => 79,
                2 => 49,
                3 => 19,
                _ => -1,
            };
            if (roll <= maximumVirtueRollInclusive)
                return new(IdleGreetingPhase.Observation, CampusGesture.EncounterObservation, IdlePoseMinimumMilliseconds + draw() % IdlePoseDelayChoices);
        }

        return angryAwayFromPlayer() && draw() % IdlePoseAlternativeRollChoices < IdlePoseAlternativeThreshold
            ? new(IdleGreetingPhase.Alternative, CampusGesture.FightReceive0, null) : null;
    }

    // 5775D0 -> 577580/577460. Constants are instruction-owned, not PPX coefficients.
    internal static CampusIdleChoice Select(Func<int> draw, bool allowTurn, bool fallen)
    {
        int duration = fallen ? FallenMinimumMilliseconds + draw() % FallenDelayChoices : StandingMinimumMilliseconds + draw() % StandingDelayChoices;
        int? turn = !fallen && allowTurn ? draw() % TurnStepChoices : null;
        int secondary = SecondaryMinimumMilliseconds + draw() % SecondaryDelayChoices;

        return new(duration, secondary, turn);
    }
}
