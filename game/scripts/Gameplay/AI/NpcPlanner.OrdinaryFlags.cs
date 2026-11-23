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
        int actionFactorColumn,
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

        Multiply(1, hasNoTogetherForeverOpinion);
        bool hasNoRevengeOpinion = !details.Roster.Keys.Any(
            opinionTargetSeat => social.HasOpinionFlag(actorSeat, opinionTargetSeat, secondOpinionOffset));

        Multiply(2, hasNoRevengeOpinion);
        bool hasNoMurderNoticeAsInitiator = !social.HasHistoryEvent(
            actorSeat,
            murderNoticeHistoryType,
            null,
            null,
            actorSeat);

        Multiply(3, hasNoMurderNoticeAsInitiator);
        bool isBeforeClass = period == CampusPeriod.BeforeClass;

        Multiply(4, isBeforeClass);
        bool isBiweeklySaturdayBeforeClass = period == CampusPeriod.BeforeClass && details.Weekday == DayOfWeek.Saturday && details.CycleDay % OrdinarySharedCycleDays == 0;

        Multiply(7, isBiweeklySaturdayBeforeClass);
        bool isBeforeEvening = period != CampusPeriod.Evening;

        Multiply(12, isBeforeEvening);
        Multiply(20, sundayDate);
        bool hasNoSundayMorningDatePromise = !sundayDate;

        Multiply(21, hasNoSundayMorningDatePromise);
        bool isSixthWeek = week == 5;

        Multiply(22, isSixthWeek);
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

        Multiply(23, hasNoApologyCause);
        bool hasNoRecentEncounterInvitationRefusalAsRecipient = !social.HasHistoryEvent(
            actorSeat,
            refusedEncounterInvitationHistoryType,
            null,
            1,
            actorSeat);

        Multiply(25, hasNoRecentEncounterInvitationRefusalAsRecipient);
        bool isWeekdayBeforeEvening = details.Weekday is not (DayOfWeek.Sunday or DayOfWeek.Saturday) && period != CampusPeriod.Evening;

        Multiply(26, isWeekdayBeforeEvening);
        bool activeAgreement = details.Roster.Keys.Any(
            agreementTargetSeat => social.EncounterTargetState(actorSeat, agreementTargetSeat).AgreementTo is > 0);
        bool hasNoPositiveOutgoingEncounterAgreement = !activeAgreement;

        Multiply(27, hasNoPositiveOutgoingEncounterAgreement);
        bool isMaleActor = details.Roster[actorSeat].Gender == 0;

        Multiply(28, isMaleActor);
        Multiply(29, activeAgreement);
        bool hasNoPregnancyHistoryInvolvingPlayer = !social.History(actorSeat, pregnancyHistoryType).Any(
            pregnancyHistoryEvent =>
            {
                var seats = pregnancyHistoryEvent.Seats;
                byte playerSeat = (byte)details.PlayerSeat;

                return seats.Contains(playerSeat);
            });

        Multiply(30, hasNoPregnancyHistoryInvolvingPlayer);
        bool actorLacksExploitableTrait = !social.HasTrait(actorSeat, 35);

        Multiply(31, actorLacksExploitableTrait);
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

        Multiply(32, playerHasNoRecentEncounterWitnessOfActor);
        bool hasNoRecentRepeatedConversationHistory = !social.History(actorSeat, repeatedConversationHistoryType).Any(
            historyEvent => historyEvent.Class < shortHistoryMaximumClassExclusive);

        Multiply(33, hasNoRecentRepeatedConversationHistory);
        bool noOtherActorHasRecentLoverRequestHistory = !details.Roster.Keys.Any(
            historyOwnerSeat => historyOwnerSeat != actorSeat && social.History(historyOwnerSeat, loverRequestHistoryType).Any(
                historyEvent => historyEvent.Class < historyMaximumClassExclusive));

        Multiply(34, noOtherActorHasRecentLoverRequestHistory);
        bool noOtherActorHasCompletedPromisedDate = !details.Roster.Keys.Any(
            historyOwnerSeat => historyOwnerSeat != actorSeat && social.History(historyOwnerSeat, completedPromisedDateHistoryType).Any());

        Multiply(35, noOtherActorHasCompletedPromisedDate);
        bool hasNoEncounterWitnessHistory = !social.History(actorSeat, encounterWitnessHistoryType).Any();

        Multiply(36, hasNoEncounterWitnessHistory);
        bool hasNoReceivedStoredForceEncounter = !details.Roster.Keys.Any(
            initiatorSeat => social.HasOrdinaryStoredAction(
                actorSeat,
                initiatorSeat,
                (int)CampusAction.ForceEncounter,
                sent: false));

        Multiply(37, hasNoReceivedStoredForceEncounter);
        bool hasNoRecentContestWitnessHistory = !social.History(actorSeat, contestWitnessHistoryType).Any(
            contestWitnessEvent => contestWitnessEvent.Class < shortHistoryMaximumClassExclusive);

        Multiply(38, hasNoRecentContestWitnessHistory);
        bool hasRecentPromisedDateResultTwo = social.HasHistoryEvent(
            actorSeat,
            completedPromisedDateHistoryType,
            2,
            2);

        Multiply(40, hasRecentPromisedDateResultTwo);
        bool hasRecentPromisedDateResultThree = social.HasHistoryEvent(
            actorSeat,
            completedPromisedDateHistoryType,
            3,
            2);

        Multiply(41, hasRecentPromisedDateResultThree);
        bool hasEatenOutWithoutAlwaysHungryTrait = !social.HasTrait(actorSeat, 23) && social.HasPeriodEventCompletion(actorSeat, goEatCompletionEventType);

        Multiply(70, hasEatenOutWithoutAlwaysHungryTrait);
        bool isIndecisiveWithMultiplePositiveLoveTargets = social.HasTrait(actorSeat, 26) && details.Roster.Keys.Count(
            loveTargetSeat => social.RelationshipLevel(actorSeat, loveTargetSeat, 0) < 2) > 1;

        Multiply(73, isIndecisiveWithMultiplePositiveLoveTargets);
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

        Multiply(74, competitiveWithContestWinOrFightLossHistory);
        bool isCompetitiveWithMorePopularSameGenderPeer = social.HasTrait(actorSeat, 27) && details.Roster.Keys.Any(
            peerSeat => peerSeat != actorSeat && details.Roster[actorSeat].Gender == details.Roster[peerSeat].Gender &&
            social.IntroductionPopularityTier(actorSeat) < social.IntroductionPopularityTier(peerSeat));

        Multiply(75, isCompetitiveWithMorePopularSameGenderPeer);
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

            Multiply(coefficientRow, coefficientApplies);
        }

        for (int traitIndex = firstTraitInRange; traitIndex <= lastTraitInRange; traitIndex++)
        {
            int traitCoefficientRow = 43 + traitIndex;
            bool hasIndexedTrait = social.HasTrait(actorSeat, traitIndex);

            Multiply(traitCoefficientRow, hasIndexedTrait);
        }

        if (actionId != (int)CampusAction.Confess)
        {
            bool hasCharmingTrait = social.HasTrait(actorSeat, 4);

            Multiply(46, hasCharmingTrait);
        }

        bool isSeriousDuringCampusTime = social.HasTrait(actorSeat, 14) && OrdinaryCampusTime(period, details);

        Multiply(56, isSeriousDuringCampusTime);
        bool isClassPresidentDuringCampusTime = social.HasTrait(actorSeat, 21) && OrdinaryCampusTime(period, details);

        Multiply(64, isClassPresidentDuringCampusTime);
        bool schemingWithMasochistPeer = social.HasTrait(actorSeat, 28) && details.Roster.Keys.Any(
            traitOwnerSeat => traitOwnerSeat != actorSeat && social.HasTrait(traitOwnerSeat, 31));

        Multiply(77, schemingWithMasochistPeer);
        bool hasMasochistTrait = social.HasTrait(actorSeat, 31);

        Multiply(86, hasMasochistTrait);
        bool isWildDuringCampusTime = social.HasTrait(actorSeat, 30) && OrdinaryCampusTime(period, details);

        Multiply(84, isWildDuringCampusTime);
        bool isNotWildDuringCampusTime = !social.HasTrait(actorSeat, 30) && OrdinaryCampusTime(period, details);

        Multiply(85, isNotWildDuringCampusTime);
        bool lacksEvilTrait = !social.HasTrait(actorSeat, 33);

        Multiply(91, lacksEvilTrait);
        bool hasDeafTrait = social.HasTrait(actorSeat, 34);

        Multiply(92, hasDeafTrait);
        if (!CampusSocialState.IsEncounterConversation(actionId))
        {
            bool hasExploitableTrait = social.HasTrait(actorSeat, 35);

            Multiply(93, hasExploitableTrait);
        }

        bool hasAsexualTrait = social.HasTrait(actorSeat, 36);

        Multiply(94, hasAsexualTrait);
        bool hasLuckyTrait = social.HasTrait(actorSeat, 37);

        Multiply(95, hasLuckyTrait);
        bool hasPeerWithHighAssessment = details.Roster.Keys.Any(
            assessedPeerSeat => assessedPeerSeat != actorSeat && social.OrdinaryAssessmentGrade(assessedPeerSeat, week) == highAssessmentGrade);

        Multiply(101, hasPeerWithHighAssessment);
        bool hasAcceptedReceivedInsultToday = social.HasDailyAcceptedReceived(actorSeat, (int)CampusAction.Insult);

        Multiply(103, hasAcceptedReceivedInsultToday);
        bool hasLowCurrentWeekAssessment = social.OrdinaryAssessmentGrade(actorSeat, week) is >= 0 and < lowAssessmentGradeMaximumExclusive;

        Multiply(104, hasLowCurrentWeekAssessment);
        bool hasReceivedBreakUpToday = social.HasDailyReceived(actorSeat, (int)CampusAction.BreakUp);

        Multiply(105, hasReceivedBreakUpToday);
        bool hasRecentMassageResultTwoAsSecondParticipant = social.HasHistoryEvent(
            actorSeat,
            massageHistoryType,
            null,
            2,
            -1,
            actorSeat);

        Multiply(129, hasRecentMassageResultTwoAsSecondParticipant);
        bool hasRecentMassageResultTwoAsFirstParticipant = social.HasHistoryEvent(
            actorSeat,
            massageHistoryType,
            null,
            2,
            actorSeat);

        Multiply(130, hasRecentMassageResultTwoAsFirstParticipant);
        if (actionId != (int)CampusAction.Massage)
        {
            bool isInOwnChangingRoom = IsOwnChangingRoom(currentRoomId, details.Roster[actorSeat].Gender);

            Multiply(131, isInOwnChangingRoom);
        }

        bool hasAcceptedHaveFunToday = AcceptedDailyEither((int)CampusAction.HaveFun) || AcceptedDailyEither((int)CampusAction.GroupHaveFun);

        Multiply(132, hasAcceptedHaveFunToday);
        bool hasAcceptedKaraokeToday = AcceptedDailyEither((int)CampusAction.GoToKaraoke) || AcceptedDailyEither((int)CampusAction.GroupGoToKaraoke);

        Multiply(133, hasAcceptedKaraokeToday);
        bool hasAcceptedStudyAtHomeToday = Enumerable.Range(0, GameSession.SeatCount).Any(
            otherSeat => social.DailyConversation(actorSeat, otherSeat, (int)CampusAction.StudyAtHome).Acceptances != 0 ||
                social.DailyConversation(otherSeat, actorSeat, receivedStudyAtHomeWithEncounterAction).Acceptances != 0);

        Multiply(134, hasAcceptedStudyAtHomeToday);
        bool isEveningAfterRecentClassTogether = period == CampusPeriod.Evening && social.HasHistoryEvent(
            actorSeat,
            classTogetherHistoryType,
            null,
            2);

        Multiply(142, isEveningAfterRecentClassTogether);
        bool hasRecentOutingAbsence = social.HasHistoryEvent(
            actorSeat,
            outingAbsenceHistoryType,
            null,
            2);

        Multiply(149, hasRecentOutingAbsence);
        int virtue = social.Virtue(actorSeat);
        if (virtue is >= 2 and <= 4 && actionId != (int)CampusAction.StudyAtHome &&
            !(CampusSocialState.IsEncounterConversation(actionId) && virtue >= 3))
        {
            int virtueCoefficientRow = 150 + virtue;

            Multiply(virtueCoefficientRow, true);
        }

        bool hasReceivedDoNotGetInvolvedToday = social.HasDailyReceived(actorSeat, doNotGetInvolvedAction);

        Multiply(156, hasReceivedDoNotGetInvolvedToday);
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

        Multiply(159, hasNearbyFightWithHatedNonfighter);
        bool isSoleClubMember = details.Roster.Values.Count(
            member => member.Club == details.Roster[actorSeat].Club) == 1;

        Multiply(160, isSoleClubMember);
        bool isAfterFirstWeek = week != 0;

        Multiply(162, isAfterFirstWeek);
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

                Multiply(contactCoefficientRow, hasRecentAcceptedContact);
            }
        }

        if (!(CampusSocialState.IsEncounterConversation(actionId) && actionId is (int)CampusAction.Touch or (int)CampusAction.InviteToEncounter))
        {
            bool hasExactlyOneOtherInRoom = population.Count(
                roomCandidate => roomCandidate.Room == currentRoomId && roomCandidate.Seat != actorSeat) == 1;

            Multiply(170, hasExactlyOneOtherInRoom);
        }

        bool doesNotHaveExactlyOneOtherInRoom = population.Count(
            roomCandidate => roomCandidate.Room == currentRoomId && roomCandidate.Seat != actorSeat) != 1;

        Multiply(171, doesNotHaveExactlyOneOtherInRoom);
        bool hasHighPopularityTier = social.IntroductionPopularityTier(actorSeat) >= popularityThreshold;

        Multiply(173, hasHighPopularityTier);
        bool hasAcceptedSentTouchToday = social.HasDailyAcceptedSent(actorSeat, (int)CampusAction.Touch);

        Multiply(175, hasAcceptedSentTouchToday);
        if (actionId != (int)CampusAction.InviteToEncounter)
        {
            bool hasAnnouncedCheatingToday = details.Roster.Keys.Any(
                recipientSeat => social.DailyConversation(actorSeat, recipientSeat, announceCheatingAction).Total != 0);

            Multiply(180, hasAnnouncedCheatingToday);
        }

        for (int dateResultValue = 0; dateResultValue < historyValueCount; dateResultValue++)
        {
            int dateResultCoefficientRow = 183 + dateResultValue;
            bool hasCurrentClassDateResult = social.HasHistoryEvent(
                actorSeat,
                completedPromisedDateHistoryType,
                dateResultValue,
                0);

            Multiply(dateResultCoefficientRow, hasCurrentClassDateResult);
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

            Multiply(historyCoefficientRow, hasMappedRecentHistory);
        }

        bool hasRecentEncounterContestWin = social.HasHistoryEvent(
            actorSeat,
            encounterContestCompetitorHistoryType,
            1,
            2);

        Multiply(188, hasRecentEncounterContestWin);
        if (actionId != (int)CampusAction.Confess)
        {
            bool hasCurrentClassConversationContestLoss = social.HasHistoryEvent(
                actorSeat,
                conversationContestCompetitorHistoryType,
                0,
                0);

            Multiply(197, hasCurrentClassConversationContestLoss);
        }

        bool hasCurrentClassConversationContestWin = social.HasHistoryEvent(
            actorSeat,
            conversationContestCompetitorHistoryType,
            1,
            0);

        Multiply(198, hasCurrentClassConversationContestWin);
        bool isFridayOrSaturday = details.Weekday is DayOfWeek.Friday or DayOfWeek.Saturday;

        Multiply(203, isFridayOrSaturday);
        if (actionId is not ((int)CampusAction.StudyAtHome or (int)CampusAction.Confess or (int)CampusAction.Touch or (int)CampusAction.InviteToEncounter))
        {
            bool hasStrongLoveMatrixTarget = Enumerable.Range(0, GameSession.SeatCount).Any(
                matrixTargetSeat => social.OrdinaryMatrixLevel(actorSeat, matrixTargetSeat, 0) == 0);

            Multiply(204, hasStrongLoveMatrixTarget);
            bool hasModerateLoveMatrixTarget = Enumerable.Range(0, GameSession.SeatCount).Any(
                matrixTargetSeat => social.OrdinaryMatrixLevel(actorSeat, matrixTargetSeat, 0) == 1);

            Multiply(205, hasModerateLoveMatrixTarget);
        }
        if (actionId is not ((int)CampusAction.AskToShow or (int)CampusAction.ForceEncounter))
        {
            bool lacksSchemingTrait = !social.HasTrait(actorSeat, 28);

            Multiply(208, lacksSchemingTrait);
        }

        if (actionId != (int)CampusAction.InviteToEncounter)
        {
            bool isTeacherWithVirtueAboveOne = actorSeat == GameSession.TeacherSeat && virtue > 1;

            Multiply(210, isTeacherWithVirtueAboveOne);
        }

        bool hasAcceptedReceivedEncourageFriendlinessToday = social.HasDailyAcceptedReceived(actorSeat, (int)CampusAction.EncourageFriendliness);

        Multiply(211, hasAcceptedReceivedEncourageFriendlinessToday);
        if (!CampusSocialState.IsEncounterConversation(actionId))
        {
            bool hasAcceptedReceivedReprimandToday = social.HasDailyAcceptedReceived(actorSeat, (int)CampusAction.Reprimand);

            Multiply(212, hasAcceptedReceivedReprimandToday);
        }

        bool lacksExploitableTrait = !social.HasTrait(actorSeat, 35);

        Multiply(213, lacksExploitableTrait);
        bool isNotZeroVirtueTeacher = actorSeat != GameSession.TeacherSeat || virtue != 0;

        Multiply(214, isNotZeroVirtueTeacher);
        if (actionId is not ((int)CampusAction.AskToShow or (int)CampusAction.ForceEncounter))
        {
            bool schemingWithExploitableRosterMember = social.HasTrait(actorSeat, 28) && details.Roster.Keys.Any(
                traitOwnerSeat => social.HasTrait(traitOwnerSeat, 35));

            Multiply(233, schemingWithExploitableRosterMember);
        }

        bool hasSomeoneWithGrievanceAgainstActor = details.Roster.Keys.Any(
            grievanceOwnerSeat => social.HasOpinionFlag(grievanceOwnerSeat, actorSeat, grievanceOpinionOffset));

        Multiply(235, hasSomeoneWithGrievanceAgainstActor);
        bool hasMissedDateAsFirstParticipant = details.Roster.Keys.Any(
            datePartnerSeat => social.HasHistoryEvent(
                actorSeat,
                missedDateHistoryType,
                0,
                null,
                actorSeat,
                datePartnerSeat));

        Multiply(236, hasMissedDateAsFirstParticipant);
        bool isNotFinalCycleFriday = !(details.Weekday == DayOfWeek.Friday && details.CycleDay % OrdinarySharedCycleDays == OrdinarySharedLastCycleDay);

        Multiply(238, isNotFinalCycleFriday);
        bool isFinalCycleFriday = details.Weekday == DayOfWeek.Friday && details.CycleDay % OrdinarySharedCycleDays == OrdinarySharedLastCycleDay;

        Multiply(239, isFinalCycleFriday);
        bool anyAgreement = details.Roster.Keys.Any(
            agreementPartnerSeat => social.EncounterTargetState(actorSeat, agreementPartnerSeat) is var encounterState &&
            (encounterState.AgreementFrom is not null || encounterState.AgreementTo is not null));
        bool isSinglemindedWithEncounterAgreement = social.HasTrait(actorSeat, 25) && anyAgreement;

        Multiply(240, isSinglemindedWithEncounterAgreement);
        bool hasVirtueAboveOneWithEncounterAgreement = virtue > 1 && anyAgreement;

        Multiply(241, hasVirtueAboveOneWithEncounterAgreement);
        if (actionId != (int)CampusAction.StudyAtHome)
        {
            bool isEveningWithUniformReady = period == CampusPeriod.Evening && UniformReady(actorSeat, period, details);

            Multiply(246, isEveningWithUniformReady);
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

        Multiply(249, hasRecentOutingActivityHistory);
        bool linkedPartnerSeatIsNonzero = social.AiActivity(actorSeat).LinkedPartnerSeat != 0;

        Multiply(252, linkedPartnerSeatIsNonzero);
        int traitCount = new[]
        {
            10,
            12,
            26
        }.Count(
            trait => social.HasTrait(actorSeat, trait));
        bool hasOneShyMelancholicOrIndecisiveTrait = traitCount == 1;

        Multiply(253, hasOneShyMelancholicOrIndecisiveTrait);
        bool hasTwoShyMelancholicOrIndecisiveTraits = traitCount == 2;

        Multiply(254, hasTwoShyMelancholicOrIndecisiveTraits);
        if (actionId != (int)CampusAction.InviteToEncounter)
        {
            bool isNotArousedMoodAxis = effectiveMoodAxis != PlannerArousedMoodAxis;

            Multiply(255, isNotArousedMoodAxis);
        }

        bool isAutonomousPlayer = actorSeat == details.PlayerSeat && GameSession.EffectiveAutoPlayer;

        Multiply(257, isAutonomousPlayer);
        bool isAutonomousPlayerDuringCampusTime = actorSeat == details.PlayerSeat && GameSession.EffectiveAutoPlayer && OrdinaryCampusTime(period, details);

        Multiply(258, isAutonomousPlayerDuringCampusTime);
        bool hasMoreThanFourEncounterPartners = Enumerable.Range(0, GameSession.SeatCount).Count(
            encounterPartnerSeat => social.EncounterTargetState(actorSeat, encounterPartnerSeat).PairCount != 0) > pairCountThreshold;

        Multiply(259, hasMoreThanFourEncounterPartners);

        return;

        bool AcceptedDailyEither(int actionId)
        {
            return social.HasDailyAcceptedSent(actorSeat, actionId) || social.HasDailyAcceptedReceived(actorSeat, actionId);
        }

        void Multiply(int coefficientRow, bool enabled)
        {
            AddCoefficientRowIf(coefficientRows, coefficientRow, enabled);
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
