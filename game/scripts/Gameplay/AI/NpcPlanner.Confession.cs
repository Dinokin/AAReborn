using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.AI;

internal readonly record struct CampusLoveRanks(bool Highest, bool MatchesPreviousLoveRecord);

internal sealed partial class NpcPlanner
{
    private void EmitConfessionActionFlags(
        SortedSet<int> coefficientRows,
        int actorSeat,
        int[] roster,
        CampusSocialState social)
    {
        const int conversationContestCompetitorHistoryType = 23;
        const int loverCountThreshold = 9;
        // 57B1E0 adds these active predicates in the native confession column.
        bool hasCharmingTrait = social.HasTrait(actorSeat, 4);

        AddCoefficientRowIf(coefficientRows, 46, hasCharmingTrait);
        bool strongLoveTargetHasNoLover = roster.Any(
            loveTargetSeat => social.RelationshipLevel(actorSeat, loveTargetSeat, 0) == 0 && !HasLover(loveTargetSeat));

        AddCoefficientRowIf(coefficientRows, 164, strongLoveTargetHasNoLover);
        bool hasCurrentClassConversationContestLoss = social.HasHistoryEvent(
            actorSeat,
            conversationContestCompetitorHistoryType,
            0,
            0);

        AddCoefficientRowIf(coefficientRows, 197, hasCurrentClassConversationContestLoss);
        bool hasStrongLoveMatrixTarget = Enumerable.Range(0, GameSession.SeatCount).Any(
            matrixTargetSeat => social.OrdinaryMatrixLevel(actorSeat, matrixTargetSeat, 0) == 0);

        AddCoefficientRowIf(coefficientRows, 204, hasStrongLoveMatrixTarget);
        bool hasModerateLoveMatrixTarget = Enumerable.Range(0, GameSession.SeatCount).Any(
            matrixTargetSeat => social.OrdinaryMatrixLevel(actorSeat, matrixTargetSeat, 0) == 1);

        AddCoefficientRowIf(coefficientRows, 205, hasModerateLoveMatrixTarget);
        bool unpartneredActorWithManyPartneredRosterMembers = !HasLover(actorSeat) && roster.Count(
            HasLover) > loverCountThreshold;

        AddCoefficientRowIf(coefficientRows, 222, unpartneredActorWithManyPartneredRosterMembers);

        bool HasLover(int ownerSeat)
        {
            return roster.Any(
                loverSeat => social.HasLover(ownerSeat, loverSeat)) || social.HasLover(ownerSeat, actorSeat);
        }

    }
}
