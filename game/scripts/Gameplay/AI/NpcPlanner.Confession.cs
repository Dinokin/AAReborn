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

    private void EmitConfessionRecipientFlags(
        SortedSet<int> coefficientRows,
        int actorSeat,
        NpcCandidate recipientCandidate,
        ClassData details,
        CampusSocialState social,
        int love,
        bool lover)
    {
        // 57E960 evaluates direction-specific target opinions and affinity ranks.
        int recipient = recipientCandidate.Seat;
        int virtue = social.Virtue(actorSeat);
        bool sameGender = details.Roster[actorSeat].Gender == details.Roster[recipient].Gender;
        int orientation = OrientationPair(actorSeat, sameGender, social);
        var (highest, matchesPreviousLoveRecord) = LoveRanks(actorSeat, recipient, social);
        bool devoted = social.HasTrait(actorSeat, 25);
        bool recipientHasOtherLover = social.HasOtherLover(recipient, actorSeat);
        bool actorOrientationRejectsRecipientGender = orientation < 0;

        AddCoefficientRowIf(coefficientRows, 29, actorOrientationRejectsRecipientGender);
        bool bothOrientationsRejectPairing = orientation < 0 && OrientationPair(recipient, sameGender, social) < 0;

        AddCoefficientRowIf(coefficientRows, 34, bothOrientationsRejectPairing);
        bool zeroVirtueWithPrimaryHateForRecipient = virtue == 0 && HasPrimaryAxis(
            social,
            actorSeat,
            recipient,
            3);

        AddCoefficientRowIf(coefficientRows, 39, zeroVirtueWithPrimaryHateForRecipient);
        bool oneVirtueWithPrimaryDislikeOrHateForRecipient = virtue == 1 && (HasPrimaryAxis(
            social,
            actorSeat,
            recipient,
            2) || HasPrimaryAxis(
                social,
                actorSeat,
                recipient,
                3));

        AddCoefficientRowIf(coefficientRows, 40, oneVirtueWithPrimaryDislikeOrHateForRecipient);
        bool twoVirtueWithNeutralLoveForRecipient = virtue == 2 && love == 2;

        AddCoefficientRowIf(coefficientRows, 41, twoVirtueWithNeutralLoveForRecipient);
        bool threeVirtueWithoutStrongLoveForRecipient = virtue == 3 && love != 0;

        AddCoefficientRowIf(coefficientRows, 42, threeVirtueWithoutStrongLoveForRecipient);
        bool fourVirtueWithoutHighestStrongLoveForRecipient = virtue == 4 && (love != 0 || !highest);

        AddCoefficientRowIf(coefficientRows, 44, fourVirtueWithoutHighestStrongLoveForRecipient);
        bool indecisiveWithPositiveLoveAndMaximumCount = social.HasTrait(actorSeat, 26) && love < 2 && highest;

        AddCoefficientRowIf(coefficientRows, 92, indecisiveWithPositiveLoveAndMaximumCount);
        bool indecisiveWithPositiveLoveAndPreviousRecordCount = social.HasTrait(actorSeat, 26) && love < 2 && matchesPreviousLoveRecord;

        AddCoefficientRowIf(coefficientRows, 93, indecisiveWithPositiveLoveAndPreviousRecordCount);
        bool strongLoveRecipientHasMaximumLoveCount = love == 0 && highest;

        AddCoefficientRowIf(coefficientRows, 216, strongLoveRecipientHasMaximumLoveCount);
        bool singlemindedWithDifferentLoverFromRecipient = devoted && !lover && social.HasOtherLover(actorSeat, recipient);

        AddCoefficientRowIf(coefficientRows, 286, singlemindedWithDifferentLoverFromRecipient);
        bool singlemindedWithNeutralLoveOrWithoutMaximumCount = devoted && (love == 2 || !highest);

        AddCoefficientRowIf(coefficientRows, 287, singlemindedWithNeutralLoveOrWithoutMaximumCount);
        AddCoefficientRowIf(coefficientRows, 288, twoVirtueWithNeutralLoveForRecipient);
        bool highVirtueWithoutStrongLoveForRecipient = virtue > 2 && love != 0;

        AddCoefficientRowIf(coefficientRows, 289, highVirtueWithoutStrongLoveForRecipient);
        bool twoVirtueRecipientHasOtherLover = virtue == 2 && recipientHasOtherLover;

        AddCoefficientRowIf(coefficientRows, 290, twoVirtueRecipientHasOtherLover);
        bool highVirtueRecipientHasOtherLover = virtue > 2 && recipientHasOtherLover;

        AddCoefficientRowIf(coefficientRows, 291, highVirtueRecipientHasOtherLover);
        // Candidates with an active or pending encounter are reserved by the scheduler.
        bool recipientHasRefusedConfessionToday = social.DailyConversation(actorSeat, recipient, (int)CampusAction.Confess).Refusals != 0;

        AddCoefficientRowIf(coefficientRows, 312, recipientHasRefusedConfessionToday);
        const int firstOpinionRow = 313;
        const int lastOpinionRow = 315;
        const int opinionOffset = 0x18;
        const int extendedOpinionOffset = 0x23;
        for (int opinionCoefficientRow = firstOpinionRow; opinionCoefficientRow <= lastOpinionRow; opinionCoefficientRow++)
        {
            global::AAReborn.Gameplay.Class.Social.CampusSocialState opinionSocial = social;
            int opinionOwnerSeat = actorSeat;
            int opinionTargetSeat = recipient;
            int opinionByteOffset = opinionOffset + opinionCoefficientRow - firstOpinionRow;
            bool coefficientApplies = opinionSocial.HasOpinionFlag(opinionOwnerSeat, opinionTargetSeat, opinionByteOffset);

            AddCoefficientRowIf(coefficientRows, opinionCoefficientRow, coefficientApplies);
        }

        bool hasEncounterInterestOpinionOfRecipient = social.HasOpinionFlag(actorSeat, recipient, extendedOpinionOffset);

        AddCoefficientRowIf(coefficientRows, 316, hasEncounterInterestOpinionOfRecipient);
        bool actorOrientationIsNeutralForRecipientGender = orientation == 0;

        AddCoefficientRowIf(coefficientRows, 319, actorOrientationIsNeutralForRecipientGender);

        return;

    }

}
