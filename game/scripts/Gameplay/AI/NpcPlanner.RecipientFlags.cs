using AAReborn.Characters;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.AI;

internal sealed partial class NpcPlanner
{
    private const int PlannerPredicateRepeatCount = 2;

    private CoefficientRows RecipientCoefficientRows(RecipientEvaluation evaluation, PlanningInputs inputs, TargetedAttempt attempt)
    {
        const int aloneWithLovedTargetRow = 230;
        const int sameRoomLoveThreshold = 29;
        var coefficientRows = new CoefficientRows();
        EmitRecipientFlags(coefficientRows, evaluation, inputs, attempt.MoodAxis);
        bool aloneWithTarget = inputs.Actor.Room == evaluation.Target.Room && attempt.RoomPeers == 1;
        AddCoefficientRowIf(coefficientRows, aloneWithLovedTargetRow, aloneWithTarget && inputs.Social.RelationshipCount(inputs.Actor.Seat, evaluation.Target.Seat, 0) > sameRoomLoveThreshold);

        return coefficientRows;
    }

    private void EmitRecipientFlags(CoefficientRows coefficientRows, RecipientEvaluation evaluation, PlanningInputs inputs, int actorMoodAxis)
    {
        ((int actorSeat, _), CampusPeriod period, ClassData details, CampusSocialState social) = inputs;
        (int action, NpcCandidate recipientCandidate, int? recipientOfTopic, int coefficientColumn) = evaluation;

        if (social.AiActivity(recipientCandidate.Seat).IsLunchWithdrawn)
            return;

        int recipient = recipientCandidate.Seat;
        RosterMember actor = details.Roster[actorSeat];
        RosterMember member = details.Roster[recipient];
        int love = social.RelationshipLevel(actorSeat, recipient, 0);
        int like = social.RelationshipLevel(actorSeat, recipient, 1);
        int dislike = social.RelationshipLevel(actorSeat, recipient, 2);
        int hate = social.RelationshipLevel(actorSeat, recipient, 3);
        int recipientMoodAxis = EffectiveMoodAxis(recipient, social);
        int basis = love == 0 ? 2 : like == 0 ? 3 : love == 1 ? 4 : like == 1 ? 5 : hate < 2 ? 6 : dislike <= 1 ? 7 : 8;
        coefficientRows.Add(0);
        coefficientRows.Add(basis);
        bool lover = social.HasLover(actorSeat, recipient);
        var affection = new RecipientAffection(love, lover, RankRelationshipAxes(social, actorSeat, recipient).Primary);
        EmitOrdinarySharedRecipientFlags(coefficientRows, evaluation, inputs, affection);
        bool actorHasGrievanceAgainstRecipient = social.HasOpinionFlag(actorSeat, recipient, 6);

        AddCoefficientRowIf(coefficientRows, 13, actorHasGrievanceAgainstRecipient);

        for (var moodSourceFactorRow = 15; moodSourceFactorRow <= 18; moodSourceFactorRow++)
        {
            int opinionByteOffset = 0x3a + moodSourceFactorRow - 15;
            bool recipientIsRecordedMoodSource = social.HasOpinionFlag(actorSeat, recipient, opinionByteOffset);

            AddCoefficientRowIf(coefficientRows, moodSourceFactorRow, recipientIsRecordedMoodSource);
        }

        bool acceptedRecipientEncounterHistoryWithoutStrongLove = love != 0 && social.History(actorSeat, 66).Any(encounterRequestEvent => encounterRequestEvent.Payload > 0 && encounterRequestEvent.Matches(recipient, actorSeat));

        AddCoefficientRowIf(coefficientRows, 19, acceptedRecipientEncounterHistoryWithoutStrongLove);
        bool hasRecentAcceptedIgnoreRequestAboutRecipient = social.HasHistoryEvent(actorSeat, 65, 1, 2, -1, actorSeat, recipient);

        AddCoefficientRowIf(coefficientRows, 20, hasRecentAcceptedIgnoreRequestAboutRecipient);
        bool recipientNotSad = recipientMoodAxis != 4;

        AddCoefficientRowIf(coefficientRows, 21, recipientNotSad);
        bool recipientNotAngry = recipientMoodAxis != 3;

        AddCoefficientRowIf(coefficientRows, 22, recipientNotAngry);
        bool differentClubs = actor.Club != member.Club;

        AddCoefficientRowIf(coefficientRows, 23, differentClubs);
        bool recipientInClassroom = recipientCandidate.Room == (int)CampusRoom.Classroom;

        AddCoefficientRowIf(coefficientRows, 25, recipientInClassroom);
        bool recentLunchWithRecipient = social.HasHistorySeat(actorSeat, 37, 2, recipient);

        AddCoefficientRowIf(coefficientRows, 26, recentLunchWithRecipient);
        bool recentRestWithRecipient = social.HasHistorySeat(actorSeat, 38, 2, recipient);

        AddCoefficientRowIf(coefficientRows, 27, recentRestWithRecipient);
        bool recentPromisedDateWithRecipient = social.HasHistorySeat(actorSeat, 20, 2, recipient);

        AddCoefficientRowIf(coefficientRows, 31, recentPromisedDateWithRecipient);
        int loverStatusFactorRow = lover ? 32 : 33;

        AddCoefficientRowIf(coefficientRows, loverStatusFactorRow, true);
        const int pardonHistoryType = 71;
        const int recentPardonClassLimit = 2;
        const int repeatedPardonThreshold = 2;
        const int manyPardonsThreshold = 3;
        var repeatedRecentPardonsForRecipient = false;
        var manyRecentPardonsForRecipient = false;

        foreach (CampusSocialEvent pardon in social.History(actorSeat, pardonHistoryType))
        {
            if (pardon.Class >= recentPardonClassLimit || pardon.Payload <= repeatedPardonThreshold || !pardon.Matches(recipient))
                continue;

            repeatedRecentPardonsForRecipient = true;

            if (pardon.Payload > manyPardonsThreshold)
            {
                manyRecentPardonsForRecipient = true;

                break;
            }
        }

        AddCoefficientRowIf(coefficientRows, 51, manyRecentPardonsForRecipient);

        AddThirdPartyRows();
        bool easygoingRecentLoveTokenForRecipient = social.HasTrait(actorSeat, 0) && social.HasHistoryEvent(actorSeat, 70, null, 2, recipient);

        AddCoefficientRowIf(coefficientRows, 54, easygoingRecentLoveTokenForRecipient);
        int genderTraitFactorRow = 57 + member.Gender;
        int recipientGenderTraitIndex = 2 + member.Gender;
        bool genderAvoidanceWithoutStrongAffection = social.HasTrait(actorSeat, recipientGenderTraitIndex) && love != 0 && like != 0;

        AddCoefficientRowIf(coefficientRows, genderTraitFactorRow, genderAvoidanceWithoutStrongAffection);
        bool charmingWithReciprocatedLove = social.HasTrait(actorSeat, 4) && social.RelationshipLevel(recipient, actorSeat, 0) < 2;

        AddCoefficientRowIf(coefficientRows, 59, charmingWithReciprocatedLove);

        bool obedientMutualStrongLike = social.HasTrait(actorSeat, 8) && like == 0 && social.RelationshipLevel(recipient, actorSeat, 1) == 0;

        AddCoefficientRowIf(coefficientRows, 67, obedientMutualStrongLike);
        bool obedientMutualStrongLove = social.HasTrait(actorSeat, 8) && love == 0 && social.RelationshipLevel(recipient, actorSeat, 0) == 0;

        AddCoefficientRowIf(coefficientRows, 68, obedientMutualStrongLove);
        bool positiveActorEnergetic = social.HasTrait(actorSeat, 9) && actorMoodAxis == 0;

        AddCoefficientRowIf(coefficientRows, 69, positiveActorEnergetic);
        bool shyWithHighSociabilityRecipient = social.HasTrait(actorSeat, 10) && social.Sociability(recipient) > 2;

        AddCoefficientRowIf(coefficientRows, 70, shyWithHighSociabilityRecipient);

        bool indecisiveWithoutRecipientAffection = social.HasTrait(actorSeat, 26) && Affinity(recipient, actorSeat, social) > 1;

        AddCoefficientRowIf(coefficientRows, 72, indecisiveWithoutRecipientAffection);
        bool pervertedArousedRecipientWithActorOrientationMatch = social.HasTrait(actorSeat, 13) && recipientMoodAxis == 6 && RecipientOrientation() >= 0;

        AddCoefficientRowIf(coefficientRows, 73, pervertedArousedRecipientWithActorOrientationMatch);
        bool seriousRecipientHasNoOutingAbsenceHistory = social.HasTrait(actorSeat, 14) && !social.History(recipient, 45).Any();

        AddCoefficientRowIf(coefficientRows, 74, seriousRecipientHasNoOutingAbsenceHistory);
        bool calmWithSeriousOrNormalRecipient = social.HasTrait(actorSeat, 15) && recipientMoodAxis is 7 or 8;

        AddCoefficientRowIf(coefficientRows, 75, calmWithSeriousOrNormalRecipient);

        bool actorPassive = social.HasTrait(actorSeat, 19);

        AddCoefficientRowIf(coefficientRows, 79, actorPassive);
        bool recipientReceivedAdviceToday = Enumerable.Range((int)CampusAction.EncourageStudy, PlannerPredicateAdviceCount).Any(adviceAction => social.HasDailyReceived(recipient, adviceAction));

        AddCoefficientRowIf(coefficientRows, 83, recipientReceivedAdviceToday);

        bool alwaysHungryRecipientWithoutLunch = social.HasTrait(actorSeat, 23) && period == CampusPeriod.Lunch && !social.HasGroupCompletion(recipient, (int)CampusAction.GroupHaveLunch);

        AddCoefficientRowIf(coefficientRows, 86, alwaysHungryRecipientWithoutLunch);
        bool alwaysHungryRecipientWithoutRest = social.HasTrait(actorSeat, 23) && !social.HasGroupCompletion(recipient, (int)CampusAction.GroupTakeRest);

        AddCoefficientRowIf(coefficientRows, 87, alwaysHungryRecipientWithoutRest);
        bool romanticRecipientHasNoLover = social.HasTrait(actorSeat, 24) && !details.Roster.Keys.Any(possibleLoverSeat => social.HasLover(recipient, possibleLoverSeat));

        AddCoefficientRowIf(coefficientRows, 89, romanticRecipientHasNoLover);
        bool romanticLikedRecipientHasOtherLover = social.HasTrait(actorSeat, 24) && love < 2 && social.HasOtherLover(recipient, actorSeat);

        AddCoefficientRowIf(coefficientRows, 90, romanticLikedRecipientHasOtherLover);
        bool singlemindedWithFormalLover = social.HasTrait(actorSeat, 25) && lover;

        AddCoefficientRowIf(coefficientRows, 91, singlemindedWithFormalLover);

        if (social.HasTrait(actorSeat, 28))
        {
            bool schemingRecipientMasochist = social.HasTrait(recipient, 31);

            AddCoefficientRowIf(coefficientRows, 98, schemingRecipientMasochist);
            bool schemingStrongLoveForRecipient = love == 0;

            AddCoefficientRowIf(coefficientRows, 99, schemingStrongLoveForRecipient);

            bool schemingNonneutralHateForRecipient = hate < 2;

            AddCoefficientRowIf(coefficientRows, 102, schemingNonneutralHateForRecipient);

            if (actor.Gender == 1 && member.Gender == 1 && OrientationPair(actorSeat, true, social) >= 0)
            {
                int partnerCount = StrongLoveCount(recipient);
                bool schemingRecipientHasMostOutgoingStrongLove = details.Roster.Keys.All(comparisonSeat => StrongLoveCount(comparisonSeat) <= partnerCount);

                AddCoefficientRowIf(coefficientRows, 104, schemingRecipientHasMostOutgoingStrongLove);
            }
        }

        bool diligentRecipientSuperiorInBothAbilities = social.HasTrait(actorSeat, 29) && social.AbilityGrade(actorSeat, 0) < social.AbilityGrade(recipient, 0) && social.AbilityGrade(actorSeat, 1) < social.AbilityGrade(recipient, 1);

        AddCoefficientRowIf(coefficientRows, 105, diligentRecipientSuperiorInBothAbilities);
        bool schemingSameClubRecipientSuperiorClubGrade = social.HasTrait(actorSeat, 28) && actor.Club == member.Club && social.AbilityGrade(actorSeat, 2) < social.AbilityGrade(recipient, 2);

        AddCoefficientRowIf(coefficientRows, 106, schemingSameClubRecipientSuperiorClubGrade);
        bool masochistActorSchemingRecipient = social.HasTrait(actorSeat, 31) && social.HasTrait(recipient, 28);

        AddCoefficientRowIf(coefficientRows, 109, masochistActorSchemingRecipient);
        bool recipientRainbow = social.HasTrait(recipient, 38);

        AddCoefficientRowIf(coefficientRows, 115, recipientRainbow);
        int playerSeat = details.PlayerSeat;

        if (Factor(_targetFactors, 116, coefficientColumn) != 1 && actor.Gender == 0 && details.Roster.TryGetValue(playerSeat, out RosterMember? player) && player.Gender == 0 && RecipientOrientation() >= 0 && (social.HasTrait(actorSeat, 4) || social.HasTrait(actorSeat, 27) || social.HasTrait(actorSeat, 28)))
        {
            CampusSocialEvent? mostNoted = social.History(playerSeat, 1).Where(contactEvent => contactEvent.Payload > 2 && contactEvent.Seats.Length > 0).MaxBy(contactEvent => contactEvent.Payload);
            bool recipientIsPlayersMostFrequentContact = mostNoted?.Seats[0] == recipient;

            AddCoefficientRowIf(coefficientRows, 116, recipientIsPlayersMostFrequentContact);
        }

        bool teacherRecipientHasStatusFlagForOther = actorSeat == GameSession.TeacherSeat && Enumerable.Range(0, GameSession.SeatCount).Any(flaggedSeat => flaggedSeat != actorSeat && social.HasStatusSeatFlag(recipient, flaggedSeat));

        AddCoefficientRowIf(coefficientRows, 121, teacherRecipientHasStatusFlagForOther);
        bool teacherRecipientHadAcceptedFightToday = actorSeat == GameSession.TeacherSeat && (social.HasDailyAcceptedSent(recipient, (int)CampusAction.Fight) || social.HasDailyReceived(recipient, (int)CampusAction.Fight, acceptedOnly: true));

        AddCoefficientRowIf(coefficientRows, 122, teacherRecipientHadAcceptedFightToday);
        bool sameClub = actor.Club == member.Club;

        AddCoefficientRowIf(coefficientRows, 124, sameClub);
        bool needsAdvice = social.HasHistoryEvent(recipient, 30, null, 2) || social.HasHistoryEvent(recipient, 23, null, 2) || social.HasHistoryEvent(recipient, 25, null, 2);
        bool recipientMatrixHasHateLevelBelowNeutral = Enumerable.Range(0, GameSession.SeatCount).Any(matrixSeat => social.OrdinaryMatrixLevel(recipient, matrixSeat, 3) < 2);

        AddCoefficientRowIf(coefficientRows, 148, recipientMatrixHasHateLevelBelowNeutral);
        AddCoefficientRowIf(coefficientRows, 149, !needsAdvice);
        bool recipientWithoutStatusFlagsOrAcceptedAffection = !Enumerable.Range(0, GameSession.SeatCount).Any(flaggedSeat => social.HasStatusSeatFlag(recipient, flaggedSeat)) && !Enumerable.Range((int)CampusAction.Hug, PlannerPredicateAbilityCount).Any(affectionAction => social.HasDailyAcceptedSent(recipient, affectionAction));

        AddCoefficientRowIf(coefficientRows, 150, recipientWithoutStatusFlagsOrAcceptedAffection);
        AddCoefficientRowIf(coefficientRows, 151, needsAdvice);
        AddCoefficientRowIf(coefficientRows, 152, needsAdvice);
        bool receivedGetAlongAboutRecipient = social.HasHistoryEvent(actorSeat, 62, null, null, -1, actorSeat, recipient);

        AddCoefficientRowIf(coefficientRows, 159, receivedGetAlongAboutRecipient);

        for (var abilityKind = 0; abilityKind < PlannerPredicateAbilityCount; abilityKind++)
        {
            bool lower = social.AbilityGrade(recipient, abilityKind) < social.AbilityGrade(actorSeat, abilityKind);
            int teacherLowerGradeRow = 117 + abilityKind;
            bool teacherRecipientHasLowerApplicableGrade = lower && actorSeat == GameSession.TeacherSeat && (abilityKind != 2 || actor.Club == member.Club);

            AddCoefficientRowIf(coefficientRows, teacherLowerGradeRow, teacherRecipientHasLowerApplicableGrade);
            int lowerRecipientGradeRow = 143 + abilityKind * 2;

            AddCoefficientRowIf(coefficientRows, lowerRecipientGradeRow, lower);
            int adviceFromRecipientRow = 172 + abilityKind;
            int adviceAction = (int)CampusAction.EncourageStudy + abilityKind;
            bool receivedAbilityAdviceFromRecipient = social.HasDailyReceived(actorSeat, adviceAction, recipient);

            AddCoefficientRowIf(coefficientRows, adviceFromRecipientRow, receivedAbilityAdviceFromRecipient);
            int sharedTrainingHistoryRow = 175 + abilityKind;
            int trainingHistoryType = 34 + abilityKind;
            bool sharedTrainingAtDayClass = HistoryClassThree(trainingHistoryType);

            AddCoefficientRowIf(coefficientRows, sharedTrainingHistoryRow, sharedTrainingAtDayClass);
            int recipientGradeNotLowerRow = 178 + abilityKind;

            AddCoefficientRowIf(coefficientRows, recipientGradeNotLowerRow, !lower);
        }

        bool sameClubForActivity = actor.Club == member.Club;

        AddCoefficientRowIf(coefficientRows, 185, sameClubForActivity);

        for (var activityHistoryIndex = 0; activityHistoryIndex < PlannerPredicateAbilityCount; activityHistoryIndex++)
        {
            int sharedDailyActivityHistoryRow = 187 + activityHistoryIndex;
            int dailyActivityHistoryType = activityHistoryIndex == 0 ? 32 : 36 + activityHistoryIndex;
            bool sharedDailyActivityAtDayClass = HistoryClassThree(dailyActivityHistoryType);

            AddCoefficientRowIf(coefficientRows, sharedDailyActivityHistoryRow, sharedDailyActivityAtDayClass);
        }

        int recipientOutfit = schoolDay?.Outfit(recipient) ?? 0;
        bool recipientInUniform = recipientOutfit == 0;

        AddCoefficientRowIf(coefficientRows, 196, recipientInUniform);
        bool recipientInSportswear = recipientOutfit == 1;

        AddCoefficientRowIf(coefficientRows, 197, recipientInSportswear);
        bool sameClubMatchingOutfits = schoolDay is not null && actor.Club == member.Club && schoolDay.Outfit(actorSeat) == recipientOutfit;

        AddCoefficientRowIf(coefficientRows, 198, sameClubMatchingOutfits);
        bool recentBestActivityWithRecipient = social.HasHistorySeat(actorSeat, 18, 2, recipient);

        AddCoefficientRowIf(coefficientRows, 199, recentBestActivityWithRecipient);
        bool hasRecentUnresolvedContestWithRecipientInOwnerSlot = social.HasHistoryEvent(actorSeat, 23, -1, 2, -1, recipient) || social.HasHistoryEvent(actorSeat, 25, -1, 2, -1, recipient);

        AddCoefficientRowIf(coefficientRows, 261, hasRecentUnresolvedContestWithRecipientInOwnerSlot);

        if (recipientOfTopic is { } listener)
        {
            bool topicSubjectHasStatusFlagForListener = social.HasStatusSeatFlag(recipient, listener);

            AddCoefficientRowIf(coefficientRows, 272, topicSubjectHasStatusFlagForListener);
            bool topicSubjectIsListenersLover = social.HasLover(recipient, listener);

            AddCoefficientRowIf(coefficientRows, 275, topicSubjectIsListenersLover);
            bool topicSubjectHasAffectionForListener = Affinity(recipient, listener, social) < 2;

            AddCoefficientRowIf(coefficientRows, 276, topicSubjectHasAffectionForListener);
        }

        bool actorHasStatusFlagForRecipient = actorSeat != recipient && social.HasStatusSeatFlag(actorSeat, recipient);

        AddCoefficientRowIf(coefficientRows, 284, actorHasStatusFlagForRecipient);
        bool recipientIsTeacher = recipient == GameSession.TeacherSeat;

        AddCoefficientRowIf(coefficientRows, 285, recipientIsTeacher);

        bool encounter = CampusSocialState.IsEncounterConversation(action);

        if (encounter)
            EmitEncounterRecipientFlags(coefficientRows, evaluation, inputs, love);

        int refusals = social.RecentRefusals(actorSeat, recipient, action);
        int attemptWeightCount = social.RecentAttempts(actorSeat, recipient, action);
        bool hasRecentRefusal = refusals > 0;

        AddCoefficientRowIf(coefficientRows, 292, hasRecentRefusal);
        bool tsundereMoreHateThanLoveTokens = social.HasTrait(actorSeat, 5) && social.RelationshipCount(actorSeat, recipient, 0) < social.RelationshipCount(actorSeat, recipient, 3);

        AddCoefficientRowIf(coefficientRows, 300, tsundereMoreHateThanLoveTokens);
        bool recipientReadyBeforeClassWithoutVisit = period == CampusPeriod.BeforeClass && UniformReady(recipient, period, details) && !HasVisitedClassroom(recipient, recipientCandidate.Room);

        AddCoefficientRowIf(coefficientRows, 304, recipientReadyBeforeClassWithoutVisit);
        bool hasRepeatedPardonsOrUnresolvedContestsOverRecipient = repeatedRecentPardonsForRecipient || HasRepeatedUnresolvedContestsOverRecipient();

        AddCoefficientRowIf(coefficientRows, 307, hasRepeatedPardonsOrUnresolvedContestsOverRecipient);
        bool recipientInInfirmary = recipientCandidate.Room == (int)CampusRoom.Infirmary;

        AddCoefficientRowIf(coefficientRows, 311, recipientInInfirmary);
        bool recipientVirtueBelowNormal = social.Virtue(recipient) < 2;

        AddCoefficientRowIf(coefficientRows, 337, recipientVirtueBelowNormal);
        bool differentGenderCharmingRecipient = actor.Gender != member.Gender && social.HasTrait(recipient, 4);

        AddCoefficientRowIf(coefficientRows, 339, differentGenderCharmingRecipient);
        bool recipientPerverted = social.HasTrait(recipient, 13);

        AddCoefficientRowIf(coefficientRows, 340, recipientPerverted);
        bool recipientSeriousDiligentOrClassPresident = social.HasTrait(recipient, 14) || social.HasTrait(recipient, 29) || social.HasTrait(recipient, 21);

        AddCoefficientRowIf(coefficientRows, 341, recipientSeriousDiligentOrClassPresident);
        bool recipientAlwaysHungry = social.HasTrait(recipient, 23);

        AddCoefficientRowIf(coefficientRows, 342, recipientAlwaysHungry);
        bool recipientHasManyPartnersOpinionFromAnyone = details.Roster.Keys.Any(opinionOwnerSeat => social.HasOpinionFlag(opinionOwnerSeat, recipient, 0x3e));

        AddCoefficientRowIf(coefficientRows, 345, recipientHasManyPartnersOpinionFromAnyone);
        bool recentIgnoredContactWithRecipient = social.HasHistorySeat(actorSeat, 80, 1, recipient);

        AddCoefficientRowIf(coefficientRows, 349, recentIgnoredContactWithRecipient);
        bool recipientRecentlyRecordedRepeatedRefusal = social.HasHistorySeat(recipient, 69, 1, actorSeat);

        AddCoefficientRowIf(coefficientRows, 350, recipientRecentlyRecordedRepeatedRefusal);
        bool multipleRecentRefusals = refusals >= PlannerPredicateRepeatCount;

        AddCoefficientRowIf(coefficientRows, 351, multipleRecentRefusals);
        bool sameGenderChivalrousRecipient = actor.Gender == member.Gender && social.HasTrait(recipient, 6);

        AddCoefficientRowIf(coefficientRows, 352, sameGenderChivalrousRecipient);
        bool hasRecentAttempt = attemptWeightCount > 0;

        AddCoefficientRowIf(coefficientRows, 353, hasRecentAttempt);
        bool multipleRecentAttempts = attemptWeightCount >= PlannerPredicateRepeatCount;

        AddCoefficientRowIf(coefficientRows, 354, multipleRecentAttempts);

        void AddThirdPartyRows()
        {
            bool charmingLover = social.HasTrait(actorSeat, 4) && social.RelationshipLevel(recipient, actorSeat, 0) == 0;
            bool jealousLove = social.HasTrait(actorSeat, 11);
            bool jealousLike = jealousLove;
            bool meddlesomeLike = social.HasTrait(actorSeat, 20);
            bool meddlesomeLove = meddlesomeLike;
            bool presidentHate = social.HasTrait(actorSeat, 21);
            bool scheming = social.HasTrait(actorSeat, 28);
            bool schemingAdmirer = scheming && love == 0;
            bool schemingLovedThird = schemingAdmirer;
            bool schemingHatedAdmirer = scheming && hate < 2;

            foreach (int third in details.Roster.Keys)
            {
                if (!(charmingLover || jealousLove || jealousLike || meddlesomeLike || meddlesomeLove || presidentHate || schemingAdmirer || schemingLovedThird || schemingHatedAdmirer))
                    break;

                if (third == actorSeat || third == recipient)
                    continue;

                if (charmingLover && social.HasLover(recipient, third))
                    Match(ref charmingLover, 60);

                int? thirdLove = null;

                if (jealousLove && social.RelationshipLevel(actorSeat, third, 0) == 0 && (thirdLove ??= social.RelationshipLevel(third, recipient, 0)) < 2)
                    Match(ref jealousLove, 71);

                if ((jealousLike || meddlesomeLike || meddlesomeLove) && social.RelationshipLevel(actorSeat, third, 1) < 2)
                {
                    if (jealousLike || meddlesomeLike)
                    {
                        int thirdLike = social.RelationshipLevel(third, recipient, 1);

                        if (jealousLike && thirdLike < 2)
                            Match(ref jealousLike, 77);

                        if (meddlesomeLike && thirdLike > 1)
                            Match(ref meddlesomeLike, 81);
                    }

                    if (meddlesomeLove && (thirdLove ??= social.RelationshipLevel(third, recipient, 0)) == 0)
                        Match(ref meddlesomeLove, 82);
                }

                if (presidentHate && social.RelationshipLevel(recipient, third, 3) < 2 && social.RelationshipLevel(third, recipient, 3) < 2)
                    Match(ref presidentHate, 84);

                if (schemingAdmirer && (thirdLove ??= social.RelationshipLevel(third, recipient, 0)) < 2)
                    Match(ref schemingAdmirer, 100);

                if (schemingLovedThird && social.RelationshipLevel(recipient, third, 0) == 0)
                    Match(ref schemingLovedThird, 101);

                if (schemingHatedAdmirer && (thirdLove ??= social.RelationshipLevel(third, recipient, 0)) == 0)
                    Match(ref schemingHatedAdmirer, 103);
            }

            void Match(ref bool pending, int row)
            {
                coefficientRows.Add(row);
                pending = false;
            }
        }

        int RecipientOrientation()
        {
            bool sameGender = actor.Gender == member.Gender;

            return OrientationPair(actorSeat, sameGender, social);
        }

        bool HasRepeatedUnresolvedContestsOverRecipient()
        {
            const int encounterContestCompetitorHistoryType = 25;
            const int conversationContestCompetitorHistoryType = 23;
            IEnumerable<CampusSocialEvent> encounterContestHistory = social.History(actorSeat, encounterContestCompetitorHistoryType);
            IEnumerable<CampusSocialEvent> conversationContestHistory = social.History(actorSeat, conversationContestCompetitorHistoryType);

            return encounterContestHistory.Concat(conversationContestHistory).Count(contestResultEvent => contestResultEvent.Class < 2 && contestResultEvent.Payload == -1 && contestResultEvent.Matches(recipient)) > PlannerPredicateRepeatCount;
        }

        bool HistoryClassThree(int historyType)
        {
            return social.History(actorSeat, historyType).Any(historyEvent => historyEvent.Class == OrdinaryHistoryDayClass && OrdinaryHistoryIncludesSeat(historyEvent, recipient));
        }

        int StrongLoveCount(int ownerSeat)
        {
            return details.Roster.Keys.Count(otherSeat => otherSeat != ownerSeat && social.RelationshipLevel(ownerSeat, otherSeat, 0) == 0);
        }
    }

    private readonly record struct RecipientEvaluation(int Action, NpcCandidate Target, int? Listener, int Column);
    private readonly record struct RecipientAffection(int Love, bool Lover, RelationshipAxes PrimaryAxes);
}