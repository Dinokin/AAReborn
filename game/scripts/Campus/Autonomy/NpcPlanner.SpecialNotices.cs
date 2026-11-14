internal sealed partial class NpcPlanner
{
    private const int SpecialAttackBeforeEveningRow = 12;
    private const int SpecialAttackTrait37 = 37;
    private const int SpecialAttackTrait37Row = 95;

    private float SpecialAttackActionWeight(
        float weight,
        int column,
        CampusPeriod period,
        int seat,
        CampusSocialState social)
    {
        // Remaining nonunit coefficients for native action columns70/71.
        float computedWeight2 = weight;
        float[][] computedTable3 = _actionFactors;
        int computedColumn5 = column;
        bool computedEnabled21 = period != CampusPeriod.Evening;
        weight = Apply(
            computedWeight2,
            computedTable3,
            SpecialAttackBeforeEveningRow,
            computedColumn5,
            computedEnabled21);

        float computedWeight = weight;
        float[][] computedTable = _actionFactors;
        int computedColumn = column;
        bool computedEnabled = social.HasTrait(seat, SpecialAttackTrait37);

        return Apply(
            computedWeight,
            computedTable,
            SpecialAttackTrait37Row,
            computedColumn,
            computedEnabled);
    }
}
