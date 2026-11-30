using AAReborn.Characters;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.AI;

internal sealed partial class NpcPlanner
{
    private const int OrdinaryRecipientWeekLength = 7;
    private const int OrdinaryRecipientGradeCount = 3;
    private const int OrdinaryRecipientHighGrade = 5;
    private const int OrdinaryRecipientGradeGap = 4;
    private const int OrdinaryRecipientStalkFromAfarAction = 107;

    // These 57E960 flags are shared by every recipient/about column. Keep their
    // conditions separate from execution eligibility and the shipped coefficients.
    private void EmitOrdinarySharedRecipientFlags(
        SortedSet<int> coefficientRows,
        int actionId,
        int actorSeat,
        NpcCandidate evaluatedCandidate,
        int? listener,
        CampusPeriod period,
        ClassData details,
        CampusSocialState social)
    {
        int recipient = evaluatedCandidate.Seat;
        bool canJoinEvaluatedCandidateEncounterTriad = social.IsTriadWithActiveRecipientEligible(actorSeat, recipient, details.CycleDay);

        AddCoefficientRowIf(coefficientRows, 52, canJoinEvaluatedCandidateEncounterTriad);
        int zeroBasedDay = details.CycleDay - 1;
        int week = Math.Max(zeroBasedDay, 0) / OrdinaryRecipientWeekLength;
        bool encounter = CampusSocialState.IsEncounterConversation(actionId);
        var actor = details.Roster[actorSeat];
        var member = details.Roster[recipient];
        int love = social.RelationshipLevel(actorSeat, recipient, 0);
        bool lover = social.HasLover(actorSeat, recipient);
        bool sameGender = actor.Gender == member.Gender;
        int orientation = OrientationPair(actorSeat, sameGender, social);
        var history = social.EncounterTargetState(actorSeat, recipient);
        var apology = social.OrdinaryApologyPredicates(actorSeat, recipient);
        var roster = details.Roster.Keys;
        var actorActivity = social.AiActivity(actorSeat);
        var recipientActivity = social.AiActivity(recipient);
        EmitOrdinaryHistoryFlags(
            coefficientRows,
            actionId,
            actorSeat,
            evaluatedCandidate,
            listener,
            period,
            details,
            social);
        if (!encounter)
        {
            bool evaluatedCandidateIsPlayer = recipient == details.PlayerSeat;

            AddCoefficientRowIf(coefficientRows, 1, evaluatedCandidateIsPlayer);
        }

        bool hasNoTogetherForeverOpinionOfCandidate = !social.HasOpinionFlag(actorSeat, recipient, 4);

        AddCoefficientRowIf(coefficientRows, 9, hasNoTogetherForeverOpinionOfCandidate);
        bool hasNoRevengeOpinionOfCandidate = !social.HasOpinionFlag(actorSeat, recipient, 5);

        AddCoefficientRowIf(coefficientRows, 10, hasNoRevengeOpinionOfCandidate);
        bool hasTogetherForeverOpinionOrNoMurderNoticeWithCandidate = social.HasOpinionFlag(actorSeat, recipient, 4) ||
            !social.HasHistoryEvent(
                actorSeat,
                19,
                null,
                null,
                -1,
                recipient);

        AddCoefficientRowIf(coefficientRows, 11, hasTogetherForeverOpinionOrNoMurderNoticeWithCandidate);
        AddCoefficientRowIf(coefficientRows, 12, apology.LacksSharedOrEarlyApologyCause);
        bool hasConcernOpinionOfCandidate = social.HasOpinionFlag(actorSeat, recipient, 7);

        AddCoefficientRowIf(coefficientRows, 14, hasConcernOpinionOfCandidate);
        bool sharesClubWithCandidate = actor.Club == member.Club;

        AddCoefficientRowIf(coefficientRows, 24, sharesClubWithCandidate);
        if (!encounter)
        {
            bool candidateLacksExploitableTrait = !social.HasTrait(recipient, 35);

            AddCoefficientRowIf(coefficientRows, 28, candidateLacksExploitableTrait);
        }


        {
            bool actorOrientationRejectsCandidateGender = orientation < 0;

            AddCoefficientRowIf(coefficientRows, 29, actorOrientationRejectsCandidateGender);
        }


        {
            bool bothOrientationsRejectPairing = orientation < 0 && OrientationPair(recipient, sameGender, social) < 0;

            AddCoefficientRowIf(coefficientRows, 34, bothOrientationsRejectPairing);
        }


        {
            bool hasNoPositiveOutgoingEncounterAgreementToCandidate = history.AgreementTo == 0;

            AddCoefficientRowIf(coefficientRows, 35, hasNoPositiveOutgoingEncounterAgreementToCandidate);
            bool hasPositiveOutgoingEncounterAgreementToCandidate = history.AgreementTo is > 0;

            AddCoefficientRowIf(coefficientRows, 36, hasPositiveOutgoingEncounterAgreementToCandidate);
            bool hasIncomingEncounterAgreementFromCandidate = history.AgreementFrom is not null;

            AddCoefficientRowIf(coefficientRows, 37, hasIncomingEncounterAgreementFromCandidate);
        }

        {
            bool hasRecentFirstContactRefusalWithCandidate = social.HasHistorySeat(
                actorSeat,
                49,
                2,
                recipient);

            AddCoefficientRowIf(coefficientRows, 38, hasRecentFirstContactRefusalWithCandidate);
        }

        int virtue = social.Virtue(actorSeat);
        var (highest, matchesPreviousLoveRecord) = LoveRanks(
            actorSeat,
            recipient,
            social);

        {
            bool zeroVirtueWithPrimaryHateForCandidate = virtue == 0 && HasPrimaryAxis(
                social,
                actorSeat,
                recipient,
                3);

            AddCoefficientRowIf(coefficientRows, 39, zeroVirtueWithPrimaryHateForCandidate);
            bool oneVirtueWithPrimaryDislikeOrHateForCandidate = virtue == 1 && (HasPrimaryAxis(
                social,
                actorSeat,
                recipient,
                2) || HasPrimaryAxis(
                    social,
                    actorSeat,
                    recipient,
                    3));

            AddCoefficientRowIf(coefficientRows, 40, oneVirtueWithPrimaryDislikeOrHateForCandidate);
            bool twoVirtueWithNeutralLoveForCandidate = virtue == 2 && love == 2;

            AddCoefficientRowIf(coefficientRows, 41, twoVirtueWithNeutralLoveForCandidate);
            bool threeVirtueWithoutStrongLoveForCandidate = virtue == 3 && love != 0;

            AddCoefficientRowIf(coefficientRows, 42, threeVirtueWithoutStrongLoveForCandidate);
            bool fourVirtueWithoutHighestStrongLoveForCandidate = virtue == 4 && (love != 0 || !highest);

            AddCoefficientRowIf(coefficientRows, 44, fourVirtueWithoutHighestStrongLoveForCandidate);
        }

        {
            bool threeVirtueWithoutLoverOrStrongLoveForCandidate = virtue == 3 && !lover && love != 0;

            AddCoefficientRowIf(coefficientRows, 43, threeVirtueWithoutLoverOrStrongLoveForCandidate);
            bool fourVirtueWithoutLoverOrHighestStrongLoveForCandidate = virtue == 4 && (!lover || love != 0 || !highest);

            AddCoefficientRowIf(coefficientRows, 45, fourVirtueWithoutLoverOrHighestStrongLoveForCandidate);
        }
        bool hasEncounterPairHistoryWithCandidate = history.PairCount != 0;

        AddCoefficientRowIf(coefficientRows, 46, hasEncounterPairHistoryWithCandidate);
        for (int abilityIndex = 0; abilityIndex < OrdinaryRecipientGradeCount; abilityIndex++)
        {
            int coefficientRow = 47 + abilityIndex;
            bool coefficientApplies = social.AbilityGrade(recipient, abilityIndex) >= OrdinaryRecipientHighGrade;

            AddCoefficientRowIf(coefficientRows, coefficientRow, coefficientApplies);
        }

        bool isBeforeClassWithCandidateContactHistory = period == CampusPeriod.BeforeClass && social.HasHistorySeat(
            actorSeat,
            1,
            int.MaxValue,
            recipient);

        AddCoefficientRowIf(coefficientRows, 50, isBeforeClassWithCandidateContactHistory);
        bool chivalrousWithRecentSlapOrFightHistoryWithCandidateFirst = social.HasTrait(actorSeat, 6) && new[]
            {
                28,
                29,
                30
            }.Any(
                historyType => social.HasHistoryEvent(
                    actorSeat,
                    historyType,
                    null,
                    2,
                    recipient));

        AddCoefficientRowIf(coefficientRows, 62, chivalrousWithRecentSlapOrFightHistoryWithCandidateFirst);
        bool chivalrousLoverOrdinalConditionApplies = social.ChivalrousActorHasMaleRecipientLoverOrdinalMatch(actorSeat, recipient);

        AddCoefficientRowIf(coefficientRows, 63, chivalrousLoverOrdinalConditionApplies);
        bool chivalrousWithCandidateCommandHistoryAndPositiveAffinityRecipient = social.HasTrait(actorSeat, 6) && social.History(actorSeat, 66).Any(
            historyEvent => historyEvent.Matches(recipient) &&
            historyEvent.Seats.Length > 1 && historyEvent.Seats[1] != actorSeat && Affinity(actorSeat, historyEvent.Seats[1], social) < 2);

        AddCoefficientRowIf(coefficientRows, 64, chivalrousWithCandidateCommandHistoryAndPositiveAffinityRecipient);
        bool meddlesomeWithLikedLowPopularityCandidate = social.HasTrait(actorSeat, 20) && social.RelationshipLevel(actorSeat, recipient, 1) < 2 && social.PopularityTier(recipient) < 2;

        AddCoefficientRowIf(coefficientRows, 80, meddlesomeWithLikedLowPopularityCandidate);
        if (social.HasTrait(actorSeat, 26) && love < 2)
        {
            AddCoefficientRowIf(coefficientRows, 92, highest);
            AddCoefficientRowIf(coefficientRows, 93, matchesPreviousLoveRecord);
        }
        bool indecisiveWithContestBetweenStronglyLovedCandidateAndAnother = social.HasTrait(actorSeat, 26) && PairHistory(actorSeat, 24, 26)
                .Any(
                    interruptionHistoryEvent =>
            interruptionHistoryEvent.Class < OrdinaryHistoryDayClass && interruptionHistoryEvent.Seats.Length >= 2 && (interruptionHistoryEvent.Seats[0] == recipient || interruptionHistoryEvent.Seats[1] == recipient) &&
            social.RelationshipLevel(actorSeat, interruptionHistoryEvent.Seats[0], 0) == 0 && social.RelationshipLevel(actorSeat, interruptionHistoryEvent.Seats[1], 0) == 0);

        AddCoefficientRowIf(coefficientRows, 94, indecisiveWithContestBetweenStronglyLovedCandidateAndAnother);
        bool evilWithLoverAndPairAndContactHistory = social.HasTrait(actorSeat, 33) && lover && history.PairCount != 0 && history.ContactCount != 0;

        AddCoefficientRowIf(coefficientRows, 110, evilWithLoverAndPairAndContactHistory);
        bool teacherCandidateDuringCampusTime = recipient == GameSession.TeacherSeat && OrdinaryCampusTime(period, details);

        AddCoefficientRowIf(coefficientRows, 123, teacherCandidateDuringCampusTime);
        bool teacherActorWithLowestPopularityCandidate = actorSeat == GameSession.TeacherSeat && roster.All(
            comparisonSeat => social.PopularityTier(comparisonSeat) >= social.PopularityTier(recipient));

        AddCoefficientRowIf(coefficientRows, 120, teacherActorWithLowestPopularityCandidate);
        bool candidateHasRecentFightLossWithoutActor = social.History(recipient, 30).Any(
            historyEvent => historyEvent.Class < OrdinaryHistoryDayClass && historyEvent.Payload == 1 &&
            historyEvent.Seats.Length >= 2 && historyEvent.Seats[0] != actorSeat && historyEvent.Seats[1] != actorSeat);

        AddCoefficientRowIf(coefficientRows, 125, candidateHasRecentFightLossWithoutActor);
        bool candidateHasAcceptedReceivedBreakUpToday = social.HasDailyReceived(recipient, (int)CampusAction.BreakUp, acceptedOnly: true);

        AddCoefficientRowIf(coefficientRows, 126, candidateHasAcceptedReceivedBreakUpToday);
        bool candidateHasRecentRefusedLoverRequestAsRequester = social.HasHistoryEvent(
            recipient,
            73,
            0,
            2,
            recipient);

        AddCoefficientRowIf(coefficientRows, 127, candidateHasRecentRefusedLoverRequestAsRequester);
        bool candidateHasRecentContestResultOtherThanLoss = PairHistory(recipient, 23, 25)
                .Any(
                    interruptionHistoryEvent => interruptionHistoryEvent.Class < OrdinaryHistoryDayClass && interruptionHistoryEvent.Payload != 0);

        AddCoefficientRowIf(coefficientRows, 128, candidateHasRecentContestResultOtherThanLoss);
        for (int rumorHistoryIndex = 0; rumorHistoryIndex < 2; rumorHistoryIndex++)
        {
            for (int responseValue = 0; responseValue < 2; responseValue++)
            {
                int rumorResponseCoefficientRow = 129 + rumorHistoryIndex * 2 + responseValue;
                int historyEvent = 59 + rumorHistoryIndex;
                bool hasHeardRumorResponseAboutCandidate = social.HasHistoryEvent(
                    actorSeat,
                    historyEvent,
                    responseValue,
                    null,
                    -1,
                    actorSeat,
                    recipient);

                AddCoefficientRowIf(coefficientRows, rumorResponseCoefficientRow, hasHeardRumorResponseAboutCandidate);
            }
        }

        for (int abilityIndex = 0; abilityIndex < OrdinaryRecipientGradeCount; abilityIndex++)
        {
            int abilityGapCoefficientRow = 133 + abilityIndex;
            bool candidateAbilityExceedsActorByGradeGap = (abilityIndex != 2 || actor.Club == member.Club) && social.AbilityGrade(actorSeat, abilityIndex) <= social.AbilityGrade(recipient, abilityIndex) - OrdinaryRecipientGradeGap;

            AddCoefficientRowIf(coefficientRows, abilityGapCoefficientRow, candidateAbilityExceedsActorByGradeGap);
        }

        bool candidateHasHighWeeklyAssessment = social.OrdinaryAssessmentGrade(recipient, week) == 5;

        AddCoefficientRowIf(coefficientRows, 136, candidateHasHighWeeklyAssessment);
        bool hasCurrentClassMissedDateWithCandidate = social.History(actorSeat, 22).Any(
            missedDateHistoryEvent => missedDateHistoryEvent.Class == OrdinaryHistoryDayClass && missedDateHistoryEvent.Payload == 0 && missedDateHistoryEvent.Matches(actorSeat, recipient));

        AddCoefficientRowIf(coefficientRows, 138, hasCurrentClassMissedDateWithCandidate);
        bool hasRecentContestResultDifferentFromCandidateSeat = PairHistory(actorSeat, 24, 26)
                .Any(
                    interruptionHistoryEvent => interruptionHistoryEvent.Class < OrdinaryHistoryDayClass && interruptionHistoryEvent.Payload != recipient);

        AddCoefficientRowIf(coefficientRows, 139, hasRecentContestResultDifferentFromCandidateSeat);
        bool loverCandidateRecentlyWitnessedActorEncounter = lover && social.HasHistorySeat(
            recipient,
            7,
            2,
            actorSeat);

        AddCoefficientRowIf(coefficientRows, 140, loverCandidateRecentlyWitnessedActorEncounter);
        bool strongLoveAfterPublicSlapTowardCandidate = love == 0 && social.DailyConversation(actorSeat, recipient, (int)CampusAction.PublicSlap).Total != 0;

        AddCoefficientRowIf(coefficientRows, 141, strongLoveAfterPublicSlapTowardCandidate);
        for (int scheduledActivityIndex = 0; scheduledActivityIndex < OrdinaryRecipientGradeCount; scheduledActivityIndex++)
        {
            int absenceCoefficientRow = 142 + scheduledActivityIndex * 2;
            int absencePeriod = 3 + scheduledActivityIndex * 2;
            bool candidateHasRecentAbsenceForPeriod = social.HasHistoryEvent(
                recipient,
                44,
                absencePeriod,
                2);

            AddCoefficientRowIf(coefficientRows, absenceCoefficientRow, candidateHasRecentAbsenceForPeriod);
        }

        bool hasHeardWantToGetAlongAboutCandidate = social.HasHistoryEvent(
            actorSeat,
            61,
            1,
            null,
            -1,
            actorSeat,
            recipient);

        AddCoefficientRowIf(coefficientRows, 153, hasHeardWantToGetAlongAboutCandidate);
        bool heardCandidateWantsToGetAlong = social.HasHistoryEvent(
            actorSeat,
            61,
            1,
            null,
            recipient,
            actorSeat);

        AddCoefficientRowIf(coefficientRows, 154, heardCandidateWantsToGetAlong);
        bool likesCandidateAfterGetAlongSuggestion = Affinity(actorSeat, recipient, social) < 2 && social.HasHistoryEvent(
            actorSeat,
            62,
            1,
            null,
            -1,
            actorSeat,
            recipient);

        AddCoefficientRowIf(coefficientRows, 156, likesCandidateAfterGetAlongSuggestion);
        bool lovesSomeoneWhoStronglyLikesCandidate = Enumerable.Range(0, GameSession.SeatCount).Any(
            intermediateSeat => social.OrdinaryMatrixLevel(actorSeat, intermediateSeat, 0) == 0 && social.OrdinaryMatrixLevel(intermediateSeat, recipient, 1) == 0);

        AddCoefficientRowIf(coefficientRows, 157, lovesSomeoneWhoStronglyLikesCandidate);
        bool hasStrongLoveForCandidate = love == 0;

        AddCoefficientRowIf(coefficientRows, 158, hasStrongLoveForCandidate);
        bool candidateHasAcceptedSentEncourageToday = social.HasDailyAcceptedSent(recipient, (int)CampusAction.Encourage);

        AddCoefficientRowIf(coefficientRows, 160, candidateHasAcceptedSentEncourageToday);
        bool candidateHasAcceptedSentCalmToday = social.HasDailyAcceptedSent(recipient, (int)CampusAction.Calm);

        AddCoefficientRowIf(coefficientRows, 161, candidateHasAcceptedSentCalmToday);
        bool hasPraisedCandidateToSomeone = social.HasHistoryEvent(
            actorSeat,
            59,
            1,
            null,
            actorSeat,
            -1,
            recipient);

        AddCoefficientRowIf(coefficientRows, 162, hasPraisedCandidateToSomeone);
        bool hasSpreadBadRumorAboutCandidate = social.HasHistoryEvent(
            actorSeat,
            60,
            1,
            null,
            actorSeat,
            -1,
            recipient);

        AddCoefficientRowIf(coefficientRows, 163, hasSpreadBadRumorAboutCandidate);
        bool candidateHasInitiatedForceEncounterToday = social.HasDailyAcceptedSent(recipient, (int)CampusAction.ForceEncounter) || roster.Any(
            forceEncounterRecipientSeat => social.DailyConversation(recipient, forceEncounterRecipientSeat, (int)CampusAction.ForceEncounter).Total != 0);

        AddCoefficientRowIf(coefficientRows, 164, candidateHasInitiatedForceEncounterToday);
        bool hasAcceptedFallbackAboutHistoryForCandidate = social.HasHistoryEvent(
            actorSeat,
            63,
            1,
            null,
            actorSeat,
            -1,
            recipient);

        AddCoefficientRowIf(coefficientRows, 165, hasAcceptedFallbackAboutHistoryForCandidate);
        bool hasAcceptedFallbackAboutHistoryWithCandidateListener = social.HasHistoryEvent(
            actorSeat,
            63,
            1,
            null,
            actorSeat,
            recipient);

        AddCoefficientRowIf(coefficientRows, 166, hasAcceptedFallbackAboutHistoryWithCandidateListener);
        bool hasSomeoneLikesYouReportAddressedToActorAboutCandidate = social.HasHistoryEvent(
            actorSeat,
            64,
            null,
            null,
            -1,
            actorSeat,
            recipient);

        AddCoefficientRowIf(coefficientRows, 167, hasSomeoneLikesYouReportAddressedToActorAboutCandidate);
        bool candidateHasConfessedToActorToday = social.DailyConversation(recipient, actorSeat, (int)CampusAction.Confess).Total != 0;

        AddCoefficientRowIf(coefficientRows, 168, candidateHasConfessedToActorToday);
        bool strongLoveCandidateHasReceivedConfessionToday = love == 0 && social.HasDailyReceived(recipient, (int)CampusAction.Confess);

        AddCoefficientRowIf(coefficientRows, 169, strongLoveCandidateHasReceivedConfessionToday);
        bool strongLoveTargetHasReceivedCandidateConfessionToday = Enumerable.Range(0, GameSession.SeatCount).Any(
            confessionRecipientSeat => social.OrdinaryMatrixLevel(actorSeat, confessionRecipientSeat, 0) == 0 && social.DailyConversation(recipient, confessionRecipientSeat, (int)CampusAction.Confess).Total != 0);

        AddCoefficientRowIf(coefficientRows, 170, strongLoveTargetHasReceivedCandidateConfessionToday);
        bool hasAcceptedFallbackAboutHistoryWithCandidateAboutSelf = social.HasHistoryEvent(
            actorSeat,
            63,
            1,
            null,
            actorSeat,
            recipient,
            actorSeat);

        AddCoefficientRowIf(coefficientRows, 171, hasAcceptedFallbackAboutHistoryWithCandidateAboutSelf);

        {
            bool singlemindedWithDifferentLoverFromCandidate = social.HasTrait(actorSeat, 25) && social.HasOtherLover(actorSeat, recipient) && !lover;

            AddCoefficientRowIf(coefficientRows, 286, singlemindedWithDifferentLoverFromCandidate);
            bool singlemindedWithoutHighestPositiveLoveForCandidate = social.HasTrait(actorSeat, 25) && (love >= 2 || !highest);

            AddCoefficientRowIf(coefficientRows, 287, singlemindedWithoutHighestPositiveLoveForCandidate);
            bool twoVirtueWithNeutralLoveForCandidate = virtue == 2 && love == 2;

            AddCoefficientRowIf(coefficientRows, 288, twoVirtueWithNeutralLoveForCandidate);
            bool highVirtueWithoutStrongLoveForCandidate = virtue > 2 && love != 0;

            AddCoefficientRowIf(coefficientRows, 289, highVirtueWithoutStrongLoveForCandidate);
            bool twoVirtueCandidateHasOtherLover = virtue == 2 && social.HasOtherLover(recipient, actorSeat);

            AddCoefficientRowIf(coefficientRows, 290, twoVirtueCandidateHasOtherLover);
            bool highVirtueCandidateHasOtherLover = virtue > 2 && social.HasOtherLover(recipient, actorSeat);

            AddCoefficientRowIf(coefficientRows, 291, highVirtueCandidateHasOtherLover);
        }

        {
            bool tsundereWithoutStrongLoveForCandidate = social.HasTrait(actorSeat, 5) && love != 0;

            AddCoefficientRowIf(coefficientRows, 299, tsundereWithoutStrongLoveForCandidate);
        }

        bool tsundereWithHateCountAtMostLoveCount = social.HasTrait(actorSeat, 5) && social.RelationshipCount(actorSeat, recipient, 3) <= social.RelationshipCount(actorSeat, recipient, 0);

        AddCoefficientRowIf(coefficientRows, 301, tsundereWithHateCountAtMostLoveCount);
        bool candidateHasNeutralLoveAndLikeForActor = social.RelationshipLevel(recipient, actorSeat, 0) == 2 && social.RelationshipLevel(recipient, actorSeat, 1) == 2;

        AddCoefficientRowIf(coefficientRows, 302, candidateHasNeutralLoveAndLikeForActor);
        bool candidateIsForcedEncounterParticipant = recipientActivity.ForcedEncounterAggressor || recipientActivity.ForcedEncounterRecipient;

        AddCoefficientRowIf(coefficientRows, 310, candidateIsForcedEncounterParticipant);

        {
            bool candidateHasRefusedThisActionToday = social.DailyConversation(actorSeat, recipient, actionId).Refusals != 0;

            AddCoefficientRowIf(coefficientRows, 312, candidateHasRefusedThisActionToday);
        }


        {
            for (int opinionCoefficientRow = 313; opinionCoefficientRow <= 315; opinionCoefficientRow++)
            {
                global::AAReborn.Gameplay.Class.Social.CampusSocialState opinionSocial = social;
                int opinionOwnerSeat = actorSeat;
                int opinionTargetSeat = recipient;
                int opinionByteOffset = 0x18 + opinionCoefficientRow - 313;
                bool hasIndexedOpinionOfCandidate = opinionSocial.HasOpinionFlag(opinionOwnerSeat, opinionTargetSeat, opinionByteOffset);

                AddCoefficientRowIf(coefficientRows, opinionCoefficientRow, hasIndexedOpinionOfCandidate);
            }

            bool hasEncounterInterestOpinionOfCandidate = social.HasOpinionFlag(actorSeat, recipient, 0x23);

            AddCoefficientRowIf(coefficientRows, 316, hasEncounterInterestOpinionOfCandidate);
        }

        {
            bool hasManyPartnersOpinionWithLowVirtue = social.HasOpinionFlag(actorSeat, recipient, 0x3e) && virtue < 2;

            AddCoefficientRowIf(coefficientRows, 317, hasManyPartnersOpinionWithLowVirtue);
        }

        bool considersCandidateLoveRival = social.HasOpinionFlag(actorSeat, recipient, 0x26);

        AddCoefficientRowIf(coefficientRows, 318, considersCandidateLoveRival);

        {
            bool actorOrientationIsNeutralForCandidateGender = orientation == 0;

            AddCoefficientRowIf(coefficientRows, 319, actorOrientationIsNeutralForCandidateGender);
        }

        bool eitherActorLacksKissHistory = !social.History(actorSeat, 4).Any() || !social.History(recipient, 4).Any();

        AddCoefficientRowIf(coefficientRows, 320, eitherActorLacksKissHistory);
        bool linkedPartnerIsEvaluatedCandidate = actorActivity.LinkedPartnerSeat == recipient;

        AddCoefficientRowIf(coefficientRows, 321, linkedPartnerIsEvaluatedCandidate);
        bool exploitableWithSchemingCandidate = social.HasTrait(actorSeat, 35) && social.HasTrait(recipient, 28);

        AddCoefficientRowIf(coefficientRows, 322, exploitableWithSchemingCandidate);
        bool exploitableWithCommandFromCandidateHistory = social.HasTrait(actorSeat, 35) && social.HasHistoryEvent(
            actorSeat,
            66,
            null,
            null,
            recipient,
            actorSeat);

        AddCoefficientRowIf(coefficientRows, 323, exploitableWithCommandFromCandidateHistory);
        bool hasRecentUnidentifiedHistoryWithRecipient = social.HasHistorySeat(
            actorSeat,
            UnidentifiedHistoryType,
            2,
            recipient);

        AddCoefficientRowIf(coefficientRows, 324, hasRecentUnidentifiedHistoryWithRecipient);
        bool threeVirtueLikesCandidateWithMoreLikeThanLoveCount = virtue == 3 && Affinity(actorSeat, recipient, social) < 2 && social.RelationshipCount(actorSeat, recipient, 0) < social.RelationshipCount(actorSeat, recipient, 1);

        AddCoefficientRowIf(coefficientRows, 329, threeVirtueLikesCandidateWithMoreLikeThanLoveCount);
        bool fourVirtueLikesCandidateWithMoreLikeThanLoveCount = virtue == 4 && Affinity(actorSeat, recipient, social) < 2 && social.RelationshipCount(actorSeat, recipient, 0) < social.RelationshipCount(actorSeat, recipient, 1);

        AddCoefficientRowIf(coefficientRows, 330, fourVirtueLikesCandidateWithMoreLikeThanLoveCount);
        if (social.HasTrait(actorSeat, 20) && social.RelationshipLevel(actorSeat, recipient, 2) == 2 && social.RelationshipLevel(actorSeat, recipient, 3) == 2)
        {
            bool meddlesomeCandidateSharesClub = actor.Club == member.Club;

            AddCoefficientRowIf(coefficientRows, 331, meddlesomeCandidateSharesClub);
            bool meddlesomeCandidateIsBottomThreePopularity = social.IsIntroductionBottomThree(recipient);

            AddCoefficientRowIf(coefficientRows, 332, meddlesomeCandidateIsBottomThreePopularity);
            bool meddlesomeCandidateHasLowSociability = social.Sociability(recipient) < 2;

            AddCoefficientRowIf(coefficientRows, 333, meddlesomeCandidateHasLowSociability);
            bool meddlesomeListenerStronglyLovesCandidate = listener is { } from && social.RelationshipLevel(from, recipient, 0) == 0;

            AddCoefficientRowIf(coefficientRows, 334, meddlesomeListenerStronglyLovesCandidate);
        }
        bool candidateHasWildTrait = social.HasTrait(recipient, 30);

        AddCoefficientRowIf(coefficientRows, 343, candidateHasWildTrait);
        bool candidateIsIndecisiveOrDeaf = social.HasTrait(recipient, 26) || social.HasTrait(recipient, 34);

        AddCoefficientRowIf(coefficientRows, 344, candidateIsIndecisiveOrDeaf);
        bool listenerOrientationRejectsCandidateGender = false;
        if (listener is { } listenerSeat)
        {
            bool listenerSameGender = details.Roster[listenerSeat].Gender == member.Gender;
            listenerOrientationRejectsCandidateGender = OrientationPair(listenerSeat, listenerSameGender, social) < 0;
        }

        AddCoefficientRowIf(coefficientRows, 347, listenerOrientationRejectsCandidateGender);
        bool isAutonomousPlayerActor = actorSeat == details.PlayerSeat && AutoPlayer;

        AddCoefficientRowIf(coefficientRows, 348, isAutonomousPlayerActor);
        bool selfAffectionAndCandidateHateMatrixCondition = social.HasStrongSelfAffectionAndRecipientHate(actorSeat, recipient);

        AddCoefficientRowIf(coefficientRows, 355, selfAffectionAndCandidateHateMatrixCondition);
        bool candidateTracksActor = LinkedTo(recipientActivity, actorSeat);

        AddCoefficientRowIf(coefficientRows, 357, candidateTracksActor);
        bool anotherActorTracksCandidate = roster.Any(
            trackingActorSeat =>
            {
                if (trackingActorSeat == actorSeat || trackingActorSeat == recipient)

                    return false;

                var activity = social.AiActivity(trackingActorSeat);

                return LinkedTo(activity, recipient);
            });

        AddCoefficientRowIf(coefficientRows, 358, anotherActorTracksCandidate);
        bool candidateTracksSomeoneElse = recipientActivity.AiState == (int)CampusAiState.TargetTracking && recipientActivity.ControllerTargetSeat is { } approaching && approaching != actorSeat ||
            recipientActivity.ActionId == OrdinaryRecipientStalkFromAfarAction && recipientActivity.StalkFromAfarTargetSeat is { } operationTarget && operationTarget != actorSeat;

        AddCoefficientRowIf(coefficientRows, 359, candidateTracksSomeoneElse);
        AddCoefficientRowIf(coefficientRows, 360, apology.LacksSharedOrLateApologyCause);

        return;

        IEnumerable<CampusSocialEvent> PairHistory(int ownerSeat, int firstHistoryType, int secondHistoryType)
        {
            var firstHistory = social.History(ownerSeat, firstHistoryType);
            var secondHistory = social.History(ownerSeat, secondHistoryType);

            return firstHistory.Concat(secondHistory);
        }

        static bool LinkedTo(CampusAiActivity activity, int targetSeat)
        {
            return activity.AiState == (int)CampusAiState.TargetTracking && activity.ControllerTargetSeat == targetSeat ||
                    activity.ActionId == OrdinaryRecipientStalkFromAfarAction && activity.StalkFromAfarTargetSeat == targetSeat;
        }
    }
}
