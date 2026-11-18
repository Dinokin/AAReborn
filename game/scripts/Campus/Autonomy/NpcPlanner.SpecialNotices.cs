internal sealed partial class NpcPlanner
{
    private const int SpecialAttackBeforeEveningRow = 12;
    private const int SpecialAttackLuckyTrait = 37;
    private const int SpecialAttackLuckyTraitRow = 95;

    private float SpecialAttackActionWeight(
        float actionWeight,
        int actionFactorColumn,
        CampusPeriod period,
        int actorSeat,
        CampusSocialState social)
    {
        // Remaining nonunit coefficients for native action columns70/71.
        float weightBeforePeriodFactor = actionWeight;
        float[][] periodFactors = _actionFactors;
        int periodFactorColumn = actionFactorColumn;
        bool isBeforeEvening = period != CampusPeriod.Evening;
        actionWeight = Apply(
            weightBeforePeriodFactor,
            periodFactors,
            SpecialAttackBeforeEveningRow,
            periodFactorColumn,
            isBeforeEvening);

        float weightBeforeLuckyFactor = actionWeight;
        float[][] luckyFactors = _actionFactors;
        int luckyFactorColumn = actionFactorColumn;
        bool hasLuckyTrait = social.HasTrait(actorSeat, SpecialAttackLuckyTrait);

        return Apply(
            weightBeforeLuckyFactor,
            luckyFactors,
            SpecialAttackLuckyTraitRow,
            luckyFactorColumn,
            hasLuckyTrait);
    }
}
