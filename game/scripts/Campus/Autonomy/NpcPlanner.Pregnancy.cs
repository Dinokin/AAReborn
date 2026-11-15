internal sealed partial class NpcPlanner
{
    private const int PlannerPregnancyReveal88 = (int)CampusAction.RevealPregnancy;

    private static bool CanPlanPregnancyReveal(int seat, IReadOnlyList<NpcCandidate> targets, CampusSocialState social)
    {
        foreach (var candidate in targets)
        {
            if (social.PregnancyReveal(seat, candidate.Seat) is not null)
            {
                return true;
            }
        }

        return false;
    }
}
