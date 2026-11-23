using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.AI;

internal sealed partial class NpcPlanner
{
    private const int PlannerPregnancyRevealAction = (int)CampusAction.RevealPregnancy;

    private static bool CanPlanPregnancyReveal(int speakerSeat, IReadOnlyList<NpcCandidate> targets, CampusSocialState social)
    {
        foreach (var candidate in targets)
        {
            if (social.PregnancyReveal(speakerSeat, candidate.Seat) is not null)
            {
                return true;
            }
        }

        return false;
    }
}
