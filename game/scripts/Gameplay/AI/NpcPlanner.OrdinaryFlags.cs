using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.AI;

internal sealed partial class NpcPlanner
{
    private const int OrdinarySharedCycleDays = 14;
    private const int OrdinarySharedLastCycleDay = 13;

    // 57B1E0 emits these flags once, before selecting an action column. Their
    // shipped coefficients being one does not make them action-specific rules.
    private void EmitOrdinarySharedActionFlags(
        SortedSet<int> coefficientRows,
        int actionId,
        int actorSeat,
        int currentRoomId,
        CampusPeriod period,
        int effectiveMoodAxis,
        ClassData details,
        IReadOnlyList<NpcCandidate> population,
        CampusSocialState social)
    {
        const int daysPerWeek = 7;
        const int firstOpinionOffset = 4;
        const int secondOpinionOffset = 5;
        const int grievanceOpinionOffset = 6;
        const int historyMaximumClassExclusive = 3;
        const int shortHistoryMaximumClassExclusive = 2;
        const int firstTraitInRange = 16;
        const int lastTraitInRange = 18;
        const int highAssessmentGrade = 5;
        const int lowAssessmentGradeMaximumExclusive = 2;
        const int goEatCompletionEventType = 39;
        const int receivedStudyAtHomeWithEncounterAction = 32;
        const int doNotGetInvolvedAction = 97;
        const int announceCheatingAction = 89;
        const int closeContactKindCount = (int)CampusAction.Touch - (int)CampusAction.Caress + 1;
        const int touchKind = (int)CampusAction.Touch - (int)CampusAction.Caress;
        const int kissKind = (int)CampusAction.Kiss - (int)CampusAction.Caress;
        const int popularityThreshold = 3;
        const int historyValueCount = 4;
        const int pairCountThreshold = 4;
        const int murderNoticeHistoryType = 19;
        const int missedDateHistoryType = 22;
        const int conversationContestOtherParticipantHistoryType = 24;
        const int encounterContestOtherParticipantHistoryType = 26;
        const int interactionLockedSlapHistoryType = 29;
        const int encounterWitnessHistoryType = 7;
        const int refusedEncounterInvitationHistoryType = 72;
        const int pregnancyHistoryType = 46;
        const int repeatedConversationHistoryType = 69;
        const int loverRequestHistoryType = 73;
        const int completedPromisedDateHistoryType = 20;
        const int contestWitnessHistoryType = 13;
        const int massageHistoryType = 57;
        const int classTogetherHistoryType = 32;
        const int outingAbsenceHistoryType = 44;
        const int encounterContestCompetitorHistoryType = 25;
        const int conversationContestCompetitorHistoryType = 23;
        int elapsedDays = details.CycleDay - 1;
        int week = Math.Max(elapsedDays, 0) / daysPerWeek;
        EmitOrdinaryActionHistoryFlags(
            coefficientRows,
            actorSeat,
            currentRoomId,
            period,
            details,
            social);
        bool sundayDate = details.Weekday == DayOfWeek.Sunday && period == CampusPeriod.BeforeClass &&
            details.Roster.Keys.Any(
                promisedDatePartnerSeat => social.HasDatePromise(actorSeat, promisedDatePartnerSeat));
        bool hasNoTogetherForeverOpinion = !details.Roster.Keys.Any(
            opinionTargetSeat => social.HasOpinionFlag(actorSeat, opinionTargetSeat, firstOpinionOffset));

        AddCoefficientRowIf(coefficientRows, 1, hasNoTogetherForeverOpinion);
        bool hasNoRevengeOpinion = !details.Roster.Keys.Any(
            opinionTargetSeat => social.HasOpinionFlag(actorSeat, opinionTargetSeat, secondOpinionOffset));

        AddCoefficientRowIf(coefficientRows, 2, hasNoRevengeOpinion);
        bool hasNoMurderNoticeAsInitiator = !social.HasHistoryEvent(
            actorSeat,
            murderNoticeHistoryType,
            null,
            null,
            actorSeat);

        AddCoefficientRowIf(coefficientRows, 3, hasNoMurderNoticeAsInitiator);
        bool isBeforeClass = period == CampusPeriod.BeforeClass;

        AddCoefficientRowIf(coefficientRows, 4, isBeforeClass);
        bool isBiweeklySaturdayBeforeClass = period == CampusPeriod.BeforeClass && details.Weekday == DayOfWeek.Saturday && details.CycleDay % OrdinarySharedCycleDays == 0;

        AddCoefficientRowIf(coefficientRows, 7, isBiweeklySaturdayBeforeClass);
        bool isBeforeEvening = period != CampusPeriod.Evening;

        AddCoefficientRowIf(coefficientRows, 12, isBeforeEvening);
        AddCoefficientRowIf(coefficientRows, 20, sundayDate);
        bool hasNoSundayMorningDatePromise = !sundayDate;

        AddCoefficientRowIf(coefficientRows, 21, hasNoSundayMorningDatePromise);
        bool isSixthWeek = week == 5;

        AddCoefficientRowIf(coefficientRows, 22, isSixthWeek);
        bool apologyCause = details.Roster.Keys.Any(
            grievanceOwnerSeat => social.HasOpinionFlag(grievanceOwnerSeat, actorSeat, grievanceOpinionOffset)) ||
            social.HasHistoryEvent(
                actorSeat,
                missedDateHistoryType,
                0,
                null,
                actorSeat);
        if (!apologyCause)
        {
            var conversationContestHistory = social.History(actorSeat, conversationContestOtherParticipantHistoryType);
            var encounterContestHistory = social.History(actorSeat, encounterContestOtherParticipantHistoryType);
            apologyCause = conversationContestHistory.Concat(encounterContestHistory).Any(
                interruptionHistoryEvent => interruptionHistoryEvent.Class < historyMaximumClassExclusive && interruptionHistoryEvent.Payload != -1);
        }

        if (!apologyCause)
        {
            apologyCause = social.HasHistoryEvent(
                actorSeat,
                interactionLockedSlapHistoryType,
                null,
                2,
                actorSeat) ||
                details.Roster.Keys.Any(
                    loverSeat => social.HasLover(actorSeat, loverSeat) && social.HasHistorySeat(
                        loverSeat,
                        encounterWitnessHistoryType,
                        2,
                        actorSeat));
        }
        bool hasNoApologyCause = !apologyCause;

        AddCoefficientRowIf(coefficientRows, 23, hasNoApologyCause);
        bool hasNoRecentEncounterInvitationRefusalAsRecipient = !social.HasHistoryEvent(
            actorSeat,
            refusedEncounterInvitationHistoryType,
            null,
            1,
            actorSeat);

        AddCoefficientRowIf(coefficientRows, 25, hasNoRecentEncounterInvitationRefusalAsRecipient);
        bool isWeekdayBeforeEvening = details.Weekday is not (DayOfWeek.Sunday or DayOfWeek.Saturday) && period != CampusPeriod.Evening;

        AddCoefficientRowIf(coefficientRows, 26, isWeekdayBeforeEvening);
        bool activeAgreement = details.Roster.Keys.Any(
            agreementTargetSeat => social.EncounterTargetState(actorSeat, agreementTargetSeat).AgreementTo is > 0);
        bool hasNoPositiveOutgoingEncounterAgreement = !activeAgreement;

        AddCoefficientRowIf(coefficientRows, 27, hasNoPositiveOutgoingEncounterAgreement);
        bool isMaleActor = details.Roster[actorSeat].Gender == 0;

        AddCoefficientRowIf(coefficientRows, 28, isMaleActor);
        AddCoefficientRowIf(coefficientRows, 29, activeAgreement);
        bool hasNoPregnancyHistoryInvolvingPlayer = !social.History(actorSeat, pregnancyHistoryType).Any(
            pregnancyHistoryEvent =>
            {
                var seats = pregnancyHistoryEvent.Seats;
                byte playerSeat = (byte)details.PlayerSeat;

                return seats.Contains(playerSeat);
            });

        AddCoefficientRowIf(coefficientRows, 30, hasNoPregnancyHistoryInvolvingPlayer);
        bool actorLacksExploitableTrait = !social.HasTrait(actorSeat, 35);

        AddCoefficientRowIf(coefficientRows, 31, actorLacksExploitableTrait);
        bool playerHasNoRecentEncounterWitnessOfActor = !new[]
            {
                7,
                8
            }.Any(
                witnessHistoryType => social.HasHistoryEvent(
                    details.PlayerSeat,
                    witnessHistoryType,
                    null,
                    2,
                    actorSeat));

        AddCoefficientRowIf(coefficientRows, 32, playerHasNoRecentEncounterWitnessOfActor);
        bool hasNoRecentRepeatedConversationHistory = !social.History(actorSeat, repeatedConversationHistoryType).Any(
            historyEvent => historyEvent.Class < shortHistoryMaximumClassExclusive);

        AddCoefficientRowIf(coefficientRows, 33, hasNoRecentRepeatedConversationHistory);
        bool noOtherActorHasRecentLoverRequestHistory = !details.Roster.Keys.Any(
            historyOwnerSeat => historyOwnerSeat != actorSeat && social.History(historyOwnerSeat, loverRequestHistoryType).Any(
                historyEvent => historyEvent.Class < historyMaximumClassExclusive));

        AddCoefficientRowIf(coefficientRows, 34, noOtherActorHasRecentLoverRequestHistory);
        bool noOtherActorHasCompletedPromisedDate = !details.Roster.Keys.Any(
            historyOwnerSeat => historyOwnerSeat != actorSeat && social.History(historyOwnerSeat, completedPromisedDateHistoryType).Any());

        AddCoefficientRowIf(coefficientRows, 35, noOtherActorHasCompletedPromisedDate);
        bool hasNoEncounterWitnessHistory = !social.History(actorSeat, encounterWitnessHistoryType).Any();

        AddCoefficientRowIf(coefficientRows, 36, hasNoEncounterWitnessHistory);
        bool hasNoReceivedStoredForceEncounter = !details.Roster.Keys.Any(
            initiatorSeat => social.HasOrdinaryStoredAction(
                actorSeat,
                initiatorSeat,
                (int)CampusAction.ForceEncounter,
                sent: false));

        AddCoefficientRowIf(coefficientRows, 37, hasNoReceivedStoredForceEncounter);
        bool hasNoRecentContestWitnessHistory = !social.History(actorSeat, contestWitnessHistoryType).Any(
            contestWitnessEvent => contestWitnessEvent.Class < shortHistoryMaximumClassExclusive);

        AddCoefficientRowIf(coefficientRows, 38, hasNoRecentContestWitnessHistory);
        bool hasRecentPromisedDateResultTwo = social.HasHistoryEvent(
            actorSeat,
            completedPromisedDateHistoryType,
            2,
            2);

        AddCoefficientRowIf(coefficientRows, 40, hasRecentPromisedDateResultTwo);
        bool hasRecentPromisedDateResultThree = social.HasHistoryEvent(
            actorSeat,
            completedPromisedDateHistoryType,
            3,
            2);

        AddCoefficientRowIf(coefficientRows, 41, hasRecentPromisedDateResultThree);
        bool hasEatenOutWithoutAlwaysHungryTrait = !social.HasTrait(actorSeat, 23) && social.HasPeriodEventCompletion(actorSeat, goEatCompletionEventType);

        AddCoefficientRowIf(coefficientRows, 70, hasEatenOutWithoutAlwaysHungryTrait);
        bool isIndecisiveWithMultiplePositiveLoveTargets = social.HasTrait(actorSeat, 26) && details.Roster.Keys.Count(
            loveTargetSeat => social.RelationshipLevel(actorSeat, loveTargetSeat, 0) < 2) > 1;

        AddCoefficientRowIf(coefficientRows, 73, isIndecisiveWithMultiplePositiveLoveTargets);
        bool competitiveWithContestWinOrFightLossHistory = social.HasTrait(actorSeat, 27) && new[]
            {
                30,
                23,
                25
            }.Any(
                historyType => social.HasHistoryEvent(
                    actorSeat,
                    historyType,
                    1,
                    null));

        AddCoefficientRowIf(coefficientRows, 74, competitiveWithContestWinOrFightLossHistory);
        bool isCompetitiveWithMorePopularSameGenderPeer = social.HasTrait(actorSeat, 27) && details.Roster.Keys.Any(
            peerSeat => peerSeat != actorSeat && details.Roster[actorSeat].Gender == details.Roster[peerSeat].Gender &&
            social.PopularityTier(actorSeat) < social.PopularityTier(peerSeat));

        AddCoefficientRowIf(coefficientRows, 75, isCompetitiveWithMorePopularSameGenderPeer);
        foreach (int traitIndex in new[]
        {
            0,
            1,
            2,
            3,
            6,
            11
        })
        {
            int coefficientRow = 42 + traitIndex;
            bool coefficientApplies = social.HasTrait(actorSeat, traitIndex);

            AddCoefficientRowIf(coefficientRows, coefficientRow, coefficientApplies);
        }

        for (int traitIndex = firstTraitInRange; traitIndex <= lastTraitInRange; traitIndex++)
        {
            int traitCoefficientRow = 43 + traitIndex;
            bool hasIndexedTrait = social.HasTrait(actorSeat, traitIndex);

            AddCoefficientRowIf(coefficientRows, traitCoefficientRow, hasIndexedTrait);
        }

        if (actionId != (int)CampusAction.Confess)
        {
            bool hasCharmingTrait = social.HasTrait(actorSeat, 4);

            AddCoefficientRowIf(coefficientRows, 46, hasCharmingTrait);
        }

        bool isSeriousDuringCampusTime = social.HasTrait(actorSeat, 14) && OrdinaryCampusTime(period, details);

        AddCoefficientRowIf(coefficientRows, 56, isSeriousDuringCampusTime);
        bool isClassPresidentDuringCampusTime = social.HasTrait(actorSeat, 21) && OrdinaryCampusTime(period, details);

        AddCoefficientRowIf(coefficientRows, 64, isClassPresidentDuringCampusTime);
        bool schemingWithMasochistPeer = social.HasTrait(actorSeat, 28) && details.Roster.Keys.Any(
            traitOwnerSeat => traitOwnerSeat != actorSeat && social.HasTrait(traitOwnerSeat, 31));

        AddCoefficientRowIf(coefficientRows, 77, schemingWithMasochistPeer);
        bool hasMasochistTrait = social.HasTrait(actorSeat, 31);

        AddCoefficientRowIf(coefficientRows, 86, hasMasochistTrait);
        bool isWildDuringCampusTime = social.HasTrait(actorSeat, 30) && OrdinaryCampusTime(period, details);

        AddCoefficientRowIf(coefficientRows, 84, isWildDuringCampusTime);
        bool isNotWildDuringCampusTime = !social.HasTrait(actorSeat, 30) && OrdinaryCampusTime(period, details);

        AddCoefficientRowIf(coefficientRows, 85, isNotWildDuringCampusTime);
        bool lacksEvilTrait = !social.HasTrait(actorSeat, 33);

        AddCoefficientRowIf(coefficientRows, 91, lacksEvilTrait);
        bool hasDeafTrait = social.HasTrait(actorSeat, 34);

        AddCoefficientRowIf(coefficientRows, 92, hasDeafTrait);
        if (!CampusSocialState.IsEncounterConversation(actionId))
        {
            bool hasExploitableTrait = social.HasTrait(actorSeat, 35);

            AddCoefficientRowIf(coefficientRows, 93, hasExploitableTrait);
        }

        bool hasAsexualTrait = social.HasTrait(actorSeat, 36);

        AddCoefficientRowIf(coefficientRows, 94, hasAsexualTrait);
        bool hasLuckyTrait = social.HasTrait(actorSeat, 37);

        AddCoefficientRowIf(coefficientRows, 95, hasLuckyTrait);
        bool hasPeerWithHighAssessment = details.Roster.Keys.Any(
            assessedPeerSeat => assessedPeerSeat != actorSeat && social.OrdinaryAssessmentGrade(assessedPeerSeat, week) == highAssessmentGrade);

        AddCoefficientRowIf(coefficientRows, 101, hasPeerWithHighAssessment);
        bool hasAcceptedReceivedInsultToday = social.HasDailyReceived(actorSeat, (int)CampusAction.Insult, acceptedOnly: true);

        AddCoefficientRowIf(coefficientRows, 103, hasAcceptedReceivedInsultToday);
        bool hasLowCurrentWeekAssessment = social.OrdinaryAssessmentGrade(actorSeat, week) is >= 0 and < lowAssessmentGradeMaximumExclusive;

        AddCoefficientRowIf(coefficientRows, 104, hasLowCurrentWeekAssessment);
        bool hasReceivedBreakUpToday = social.HasDailyReceived(actorSeat, (int)CampusAction.BreakUp);

        AddCoefficientRowIf(coefficientRows, 105, hasReceivedBreakUpToday);
        bool hasRecentMassageResultTwoAsSecondParticipant = social.HasHistoryEvent(
            actorSeat,
            massageHistoryType,
            null,
            2,
            -1,
            actorSeat);

        AddCoefficientRowIf(coefficientRows, 129, hasRecentMassageResultTwoAsSecondParticipant);
        bool hasRecentMassageResultTwoAsFirstParticipant = social.HasHistoryEvent(
            actorSeat,
            massageHistoryType,
            null,
            2,
            actorSeat);

        AddCoefficientRowIf(coefficientRows, 130, hasRecentMassageResultTwoAsFirstParticipant);
        if (actionId != (int)CampusAction.Massage)
        {
            bool isInOwnChangingRoom = IsOwnChangingRoom(currentRoomId, details.Roster[actorSeat].Gender);

            AddCoefficientRowIf(coefficientRows, 131, isInOwnChangingRoom);
        }

        bool hasAcceptedHaveFunToday = AcceptedDailyEither((int)CampusAction.HaveFun) || AcceptedDailyEither((int)CampusAction.GroupHaveFun);

        AddCoefficientRowIf(coefficientRows, 132, hasAcceptedHaveFunToday);
        bool hasAcceptedKaraokeToday = AcceptedDailyEither((int)CampusAction.GoToKaraoke) || AcceptedDailyEither((int)CampusAction.GroupGoToKaraoke);

        AddCoefficientRowIf(coefficientRows, 133, hasAcceptedKaraokeToday);
        bool hasAcceptedStudyAtHomeToday = Enumerable.Range(0, GameSession.SeatCount).Any(
            otherSeat => social.DailyConversation(actorSeat, otherSeat, (int)CampusAction.StudyAtHome).Acceptances != 0 ||
                social.DailyConversation(otherSeat, actorSeat, receivedStudyAtHomeWithEncounterAction).Acceptances != 0);

        AddCoefficientRowIf(coefficientRows, 134, hasAcceptedStudyAtHomeToday);
        bool isEveningAfterRecentClassTogether = period == CampusPeriod.Evening && social.HasHistoryEvent(
            actorSeat,
            classTogetherHistoryType,
            null,
            2);

        AddCoefficientRowIf(coefficientRows, 142, isEveningAfterRecentClassTogether);
        bool hasRecentOutingAbsence = social.HasHistoryEvent(
            actorSeat,
            outingAbsenceHistoryType,
            null,
            2);

        AddCoefficientRowIf(coefficientRows, 149, hasRecentOutingAbsence);
        int virtue = social.Virtue(actorSeat);
        if (virtue is >= 2 and <= 4 && actionId != (int)CampusAction.StudyAtHome &&
            !(CampusSocialState.IsEncounterConversation(actionId) && virtue >= 3))
        {
            int virtueCoefficientRow = 150 + virtue;

            AddCoefficientRowIf(coefficientRows, virtueCoefficientRow, true);
        }

        bool hasReceivedDoNotGetInvolvedToday = social.HasDailyReceived(actorSeat, doNotGetInvolvedAction);

        AddCoefficientRowIf(coefficientRows, 156, hasReceivedDoNotGetInvolvedToday);
        var nearby = population.Where(
            populationMember => populationMember.Room == currentRoomId)
            .Select(
                nearbySeat => nearbySeat.Seat)
            .Append(actorSeat)
            .Distinct()
            .ToArray();
        var fightingSeats = nearby.Where(
            nearbySeat => social.AiActivity(nearbySeat).ActionId == (int)CampusAction.Fight).ToHashSet();
        bool hasNearbyFightWithHatedNonfighter = fightingSeats.Count != 0 && nearby.Any(
            nearbyNonfighterSeat => !fightingSeats.Contains(nearbyNonfighterSeat) &&
            social.OrdinaryMatrixLevel(actorSeat, nearbyNonfighterSeat, 3) == 0);

        AddCoefficientRowIf(coefficientRows, 159, hasNearbyFightWithHatedNonfighter);
        bool isSoleClubMember = details.Roster.Values.Count(
            member => member.Club == details.Roster[actorSeat].Club) == 1;

        AddCoefficientRowIf(coefficientRows, 160, isSoleClubMember);
        bool isAfterFirstWeek = week != 0;

        AddCoefficientRowIf(coefficientRows, 162, isAfterFirstWeek);
        for (int contactActionIndex = 0; contactActionIndex < closeContactKindCount; contactActionIndex++)
        {
            if (!(contactActionIndex == touchKind && actionId is (int)CampusAction.Touch or (int)CampusAction.InviteToEncounter || contactActionIndex == kissKind && actionId == (int)CampusAction.Touch))
            {
                int contactCoefficientRow = 165 + contactActionIndex;
                bool hasRecentAcceptedContact = details.Roster.Keys.Any(
                    contactPartnerSeat =>
                    {
                        int sentContactActionId = (int)CampusAction.Caress + contactActionIndex;
                        if (social.RecentAcceptances(actorSeat, contactPartnerSeat, sentContactActionId) != 0)
                        {
                            return true;
                        }

                        int receivedContactActionId = (int)CampusAction.Caress + contactActionIndex;

                        return social.RecentAcceptances(contactPartnerSeat, actorSeat, receivedContactActionId) != 0;
                    });

                AddCoefficientRowIf(coefficientRows, contactCoefficientRow, hasRecentAcceptedContact);
            }
        }

        if (!(CampusSocialState.IsEncounterConversation(actionId) && actionId is (int)CampusAction.Touch or (int)CampusAction.InviteToEncounter))
        {
            bool hasExactlyOneOtherInRoom = population.Count(
                roomCandidate => roomCandidate.Room == currentRoomId && roomCandidate.Seat != actorSeat) == 1;

            AddCoefficientRowIf(coefficientRows, 170, hasExactlyOneOtherInRoom);
        }

        bool doesNotHaveExactlyOneOtherInRoom = population.Count(
            roomCandidate => roomCandidate.Room == currentRoomId && roomCandidate.Seat != actorSeat) != 1;

        AddCoefficientRowIf(coefficientRows, 171, doesNotHaveExactlyOneOtherInRoom);
        bool hasHighPopularityTier = social.PopularityTier(actorSeat) >= popularityThreshold;

        AddCoefficientRowIf(coefficientRows, 173, hasHighPopularityTier);
        bool hasAcceptedSentTouchToday = social.HasDailyAcceptedSent(actorSeat, (int)CampusAction.Touch);

        AddCoefficientRowIf(coefficientRows, 175, hasAcceptedSentTouchToday);
        if (actionId != (int)CampusAction.InviteToEncounter)
        {
            bool hasAnnouncedCheatingToday = details.Roster.Keys.Any(
                recipientSeat => social.DailyConversation(actorSeat, recipientSeat, announceCheatingAction).Total != 0);

            AddCoefficientRowIf(coefficientRows, 180, hasAnnouncedCheatingToday);
        }

        for (int dateResultValue = 0; dateResultValue < historyValueCount; dateResultValue++)
        {
            int dateResultCoefficientRow = 183 + dateResultValue;
            bool hasCurrentClassDateResult = social.HasHistoryEvent(
                actorSeat,
                completedPromisedDateHistoryType,
                dateResultValue,
                0);

            AddCoefficientRowIf(coefficientRows, dateResultCoefficientRow, hasCurrentClassDateResult);
        }

        foreach (var pair in new[]
        {
            (187, 50),
            (189, 51),
            (191, 52),
            (194, 54),
            (195, 67),
            (196, 68),
            (201, 48)
        })
        {
            int historyCoefficientRow = pair.Item1;
            int historyClass = pair.Item1 == 201 ? 2 : 1;
            bool hasMappedRecentHistory = social.HasHistoryEvent(
                actorSeat,
                pair.Item2,
                null,
                historyClass);

            AddCoefficientRowIf(coefficientRows, historyCoefficientRow, hasMappedRecentHistory);
        }

        bool hasRecentEncounterContestWin = social.HasHistoryEvent(
            actorSeat,
            encounterContestCompetitorHistoryType,
            1,
            2);

        AddCoefficientRowIf(coefficientRows, 188, hasRecentEncounterContestWin);
        if (actionId != (int)CampusAction.Confess)
        {
            bool hasCurrentClassConversationContestLoss = social.HasHistoryEvent(
                actorSeat,
                conversationContestCompetitorHistoryType,
                0,
                0);

            AddCoefficientRowIf(coefficientRows, 197, hasCurrentClassConversationContestLoss);
        }

        bool hasCurrentClassConversationContestWin = social.HasHistoryEvent(
            actorSeat,
            conversationContestCompetitorHistoryType,
            1,
            0);

        AddCoefficientRowIf(coefficientRows, 198, hasCurrentClassConversationContestWin);
        bool isFridayOrSaturday = details.Weekday is DayOfWeek.Friday or DayOfWeek.Saturday;

        AddCoefficientRowIf(coefficientRows, 203, isFridayOrSaturday);
        if (actionId is not ((int)CampusAction.StudyAtHome or (int)CampusAction.Confess or (int)CampusAction.Touch or (int)CampusAction.InviteToEncounter))
        {
            bool hasStrongLoveMatrixTarget = Enumerable.Range(0, GameSession.SeatCount).Any(
                matrixTargetSeat => social.OrdinaryMatrixLevel(actorSeat, matrixTargetSeat, 0) == 0);

            AddCoefficientRowIf(coefficientRows, 204, hasStrongLoveMatrixTarget);
            bool hasModerateLoveMatrixTarget = Enumerable.Range(0, GameSession.SeatCount).Any(
                matrixTargetSeat => social.OrdinaryMatrixLevel(actorSeat, matrixTargetSeat, 0) == 1);

            AddCoefficientRowIf(coefficientRows, 205, hasModerateLoveMatrixTarget);
        }
        if (actionId is not ((int)CampusAction.AskToShow or (int)CampusAction.ForceEncounter))
        {
            bool lacksSchemingTrait = !social.HasTrait(actorSeat, 28);

            AddCoefficientRowIf(coefficientRows, 208, lacksSchemingTrait);
        }

        if (actionId != (int)CampusAction.InviteToEncounter)
        {
            bool isTeacherWithVirtueAboveOne = actorSeat == GameSession.TeacherSeat && virtue > 1;

            AddCoefficientRowIf(coefficientRows, 210, isTeacherWithVirtueAboveOne);
        }

        bool hasAcceptedReceivedEncourageFriendlinessToday = social.HasDailyReceived(actorSeat, (int)CampusAction.EncourageFriendliness, acceptedOnly: true);

        AddCoefficientRowIf(coefficientRows, 211, hasAcceptedReceivedEncourageFriendlinessToday);
        if (!CampusSocialState.IsEncounterConversation(actionId))
        {
            bool hasAcceptedReceivedReprimandToday = social.HasDailyReceived(actorSeat, (int)CampusAction.Reprimand, acceptedOnly: true);

            AddCoefficientRowIf(coefficientRows, 212, hasAcceptedReceivedReprimandToday);
        }

        bool lacksExploitableTrait = !social.HasTrait(actorSeat, 35);

        AddCoefficientRowIf(coefficientRows, 213, lacksExploitableTrait);
        bool isNotZeroVirtueTeacher = actorSeat != GameSession.TeacherSeat || virtue != 0;

        AddCoefficientRowIf(coefficientRows, 214, isNotZeroVirtueTeacher);
        if (actionId is not ((int)CampusAction.AskToShow or (int)CampusAction.ForceEncounter))
        {
            bool schemingWithExploitableRosterMember = social.HasTrait(actorSeat, 28) && details.Roster.Keys.Any(
                traitOwnerSeat => social.HasTrait(traitOwnerSeat, 35));

            AddCoefficientRowIf(coefficientRows, 233, schemingWithExploitableRosterMember);
        }

        bool hasSomeoneWithGrievanceAgainstActor = details.Roster.Keys.Any(
            grievanceOwnerSeat => social.HasOpinionFlag(grievanceOwnerSeat, actorSeat, grievanceOpinionOffset));

        AddCoefficientRowIf(coefficientRows, 235, hasSomeoneWithGrievanceAgainstActor);
        bool hasMissedDateAsFirstParticipant = details.Roster.Keys.Any(
            datePartnerSeat => social.HasHistoryEvent(
                actorSeat,
                missedDateHistoryType,
                0,
                null,
                actorSeat,
                datePartnerSeat));

        AddCoefficientRowIf(coefficientRows, 236, hasMissedDateAsFirstParticipant);
        bool isNotFinalCycleFriday = !(details.Weekday == DayOfWeek.Friday && details.CycleDay % OrdinarySharedCycleDays == OrdinarySharedLastCycleDay);

        AddCoefficientRowIf(coefficientRows, 238, isNotFinalCycleFriday);
        bool isFinalCycleFriday = details.Weekday == DayOfWeek.Friday && details.CycleDay % OrdinarySharedCycleDays == OrdinarySharedLastCycleDay;

        AddCoefficientRowIf(coefficientRows, 239, isFinalCycleFriday);
        bool anyAgreement = details.Roster.Keys.Any(
            agreementPartnerSeat => social.EncounterTargetState(actorSeat, agreementPartnerSeat) is var encounterState &&
            (encounterState.AgreementFrom is not null || encounterState.AgreementTo is not null));
        bool isSinglemindedWithEncounterAgreement = social.HasTrait(actorSeat, 25) && anyAgreement;

        AddCoefficientRowIf(coefficientRows, 240, isSinglemindedWithEncounterAgreement);
        bool hasVirtueAboveOneWithEncounterAgreement = virtue > 1 && anyAgreement;

        AddCoefficientRowIf(coefficientRows, 241, hasVirtueAboveOneWithEncounterAgreement);
        if (actionId != (int)CampusAction.StudyAtHome)
        {
            bool isEveningWithUniformReady = period == CampusPeriod.Evening && UniformReady(actorSeat, period, details);

            AddCoefficientRowIf(coefficientRows, 246, isEveningWithUniformReady);
        }

        bool hasRecentOutingActivityHistory = new[]
            {
                39,
                40,
                41
            }.Any(
                outingHistoryType => social.HasHistoryEvent(
                    actorSeat,
                    outingHistoryType,
                    null,
                    1));

        AddCoefficientRowIf(coefficientRows, 249, hasRecentOutingActivityHistory);
        bool linkedPartnerSeatIsNonzero = social.AiActivity(actorSeat).LinkedPartnerSeat != 0;

        AddCoefficientRowIf(coefficientRows, 252, linkedPartnerSeatIsNonzero);
        int traitCount = new[]
        {
            10,
            12,
            26
        }.Count(
            trait => social.HasTrait(actorSeat, trait));
        bool hasOneShyMelancholicOrIndecisiveTrait = traitCount == 1;

        AddCoefficientRowIf(coefficientRows, 253, hasOneShyMelancholicOrIndecisiveTrait);
        bool hasTwoShyMelancholicOrIndecisiveTraits = traitCount == 2;

        AddCoefficientRowIf(coefficientRows, 254, hasTwoShyMelancholicOrIndecisiveTraits);
        if (actionId != (int)CampusAction.InviteToEncounter)
        {
            bool isNotArousedMoodAxis = effectiveMoodAxis != PlannerArousedMoodAxis;

            AddCoefficientRowIf(coefficientRows, 255, isNotArousedMoodAxis);
        }

        bool isAutonomousPlayer = actorSeat == details.PlayerSeat && AutoPlayer;

        AddCoefficientRowIf(coefficientRows, 257, isAutonomousPlayer);
        bool isAutonomousPlayerDuringCampusTime = actorSeat == details.PlayerSeat && AutoPlayer && OrdinaryCampusTime(period, details);

        AddCoefficientRowIf(coefficientRows, 258, isAutonomousPlayerDuringCampusTime);
        bool hasMoreThanFourEncounterPartners = Enumerable.Range(0, GameSession.SeatCount).Count(
            encounterPartnerSeat => social.EncounterTargetState(actorSeat, encounterPartnerSeat).PairCount != 0) > pairCountThreshold;

        AddCoefficientRowIf(coefficientRows, 259, hasMoreThanFourEncounterPartners);

        return;

        bool AcceptedDailyEither(int actionId)
        {
            return social.HasDailyAcceptedSent(actorSeat, actionId) || social.HasDailyReceived(actorSeat, actionId, acceptedOnly: true);
        }

    }

    // 4E1D60, also inlined in 57B1E0/57E960.
    private static bool OrdinaryCampusTime(CampusPeriod period, ClassData details)
    {
        return details.Weekday != DayOfWeek.Sunday &&
        (period is CampusPeriod.Lunch or CampusPeriod.BeforeClubs || period == CampusPeriod.BeforeClass &&
            !(details.Weekday == DayOfWeek.Saturday && details.CycleDay % OrdinarySharedCycleDays == 0));
    }
}
