using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.AI;

internal sealed partial class NpcPlanner
{
    // The native planner reads history type 48. Its gameplay meaning and producer remain unknown.
    private const int UnidentifiedHistoryType = 48;

    // 0x583EF0 applies these options when building the autonomous action list.
    private static bool IsEncounterEnabled(int action)
    {
        return action switch
        {
            (int)CampusAction.AskToShow => !Setting("disable_commands"),
            (int)CampusAction.ForceEncounter => !Setting("disable_commands") && !Setting("disable_sexual_acts_outside_scenes"),
            (int)CampusAction.Touch => !Setting("disable_close_contact"),
            (int)CampusAction.InviteToEncounter => !Setting("disable_intimate_actions"),
            _ => false,
        };
    }

    private void EmitEncounterActionFlags(
        SortedSet<int> coefficientRows,
        int coefficientColumn,
        int action,
        int actorSeat,
        int actorRoom,
        int actorMoodAxis,
        ClassData details,
        IReadOnlyList<NpcCandidate> subjects,
        CampusSocialState social)
    {
        const int recentAliasCount = 3;
        const int requestKissAction = 70;
        const int announceCheatingAction = 89;
        const int soloEncounterWitnessHistoryType = 8;
        const int encounterReactionHistoryType = 53;
        const int compatibilityDeltaHistoryType = 47;
        const int historyMaximumClassExclusive = 3;
        const int historyValueThreshold = 299;
        const int dangerousCycleRisk = 2;
        // The remaining stock 05_02 factors for these four actions are emitted by 0x57B1E0.
        var roster = details.Roster.Keys.Where(
            other => other != actorSeat).ToArray();
        int virtue = social.Virtue(actorSeat);
        bool actorIsExploitable = social.HasTrait(actorSeat, 35);

        Multiply(93, actorIsExploitable);
        if (virtue is 3 or 4)
        {
            int coefficientRow = 150 + virtue;

            AddCoefficientRowIf(coefficientRows, coefficientRow, true);
        }

        bool actorReceivedAcceptedReprimandToday = social.HasDailyAcceptedReceived(actorSeat, (int)CampusAction.Reprimand);

        Multiply(212, actorReceivedAcceptedReprimandToday);
        if (action is (int)CampusAction.AskToShow or (int)CampusAction.ForceEncounter)
        {
            bool scheming = social.HasTrait(actorSeat, 28);
            bool actorIsNotScheming = !scheming;

            Multiply(208, actorIsNotScheming);
            bool schemingActorHasExploitablePeer = scheming && roster.Any(
                other => social.HasTrait(other, 35));

            Multiply(233, schemingActorHasExploitablePeer);

            return;
        }

        var lovers = roster.Where(
            other => social.HasLover(actorSeat, other)).ToArray();
        bool strongLove = Enumerable.Range(0, GameSession.SeatCount).Any(
            other => social.OrdinaryMatrixLevel(actorSeat, other, 0) == 0);
        bool hasPeriodAcceptedTouchWithPeer = roster.Any(
            other => AcceptedRecently(other, (int)CampusAction.Touch));

        Multiply(168, hasPeriodAcceptedTouchWithPeer);
        bool hasExactlyOneOtherSubjectInCurrentRoom = subjects.Count(
            roomCandidate => roomCandidate.Seat != actorSeat && roomCandidate.Room == actorRoom) == 1;

        Multiply(170, hasExactlyOneOtherSubjectInCurrentRoom);
        Multiply(204, strongLove);
        bool matrixHasModerateLove = Enumerable.Range(0, GameSession.SeatCount).Any(
            other => social.OrdinaryMatrixLevel(actorSeat, other, 0) == 1);

        Multiply(205, matrixHasModerateLove);
        if (action == (int)CampusAction.Touch)
        {
            bool hasPeriodAcceptedKissWithPeer = roster.Any(
                other => AcceptedRecently(other, (int)CampusAction.Kiss));

            Multiply(167, hasPeriodAcceptedKissWithPeer);
            bool loverHasNoAcceptedTouchToday = lovers.Any(
                other => social.DailyConversation(actorSeat, other, (int)CampusAction.Touch).Acceptances == 0 &&
                social.DailyConversation(other, actorSeat, (int)CampusAction.Touch).Acceptances == 0);

            Multiply(227, loverHasNoAcceptedTouchToday);
            bool loverHasNoAcceptedPeriodAffectionOrKissAlias = lovers.Any(
                other => !AcceptedRecently(other, (int)CampusAction.Hug) && !AcceptedRecently(other, (int)CampusAction.Kiss) &&
                !AcceptedRecently(other, (int)CampusAction.Touch) && !AcceptedRecently(other, requestKissAction) &&
                !Enumerable.Range(PlannerGoodMorningKissAction, recentAliasCount).Any(
                    kissAliasActionId => social.HasRecentAction(actorSeat, other, kissAliasActionId) ||
                    social.HasRecentAction(other, actorSeat, kissAliasActionId)));

            Multiply(229, loverHasNoAcceptedPeriodAffectionOrKissAlias);

            return;
        }

        bool femaleActorHasHighVirtueAndDangerousCycleRisk = details.Roster[actorSeat].Gender != 0 && virtue > 2 && social.CycleRisk(actorSeat, details.CycleDay) == dangerousCycleRisk;

        Multiply(16, femaleActorHasHighVirtueAndDangerousCycleRisk);
        bool stronglyLovedPeerRecentlyWitnessedActorSoloEncounter = roster.Any(
            other => social.RelationshipLevel(actorSeat, other, 0) == 0 &&
            social.HasHistoryEvent(
                other,
                soloEncounterWitnessHistoryType,
                null,
                1,
                actorSeat));

        Multiply(177, stronglyLovedPeerRecentlyWitnessedActorSoloEncounter);
        bool actorSentCheatingAnnouncementToday = roster.Any(
            other => social.DailyConversation(actorSeat, other, announceCheatingAction).Total != 0);

        Multiply(180, actorSentCheatingAnnouncementToday);
        bool actorRecentlyReactedToEncounter = social.HasHistoryEvent(
            actorSeat,
            encounterReactionHistoryType,
            null,
            1);

        Multiply(192, actorRecentlyReactedToEncounter);
        bool dayClassCompatibilityDeltaSumExceedsThreshold = social.History(actorSeat, compatibilityDeltaHistoryType)
                .Where(
                    entry => entry.Class < historyMaximumClassExclusive)
                .Sum(
                    entry => entry.Payload) > historyValueThreshold;

        Multiply(199, dayClassCompatibilityDeltaSumExceedsThreshold);
        bool teacherHasAboveLowVirtue = actorSeat == GameSession.TeacherSeat && virtue > 1;

        Multiply(210, teacherHasAboveLowVirtue);
        bool loverHasNoPairEncounterCount = lovers.Any(
            other => social.EncounterTargetState(actorSeat, other).PairCount == 0);

        Multiply(224, loverHasNoPairEncounterCount);
        bool loverHasNoContactCount = lovers.Any(
            other => social.EncounterTargetState(actorSeat, other).ContactCount == 0);

        Multiply(228, loverHasNoContactCount);
        bool tsundereActorHasNoStrongMatrixLove = social.HasTrait(actorSeat, 5) && !strongLove;

        Multiply(237, tsundereActorHasNoStrongMatrixLove);
        bool actorIsNotAroused = actorMoodAxis != PlannerArousedMoodAxis;

        Multiply(255, actorIsNotAroused);

        return;

        bool AcceptedRecently(int counterpartSeat, int actionId)
        {
            return social.RecentAcceptances(actorSeat, counterpartSeat, actionId) != 0 ||
            social.RecentAcceptances(counterpartSeat, actorSeat, actionId) != 0;
        }

        void Multiply(int coefficientRow, bool applies)
        {
            AddCoefficientRowIf(coefficientRows, coefficientRow, applies);
        }
    }

    private void EmitEncounterRecipientFlags(
        SortedSet<int> coefficientRows,
        int coefficientColumn,
        int action,
        int actorSeat,
        NpcCandidate recipientCandidate,
        ClassData details,
        CampusSocialState social,
        int love,
        bool lover)
    {
        const int announceCheatingAction = 89;
        const int ignoreShowWearOrForceResultHistoryType = 66;
        const int firstContactRefusalHistoryType = 49;
        const int encounterReactionHistoryType = 53;
        const int continuationEscapeHistoryType = 27;
        const int soloEncounterWitnessHistoryType = 8;
        const int compatibilityDeltaHistoryType = 47;
        const int middleDaysThreshold = 2;
        const int maximumDaysThreshold = 5;
        const int firstCompatibilityMinimum = 400;
        const int firstCompatibilityMaximum = 699;
        const int secondCompatibilityMinimum = 700;
        const int contactPartnerThreshold = 2;
        const int interestOpinionOffset = 0x23;
        const int manyPartnersOpinionOffset = 0x3e;
        // The remaining stock 05_03 factors for these actions come from 0x57E960.
        int recipient = recipientCandidate.Seat;
        bool sameGender = details.Roster[actorSeat].Gender == details.Roster[recipient].Gender;
        int orientation = OrientationPair(actorSeat, sameGender, social);
        bool recipientIsPlayer = recipient == details.PlayerSeat;

        Multiply(1, recipientIsPlayer);
        bool recipientIsNotExploitable = !social.HasTrait(recipient, 35);

        Multiply(28, recipientIsNotExploitable);
        bool actorOrientationRejectsRecipientGender = orientation < 0;

        Multiply(29, actorOrientationRejectsRecipientGender);
        if (action is (int)CampusAction.AskToShow or (int)CampusAction.ForceEncounter)
        {
            bool actorHasPositiveIgnoreShowWearOrForceResultWithRecipient = social.History(actorSeat, ignoreShowWearOrForceResultHistoryType).Any(
                entry => entry.Payload > 0 && entry.Matches(actorSeat, recipient));

            Multiply(203, actorHasPositiveIgnoreShowWearOrForceResultWithRecipient);
        }

        if (action is (int)CampusAction.ForceEncounter or (int)CampusAction.Touch or (int)CampusAction.InviteToEncounter)
        {
            int virtue = social.Virtue(actorSeat);
            bool targetHasOtherLover = social.HasOtherLover(recipient, actorSeat);
            bool actorHasLover = lover || social.HasOtherLover(actorSeat, recipient);
            bool singleMinded = social.HasTrait(actorSeat, 25);
            var (rank, previousRank) = LoveRanks(actorSeat, recipient, details, social);
            bool recipientSentAcceptedReprimandToActorToday = social.DailyConversation(recipient, actorSeat, (int)CampusAction.Reprimand).Acceptances != 0;

            Multiply(279, recipientSentAcceptedReprimandToActorToday);
            bool singlemindedActorHasLoverButNotRecipient = singleMinded && actorHasLover && !lover;

            Multiply(286, singlemindedActorHasLoverButNotRecipient);
            bool singlemindedActorLacksTopNonneutralLoveForRecipient = singleMinded && !(love < 2 && rank);

            Multiply(287, singlemindedActorLacksTopNonneutralLoveForRecipient);
            bool normalVirtueActorHasNeutralLoveForRecipient = virtue == 2 && love == 2;

            Multiply(288, normalVirtueActorHasNeutralLoveForRecipient);
            bool aboveNormalVirtueActorLacksStrongLoveForRecipient = virtue > 2 && love != 0;

            Multiply(289, aboveNormalVirtueActorLacksStrongLoveForRecipient);
            bool normalVirtueActorTargetsRecipientWithOtherLover = virtue == 2 && targetHasOtherLover;

            Multiply(290, normalVirtueActorTargetsRecipientWithOtherLover);
            bool aboveNormalVirtueActorTargetsRecipientWithOtherLover = virtue > 2 && targetHasOtherLover;

            Multiply(291, aboveNormalVirtueActorTargetsRecipientWithOtherLover);
            bool actorOrientationPartiallyMatchesRecipientGender = orientation == 0;

            Multiply(319, actorOrientationPartiallyMatchesRecipientGender);
            if (action == (int)CampusAction.ForceEncounter)
            {
                return;
            }

            var history = social.EncounterTargetState(actorSeat, recipient);
            bool indecisive = social.HasTrait(actorSeat, 26);
            bool hadTouchToday = social.DailyConversation(actorSeat, recipient, (int)CampusAction.Touch).Acceptances != 0 ||
                social.DailyConversation(recipient, actorSeat, (int)CampusAction.Touch).Acceptances != 0;
            bool bothOrientationsRejectPairing = orientation < 0 && OrientationPair(recipient, sameGender, social) < 0;

            Multiply(34, bothOrientationsRejectPairing);
            bool hasRecentFirstContactRefusalWithRecipient = social.HasHistorySeat(
                actorSeat,
                firstContactRefusalHistoryType,
                2,
                recipient);

            Multiply(38, hasRecentFirstContactRefusalWithRecipient);
            bool lowestVirtueActorHasPrimaryHateForRecipient = virtue == 0 && HasPrimaryAxis(
                social,
                actorSeat,
                recipient,
                3);

            Multiply(39, lowestVirtueActorHasPrimaryHateForRecipient);
            bool lowVirtueActorHasPrimaryDislikeOrHateForRecipient = virtue == 1 && (HasPrimaryAxis(
                social,
                actorSeat,
                recipient,
                2) || HasPrimaryAxis(
                    social,
                    actorSeat,
                    recipient,
                    3));

            Multiply(40, lowVirtueActorHasPrimaryDislikeOrHateForRecipient);
            bool normalVirtueActorLacksNonneutralLoveForRecipient = virtue == 2 && love > 1;

            Multiply(41, normalVirtueActorLacksNonneutralLoveForRecipient);
            bool highVirtueActorLacksStrongLoveForRecipient = virtue == 3 && love != 0;

            Multiply(42, highVirtueActorLacksStrongLoveForRecipient);
            bool highVirtueNonloverLacksStrongLoveForRecipient = virtue == 3 && !lover && love != 0;

            Multiply(43, highVirtueNonloverLacksStrongLoveForRecipient);
            bool highestVirtueActorLacksTopStrongLoveForRecipient = virtue == 4 && (love != 0 || !rank);

            Multiply(44, highestVirtueActorLacksTopStrongLoveForRecipient);
            bool highestVirtueActorLacksLoverTopStrongLoveForRecipient = virtue == 4 && (!lover || love != 0 || !rank);

            Multiply(45, highestVirtueActorLacksLoverTopStrongLoveForRecipient);
            bool indecisiveActorHasTopNonneutralLoveForRecipient = indecisive && love < 2 && rank;

            Multiply(92, indecisiveActorHasTopNonneutralLoveForRecipient);
            bool indecisiveActorMatchesPreviousLoveRecord = indecisive && love < 2 && previousRank;

            Multiply(93, indecisiveActorMatchesPreviousLoveRecord);
            bool recipientMatchesTopStrongLove = love == 0 && rank;

            Multiply(216, recipientMatchesTopStrongLove);
            bool recipientSentAcceptedKissToday = social.DailyConversation(recipient, actorSeat, (int)CampusAction.Kiss).Acceptances != 0;

            Multiply(228, recipientSentAcceptedKissToday);
            bool recipientSentAcceptedTouchToday = social.DailyConversation(recipient, actorSeat, (int)CampusAction.Touch).Acceptances != 0;

            Multiply(229, recipientSentAcceptedTouchToday);
            bool highVirtueNonloverPairHasExistingLover = virtue >= 3 && !lover && (actorHasLover || targetHasOtherLover || social.HasLover(recipient, actorSeat));

            Multiply(248, highVirtueNonloverPairHasExistingLover);
            bool tsundereActorLacksStrongLoveForRecipient = social.HasTrait(actorSeat, 5) && love != 0;

            Multiply(299, tsundereActorLacksStrongLoveForRecipient);
            if (action == (int)CampusAction.Touch)
            {
                bool loverHasNoAcceptedTouchToday = lover && !hadTouchToday;

                Multiply(295, loverHasNoAcceptedTouchToday);

                return;
            }

            bool outgoingAgreementIsUnearned = history.AgreementTo == 0;

            Multiply(35, outgoingAgreementIsUnearned);
            bool outgoingAgreementIsEarned = history.AgreementTo is > 0;

            Multiply(36, outgoingAgreementIsEarned);
            bool hasIncomingAgreement = history.AgreementFrom is not null;

            Multiply(37, hasIncomingAgreement);
            bool normalVirtueNewLoverHasNoPairEncounterCount = virtue == 2 && history.DaysLovers == 0 && history.PairCount == 0;

            Multiply(221, normalVirtueNewLoverHasNoPairEncounterCount);
            bool highVirtueShortLoverHasNoPairEncounterCount = virtue == 3 && history.DaysLovers < middleDaysThreshold && history.PairCount == 0;

            Multiply(222, highVirtueShortLoverHasNoPairEncounterCount);
            bool highestVirtueShortLoverHasNoPairEncounterCount = virtue == 4 && history.DaysLovers < maximumDaysThreshold && history.PairCount == 0;

            Multiply(223, highestVirtueShortLoverHasNoPairEncounterCount);
            bool compatibilityIsInMiddleBand = history.Compatibility is >= firstCompatibilityMinimum and <= firstCompatibilityMaximum;

            Multiply(224, compatibilityIsInMiddleBand);
            bool compatibilityIsInUpperBand = history.Compatibility >= secondCompatibilityMinimum;

            Multiply(225, compatibilityIsInUpperBand);
            bool topLovedRecipientHasNoPairCountOrCheatingAnnouncementDespiteOtherRecipient = history.PairCount == 0 && love < 2 && rank &&
                social.DailyConversation(actorSeat, recipient, announceCheatingAction).Total == 0 &&
                details.Roster.Keys.Any(
                    other => social.DailyConversation(actorSeat, other, announceCheatingAction).Total != 0);

            Multiply(233, topLovedRecipientHasNoPairCountOrCheatingAnnouncementDespiteOtherRecipient);
            bool stronglyLovedRecipientHasDayClassReactionContainingActor = love == 0 && social.HasHistorySeat(
                recipient,
                encounterReactionHistoryType,
                2,
                actorSeat);

            Multiply(251, stronglyLovedRecipientHasDayClassReactionContainingActor);
            bool actorHasDayClassReactionContainingStronglyLovedRecipient = love == 0 && social.HasHistorySeat(
                actorSeat,
                encounterReactionHistoryType,
                2,
                recipient);

            Multiply(252, actorHasDayClassReactionContainingStronglyLovedRecipient);
            bool stronglyLovedRecipientHasContinuationReactionWithActorFirst = love == 0 && social.HasHistoryEvent(
                recipient,
                encounterReactionHistoryType,
                1,
                null,
                actorSeat);

            Multiply(253, stronglyLovedRecipientHasContinuationReactionWithActorFirst);
            bool stronglyLovedRecipientEscapedContinuationWithActorFirst = love == 0 && social.HasHistoryEvent(
                recipient,
                continuationEscapeHistoryType,
                null,
                null,
                actorSeat);

            Multiply(254, stronglyLovedRecipientEscapedContinuationWithActorFirst);
            bool stronglyLovedRecipientWitnessedActorSoloEncounterByDayClass = love == 0 && social.HasHistoryEvent(
                recipient,
                soloEncounterWitnessHistoryType,
                null,
                2,
                actorSeat);

            Multiply(255, stronglyLovedRecipientWitnessedActorSoloEncounterByDayClass);
            bool actorWitnessedStronglyLovedRecipientSoloEncounterByDayClass = love == 0 && social.HasHistoryEvent(
                actorSeat,
                soloEncounterWitnessHistoryType,
                null,
                2,
                recipient);

            Multiply(256, actorWitnessedStronglyLovedRecipientSoloEncounterByDayClass);
            bool nonneutralLovedLowestVirtueRecipientHasOverTwoContactPartners = love < 2 && social.Virtue(recipient) == 0 && Enumerable.Range(0, GameSession.SeatCount).Count(
                other =>
                social.EncounterTargetState(recipient, other).ContactCount != 0) > contactPartnerThreshold;

            Multiply(257, nonneutralLovedLowestVirtueRecipientHasOverTwoContactPartners);
            bool hasRecentUnidentifiedHistoryWithRecipient = social.HasHistorySeat(
                actorSeat,
                UnidentifiedHistoryType,
                1,
                recipient);

            Multiply(269, hasRecentUnidentifiedHistoryWithRecipient);
            bool loverHasNoContactCount = lover && history.ContactCount == 0;

            Multiply(296, loverHasNoContactCount);
            bool nonloverHasPairCountWithoutContactCount = !lover && history.PairCount != 0 && history.ContactCount == 0;

            Multiply(297, nonloverHasPairCountWithoutContactCount);
            bool pervertedActorHasNoPeriodClassCompatibilityHistory = social.HasTrait(actorSeat, 13) && !social.HasHistoryEvent(
                actorSeat,
                compatibilityDeltaHistoryType,
                null,
                1);

            Multiply(298, pervertedActorHasNoPeriodClassCompatibilityHistory);
            bool actorWasRefusedCurrentActionByRecipientToday = social.DailyConversation(actorSeat, recipient, action).Refusals != 0;

            Multiply(312, actorWasRefusedCurrentActionByRecipientToday);
            bool actorHasEncounterInterestOpinionOfRecipient = social.HasOpinionFlag(actorSeat, recipient, interestOpinionOffset);

            Multiply(316, actorHasEncounterInterestOpinionOfRecipient);
            bool lowVirtueActorHasManyPartnersOpinionOfRecipient = social.HasOpinionFlag(actorSeat, recipient, manyPartnersOpinionOffset) && virtue < 2;

            Multiply(317, lowVirtueActorHasManyPartnersOpinionOfRecipient);
            bool recipientHasHighVirtue = social.Virtue(recipient) > 2;

            Multiply(338, recipientHasHighVirtue);
            bool pervertedActorHasNoPairEncounterCountWithRecipient = social.HasTrait(actorSeat, 13) && history.PairCount == 0;

            Multiply(346, pervertedActorHasNoPairEncounterCountWithRecipient);
        }

        return;

        void Multiply(int coefficientRow, bool applies)
        {
            AddCoefficientRowIf(coefficientRows, coefficientRow, applies);
        }
    }
}
