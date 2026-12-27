using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.AI;

internal sealed partial class NpcPlanner
{
    private void EmitConfessionActionFlags(CoefficientRows coefficientRows, int actorSeat, int[] roster, CampusSocialState social)
    {
        const int loverCountThreshold = 9;
        // 57B1E0 adds these active predicates in the native confession column.
        EmitCharmingTraitFlag(coefficientRows, actorSeat, social);
        bool strongLoveTargetHasNoLover = roster.Any(loveTargetSeat => social.RelationshipLevel(actorSeat, loveTargetSeat, 0) == 0 && !HasLover(loveTargetSeat));

        AddCoefficientRowIf(coefficientRows, 164, strongLoveTargetHasNoLover);
        EmitConversationContestLossFlag(coefficientRows, actorSeat, social);
        EmitLoveMatrixFlags(coefficientRows, actorSeat, social);
        bool unpartneredActorWithManyPartneredRosterMembers = !HasLover(actorSeat) && roster.Count(HasLover) > loverCountThreshold;

        AddCoefficientRowIf(coefficientRows, 222, unpartneredActorWithManyPartneredRosterMembers);

        bool HasLover(int ownerSeat)
        {
            return roster.Any(loverSeat => social.HasLover(ownerSeat, loverSeat)) || social.HasLover(ownerSeat, actorSeat);
        }
    }
}