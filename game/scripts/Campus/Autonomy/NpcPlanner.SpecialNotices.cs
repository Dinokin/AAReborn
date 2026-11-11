internal sealed partial class NpcPlanner
{
    private float SpecialAttackActionWeight(float weight, int column, SchoolPeriod period, int seat,
        CampusSocialState social)
    {
        // Remaining nonunit coefficients for native action columns70/71.
        weight = Apply(weight, _actionFactors, 12, column, period != SchoolPeriod.Evening);
        return Apply(weight, _actionFactors, 95, column, social.HasTrait(seat, 37));
    }

    private float SpecialAttackRecipientWeight(float weight, int column, int recipient, CampusSocialState social) =>
        Apply(weight, _targetFactors, 115, column, social.HasTrait(recipient, 38));
}
