using AAReborn.Characters.Appearance;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.AI;

internal sealed partial class NpcPlanner
{
    private const int PlannerPredicateMaximumOrdinal = 4;
    private const int PlannerPredicateTraitCount = 39;
    private const int PlannerPredicateAbilityCount = 3;
    private const int PlannerPredicateAdviceCount = 5;
    private const int PlannerPredicateMinimumGroupPeers = 3;
    private const int PlannerPredicateHighAbilityGrade = 6;
    private const int PlannerPredicateLowAbilityGrade = 3;
    private const int PlannerPredicateWeekLength = 7;
    private const int PlannerPredicateMaximumOutfit = 3;
    private const int PlannerPredicateRepeatCount = 2;
    private const int PlannerPredicateCampusClubLimit = 5;
    private const int PlannerPredicateUniformExceptionDay = 42;

    private static SortedSet<int> GroupCoefficientRows(PlanningInputs inputs, int actorMoodAxis, int sociability)
    {
        var ((actorSeat, actorRoom), period, details, social) = inputs;
        // 57AF40 emits the shared sociability, mood, virtue, and trait flags in consecutive rows.
        int actorVirtue = social.Virtue(actorSeat);
        int virtue = Math.Clamp(actorVirtue, 0, PlannerPredicateMaximumOrdinal);
        var coefficientRows = new SortedSet<int>
        {
            0,
            1 + sociability,
            6 + actorMoodAxis,
            15 + virtue
        };
        for (int traitIndex = 0; traitIndex < PlannerPredicateTraitCount; traitIndex++)
        {
            if (social.HasTrait(actorSeat, traitIndex))
            {
                int traitFactorRow = 21 + traitIndex;
                coefficientRows.Add(traitFactorRow);
            }
        }

        bool checkDate = actorRoom == (int)CampusRoom.Station && details.Weekday == DayOfWeek.Sunday &&
            period is >= CampusPeriod.BeforeClass and <= CampusPeriod.BeforeClubs;
        foreach (int other in details.Roster.Keys)
        {
            if (other == actorSeat)
                continue;

            int love = social.RelationshipLevel(actorSeat, other, 0);
            AddCoefficientRowIf(coefficientRows, 62, social.HasLover(actorSeat, other));
            AddCoefficientRowIf(coefficientRows, 63, love == 0);
            AddCoefficientRowIf(coefficientRows, 64, love == 1);
            AddCoefficientRowIf(coefficientRows, 65, social.RelationshipLevel(actorSeat, other, 3) != 2);
            if (checkDate && social.HasDatePromise(actorSeat, other))
            {
                coefficientRows.Add(61);
                checkDate = false;
            }
        }
        AddCoefficientRowIf(coefficientRows, 60, social.HasNpcRoomReservation(actorSeat, actorRoom));

        for (int adviceIndex = 0; adviceIndex < PlannerPredicateAdviceCount; adviceIndex++)
        {
            int coefficientRow = 66 + adviceIndex;
            int adviceAction = (int)CampusAction.EncourageStudy + adviceIndex;
            bool coefficientApplies = social.HasDailyReceived(actorSeat, adviceAction, acceptedOnly: true);

            AddCoefficientRowIf(coefficientRows, coefficientRow, coefficientApplies);
        }

        if (actorSeat == GameSession.TeacherSeat)
        {
            coefficientRows.Add(71);
        }

        return coefficientRows;
    }

    private SortedSet<int> ActionCoefficientRows(int action, TargetedAttempt attempt, PlanningInputs inputs, bool hasEligibleTriad)
    {
        var ((actorSeat, actorRoom), period, details, social) = inputs;
        var (_, subjects, actorMoodAxis) = attempt;
        var coefficientRows = new SortedSet<int>();
        int currentOutfit = schoolDay?.Outfit(actorSeat) ?? (int)WardrobeSlot.Uniform;
        var clothing = schoolDay?.ClothingState(actorSeat) ?? ClothingPreviewState.Dressed;
        bool notWearingDressedSkirt = !((_eligibility?.ActorHasSkirt ?? CharacterAppearanceState.HasSkirt(details.Roster[actorSeat], currentOutfit)) && clothing == ClothingPreviewState.Dressed);
        AddCoefficientRowIf(coefficientRows, 24, notWearingDressedSkirt);
        AddCoefficientRowIf(coefficientRows, 39, !hasEligibleTriad);
        _ = _columns[action].ActionFactorColumn;
        coefficientRows.Add(0);
        var member = details.Roster[actorSeat];
        var roster = details.Roster.Keys.Where(
            otherSeat => otherSeat != actorSeat).ToArray();
        bool ready = UniformReady(actorSeat, period, details);
        bool visited = HasVisitedClassroom(actorSeat, actorRoom);
        bool completedGroupLunch = social.HasGroupCompletion(actorSeat, (int)CampusAction.GroupHaveLunch);
        bool completedGroupRest = social.HasGroupCompletion(actorSeat, (int)CampusAction.GroupTakeRest);
        bool notBeforeClass = period != CampusPeriod.BeforeClass;

        AddCoefficientRowIf(coefficientRows, 5, notBeforeClass);
        bool tooFewRoomPeers = subjects.Count(
            candidate => candidate.Seat != actorSeat && candidate.Room == actorRoom) < PlannerPredicateMinimumGroupPeers;

        AddCoefficientRowIf(coefficientRows, 6, tooFewRoomPeers);
        bool actorIsTeacher = actorSeat == GameSession.TeacherSeat;

        AddCoefficientRowIf(coefficientRows, 8, actorIsTeacher);
        bool noClubPeers = roster.All(
            otherSeat => details.Roster[otherSeat].Club != member.Club);

        AddCoefficientRowIf(coefficientRows, 9, noClubPeers);
        bool notLunchPeriod = period != CampusPeriod.Lunch;

        AddCoefficientRowIf(coefficientRows, 10, notLunchPeriod);
        bool notBeforeClubs = period != CampusPeriod.BeforeClubs;

        AddCoefficientRowIf(coefficientRows, 11, notBeforeClubs);
        bool actorNotReady = !ready;

        AddCoefficientRowIf(coefficientRows, 13, actorNotReady);
        bool isSunday = details.Weekday == DayOfWeek.Sunday;

        AddCoefficientRowIf(coefficientRows, 19, isSunday);
        bool actorTsundere = social.HasTrait(actorSeat, 5);

        AddCoefficientRowIf(coefficientRows, 47, actorTsundere);
        bool actorTrendy = social.HasTrait(actorSeat, 7);

        AddCoefficientRowIf(coefficientRows, 49, actorTrendy);
        bool actorObedient = social.HasTrait(actorSeat, 8);

        AddCoefficientRowIf(coefficientRows, 50, actorObedient);
        bool actorPositive = social.HasTrait(actorSeat, 9);

        AddCoefficientRowIf(coefficientRows, 51, actorPositive);
        bool actorShy = social.HasTrait(actorSeat, 10);

        AddCoefficientRowIf(coefficientRows, 52, actorShy);
        bool actorMelancholy = social.HasTrait(actorSeat, 12);

        AddCoefficientRowIf(coefficientRows, 54, actorMelancholy);
        bool actorPerverted = social.HasTrait(actorSeat, 13);

        AddCoefficientRowIf(coefficientRows, 55, actorPerverted);
        bool actorSerious = social.HasTrait(actorSeat, 14);

        AddCoefficientRowIf(coefficientRows, 57, actorSerious);
        bool actorCalm = social.HasTrait(actorSeat, 15);

        AddCoefficientRowIf(coefficientRows, 58, actorCalm);
        bool actorPassive = social.HasTrait(actorSeat, 19);

        AddCoefficientRowIf(coefficientRows, 62, actorPassive);
        bool actorMeddlesome = social.HasTrait(actorSeat, 20);

        AddCoefficientRowIf(coefficientRows, 63, actorMeddlesome);
        bool actorClassPresident = social.HasTrait(actorSeat, 21);

        AddCoefficientRowIf(coefficientRows, 65, actorClassPresident);
        bool actorChatty = social.HasTrait(actorSeat, 22);

        AddCoefficientRowIf(coefficientRows, 66, actorChatty);
        bool actorAlwaysHungry = social.HasTrait(actorSeat, 23);

        AddCoefficientRowIf(coefficientRows, 67, actorAlwaysHungry);
        bool completedLunchWithoutAlwaysHungry = !social.HasTrait(actorSeat, 23) && completedGroupLunch;

        AddCoefficientRowIf(coefficientRows, 68, completedLunchWithoutAlwaysHungry);
        bool completedRestWithoutAlwaysHungry = !social.HasTrait(actorSeat, 23) && completedGroupRest;

        AddCoefficientRowIf(coefficientRows, 69, completedRestWithoutAlwaysHungry);
        bool actorRomantic = social.HasTrait(actorSeat, 24);

        AddCoefficientRowIf(coefficientRows, 71, actorRomantic);
        bool competitiveWithSuperiorPeer = false;
        if (social.HasTrait(actorSeat, 27))
        {
            int intelligence = social.AbilityGrade(actorSeat, 0);
            int strength = social.AbilityGrade(actorSeat, 1);
            competitiveWithSuperiorPeer = roster.Any(HasSuperiorGrades);

            bool HasSuperiorGrades(int seat)
            {
                return social.AbilityGrade(seat, 0) > intelligence && social.AbilityGrade(seat, 1) > strength;
            }
        }
        AddCoefficientRowIf(coefficientRows, 76, competitiveWithSuperiorPeer);
        if (social.HasTrait(actorSeat, 28))
        {
            var loves = roster.Where(
                otherSeat => social.RelationshipLevel(actorSeat, otherSeat, 0) == 0).ToArray();
            var hates = roster.Where(
                otherSeat => social.RelationshipLevel(actorSeat, otherSeat, 3) < 2).ToArray();
            bool schemingHasStrongLove = loves.Length > 0;

            AddCoefficientRowIf(coefficientRows, 78, schemingHasStrongLove);
            bool schemingLovedPeerLovesThird = loves.Any(
                lovedSeat => roster.Any(
                    thirdSeat =>
                thirdSeat != lovedSeat && social.RelationshipLevel(lovedSeat, thirdSeat, 0) < 2));

            AddCoefficientRowIf(coefficientRows, 79, schemingLovedPeerLovesThird);
            bool schemingLovedPeerIsLoved = loves.Any(
                lovedSeat => roster.Any(
                    thirdSeat =>
                thirdSeat != lovedSeat && social.RelationshipLevel(thirdSeat, lovedSeat, 0) < 2));

            AddCoefficientRowIf(coefficientRows, 80, schemingLovedPeerIsLoved);
            bool schemingHasHate = hates.Length > 0;

            AddCoefficientRowIf(coefficientRows, 81, schemingHasHate);
            bool schemingHatedPeerLovesThird = hates.Any(
                hatedSeat => roster.Any(
                    thirdSeat =>
                thirdSeat != hatedSeat && social.RelationshipLevel(hatedSeat, thirdSeat, 0) == 0));

            AddCoefficientRowIf(coefficientRows, 82, schemingHatedPeerLovesThird);
        }
        bool actorDiligent = social.HasTrait(actorSeat, 29);

        AddCoefficientRowIf(coefficientRows, 83, actorDiligent);
        bool actorSweaty = social.HasTrait(actorSeat, 32);

        AddCoefficientRowIf(coefficientRows, 88, actorSweaty);
        // 57B1E0 emits the actor's Rainbow flag at row96, independently of recipient row115.
        bool actorRainbow = social.HasTrait(actorSeat, 38);

        AddCoefficientRowIf(coefficientRows, 96, actorRainbow);
        foreach (var subject in subjects)
        {
            if (subject.Seat == actorSeat)
                continue;
            int mood = EffectiveMoodAxis(subject.Seat, social);
            if (mood is not (3 or 4))
                continue;

            int affinity = Affinity(actorSeat, subject.Seat, social);
            int firstRow = mood == 4 ? 97 : 99;
            AddCoefficientRowIf(coefficientRows, firstRow, affinity == 0);
            AddCoefficientRowIf(coefficientRows, firstRow + 1, affinity < 2);
        }
        for (int abilityKind = 0; abilityKind < PlannerPredicateAbilityCount; abilityKind++)
        {
            int abilityGrade = social.AbilityGrade(actorSeat, abilityKind);
            int highAbilityGradeRow = 106 + abilityKind * 2;
            bool hasHighAbilityGrade = abilityGrade >= PlannerPredicateHighAbilityGrade;

            AddCoefficientRowIf(coefficientRows, highAbilityGradeRow, hasHighAbilityGrade);
            int lowAbilityGradeRow = 107 + abilityKind * 2;
            bool hasLowAbilityGrade = abilityGrade < PlannerPredicateLowAbilityGrade;

            AddCoefficientRowIf(coefficientRows, lowAbilityGradeRow, hasLowAbilityGrade);
        }
        bool recentConversationContestWitness = social.HasHistoryEvent(
            actorSeat,
            13,
            null,
            2);

        AddCoefficientRowIf(coefficientRows, 112, recentConversationContestWitness);
        bool recentFightWitness = social.HasHistoryEvent(
            actorSeat,
            15,
            null,
            2);

        AddCoefficientRowIf(coefficientRows, 113, recentFightWitness);
        bool recentSlapWitness = social.HasHistoryEvent(
            actorSeat,
            16,
            null,
            2);

        AddCoefficientRowIf(coefficientRows, 114, recentSlapWitness);
        bool recentAffectionWitness = social.HasHistoryEvent(
            actorSeat,
            10,
            null,
            2) ||
            social.HasHistoryEvent(
                actorSeat,
                9,
                null,
                2) || social.HasHistoryEvent(
                    actorSeat,
                    11,
                    null,
                    2);

        AddCoefficientRowIf(coefficientRows, 115, recentAffectionWitness);
        bool recentEncounterWitness = social.HasHistoryEvent(
            actorSeat,
            7,
            null,
            2);

        AddCoefficientRowIf(coefficientRows, 116, recentEncounterWitness);
        bool acceptedGoodRumorReceived = social.HasHistoryEvent(
            actorSeat,
            59,
            1,
            null,
            -1,
            actorSeat);

        AddCoefficientRowIf(coefficientRows, 118, acceptedGoodRumorReceived);
        bool acceptedGoodRumorSent = social.HasHistoryEvent(
            actorSeat,
            59,
            1,
            null,
            actorSeat);

        AddCoefficientRowIf(coefficientRows, 119, acceptedGoodRumorSent);
        bool acceptedBadRumorReceived = social.HasHistoryEvent(
            actorSeat,
            60,
            1,
            null,
            -1,
            actorSeat);

        AddCoefficientRowIf(coefficientRows, 120, acceptedBadRumorReceived);
        bool acceptedBadRumorSent = social.HasHistoryEvent(
            actorSeat,
            60,
            1,
            null,
            actorSeat);

        AddCoefficientRowIf(coefficientRows, 121, acceptedBadRumorSent);
        bool acceptedGetAlongReceived = social.HasHistoryEvent(
            actorSeat,
            62,
            1,
            null,
            -1,
            actorSeat);

        AddCoefficientRowIf(coefficientRows, 122, acceptedGetAlongReceived);
        bool acceptedWantToGetAlongSent = social.HasHistoryEvent(
            actorSeat,
            61,
            1,
            null,
            actorSeat);

        AddCoefficientRowIf(coefficientRows, 123, acceptedWantToGetAlongSent);
        bool acceptedLoveQuestionReceived = social.HasHistoryEvent(
            actorSeat,
            63,
            1,
            null,
            -1,
            actorSeat);

        AddCoefficientRowIf(coefficientRows, 124, acceptedLoveQuestionReceived);
        bool acceptedLoveQuestionSent = social.HasHistoryEvent(
            actorSeat,
            63,
            1,
            null,
            actorSeat);

        AddCoefficientRowIf(coefficientRows, 125, acceptedLoveQuestionSent);
        int zeroBasedDay = details.CycleDay - 1;
        int week = Math.Max(zeroBasedDay, 0) / PlannerPredicateWeekLength;
        if (week is 1 or 3 or 5)
        {
            int preAssessmentWeekRow = 126 + (week - 1) / 2;

            AddCoefficientRowIf(coefficientRows, preAssessmentWeekRow, true);
        }

        for (int abilityAdviceIndex = 0; abilityAdviceIndex < PlannerPredicateAbilityCount; abilityAdviceIndex++)
        {
            int receivedAbilityAdviceRow = 135 + abilityAdviceIndex;
            int adviceAction = (int)CampusAction.EncourageStudy + abilityAdviceIndex;
            bool receivedAcceptedAbilityAdvice = social.HasDailyReceived(actorSeat, adviceAction, acceptedOnly: true);

            AddCoefficientRowIf(coefficientRows, receivedAbilityAdviceRow, receivedAcceptedAbilityAdvice);
        }
        // 57B1E0 emits four distinct outfit flags (modes 0..3).
        int outfit = schoolDay?.Outfit(actorSeat) ?? 0;
        int outfitFactorRow = 138 + Math.Clamp(outfit, 0, PlannerPredicateMaximumOutfit);

        AddCoefficientRowIf(coefficientRows, outfitFactorRow, true);
        bool eveningAfterDayGoHome = period == CampusPeriod.Evening &&
            social.History(actorSeat, 33).Any(
                goHomeEvent => goHomeEvent.Class == OrdinaryHistoryDayClass);

        AddCoefficientRowIf(coefficientRows, 143, eveningAfterDayGoHome);
        bool weekdayMorningRecentGoToClass = details.Weekday != DayOfWeek.Sunday &&
            period == CampusPeriod.BeforeClass && social.HasHistoryEvent(
                actorSeat,
                32,
                null,
                2);

        AddCoefficientRowIf(coefficientRows, 144, weekdayMorningRecentGoToClass);
        bool weekdayMorningAfterDayGoHome = details.Weekday != DayOfWeek.Sunday &&
            period == CampusPeriod.BeforeClass && social.History(actorSeat, 33).Any(
                goHomeEvent => goHomeEvent.Class == OrdinaryHistoryDayClass);

        AddCoefficientRowIf(coefficientRows, 145, weekdayMorningAfterDayGoHome);
        bool actorLowestVirtue = social.Virtue(actorSeat) == 0;

        AddCoefficientRowIf(coefficientRows, 150, actorLowestVirtue);
        bool actorLowVirtue = social.Virtue(actorSeat) == 1;

        AddCoefficientRowIf(coefficientRows, 151, actorLowVirtue);
        bool lostFightToNeutralLoveOrLikeOpponent = social.History(actorSeat, 30).Any(
            fightEvent =>
            fightEvent.Payload == 1 && fightEvent.Seats.Length > 0 && (social.RelationshipLevel(actorSeat, fightEvent.Seats[0], 0) == 2 ||
                social.RelationshipLevel(actorSeat, fightEvent.Seats[0], 1) == 2));

        AddCoefficientRowIf(coefficientRows, 157, lostFightToNeutralLoveOrLikeOpponent);
        int? clubActivityRoom = CampusSchedule.ActivityRoomId(CampusPeriod.ClubActivity, details, member);
        bool inOwnLockerOrClubRoom = actorRoom == (int)CampusRoom.MaleLockerRoom + member.Gender || actorRoom == clubActivityRoom;

        AddCoefficientRowIf(coefficientRows, 172, inOwnLockerOrClubRoom);
        bool veryRecentEncounterWitness = social.HasHistoryEvent(
            actorSeat,
            7,
            null,
            1);

        AddCoefficientRowIf(coefficientRows, 190, veryRecentEncounterWitness);
        bool recentNoticedSummons = social.HasHistoryEvent(
            actorSeat,
            56,
            null,
            1);

        AddCoefficientRowIf(coefficientRows, 193, recentNoticedSummons);
        bool matrixHasNonneutralHate = Enumerable.Range(0, GameSession.SeatCount).Any(
            matrixSeat => social.OrdinaryMatrixLevel(actorSeat, matrixSeat, 3) is not -1 and < 2);

        AddCoefficientRowIf(coefficientRows, 206, matrixHasNonneutralHate);
        bool matrixHasNoPositiveAffection = Enumerable.Range(0, GameSession.SeatCount).All(
            matrixSeat => social.OrdinaryMatrixLevel(actorSeat, matrixSeat, 0) is -1 or >= 2 && social.OrdinaryMatrixLevel(actorSeat, matrixSeat, 1) is -1 or >= 2);

        AddCoefficientRowIf(coefficientRows, 207, matrixHasNoPositiveAffection);
        bool beforeClassAlreadyVisited = period == CampusPeriod.BeforeClass && visited;

        AddCoefficientRowIf(coefficientRows, 234, beforeClassAlreadyVisited);
        bool beforeClassReadyUnvisited = period == CampusPeriod.BeforeClass && ready && !visited;

        AddCoefficientRowIf(coefficientRows, 242, beforeClassReadyUnvisited);
        bool lunchUnreadyWithoutMealInClassroom = period == CampusPeriod.Lunch && !ready && !completedGroupLunch && actorRoom == (int)CampusRoom.Classroom;

        AddCoefficientRowIf(coefficientRows, 243, lunchUnreadyWithoutMealInClassroom);
        bool beforeClubsReadyWithoutRest = period == CampusPeriod.BeforeClubs && ready && !completedGroupRest;

        AddCoefficientRowIf(coefficientRows, 244, beforeClubsReadyWithoutRest);
        bool beforeClubsUnreadyWithoutRest = period == CampusPeriod.BeforeClubs && !ready && !completedGroupRest;

        AddCoefficientRowIf(coefficientRows, 245, beforeClubsUnreadyWithoutRest);
        bool beforeClubsUnreadyInSportsRoom = period == CampusPeriod.BeforeClubs && !ready && actorRoom is (int)CampusRoom.Pool or (int)CampusRoom.AthleticField or (int)CampusRoom.Gymnasium;

        AddCoefficientRowIf(coefficientRows, 247, beforeClubsUnreadyInSportsRoom);
        bool eveningUnreadyInLowerCategoryClubRoom = period == CampusPeriod.Evening && !ready && actorRoom == clubActivityRoom &&
            (uint)member.Club < details.Clubs.Count && details.Clubs[member.Club].Category < PlannerPredicateCampusClubLimit;

        AddCoefficientRowIf(coefficientRows, 248, eveningUnreadyInLowerCategoryClubRoom);
        EmitFamilyActionFlags();

        if (CampusSocialState.IsEncounterConversation(action))
        {
            EmitEncounterActionFlags(
                coefficientRows,
                action,
                actorSeat,
                actorRoom,
                actorMoodAxis,
                details,
                subjects,
                social);
        }

        EmitOrdinarySharedActionFlags(
            coefficientRows,
            action,
            actorSeat,
            actorRoom,
            period,
            actorMoodAxis,
            details,
            subjects,
            social);
        bool actorSadMood = actorMoodAxis == 4;

        AddCoefficientRowIf(coefficientRows, 256, actorSadMood);

        return coefficientRows;

        void EmitFamilyActionFlags()
        {
            switch (action)
            {
                case (int)CampusAction.Massage:
                    EmitMassageActionPredicates();

                    return;
                case (int)CampusAction.StudyAtHome:
                    EmitHomeStudyActionPredicates();

                    return;
                case (int)CampusAction.Confess:
                    EmitConfessionActionFlags(
                        coefficientRows,
                        actorSeat,
                        roster,
                        social);

                    return;
                default:
                    return;
            }
        }

        void EmitMassageActionPredicates()
        {
            bool recentMassageAsSecondParticipant = social.HasHistoryEvent(
                actorSeat,
                57,
                null,
                2,
                -1,
                actorSeat);

            AddCoefficientRowIf(coefficientRows, 129, recentMassageAsSecondParticipant);
            bool inOwnChangingRoom = IsOwnChangingRoom(actorRoom, member.Gender);

            AddCoefficientRowIf(coefficientRows, 131, inOwnChangingRoom);
        }

        void EmitHomeStudyActionPredicates()
        {
            int virtue = social.Virtue(actorSeat);
            if (virtue is >= 2 and <= 4)
            {
                int virtueFactorRow = 150 + virtue;

                AddCoefficientRowIf(coefficientRows, virtueFactorRow, true);
            }

            bool lovesAnyone = false;
            bool moderateLove = false;
            for (int seat = 0; seat < GameSession.SeatCount; seat++)
            {
                int level = social.OrdinaryMatrixLevel(actorSeat, seat, 0);
                lovesAnyone |= level == 0;
                moderateLove |= level == 1;
                if (lovesAnyone && moderateLove)
                    break;
            }
            AddCoefficientRowIf(coefficientRows, 204, lovesAnyone);
            AddCoefficientRowIf(coefficientRows, 205, moderateLove);
            bool tsundereWithoutStrongMatrixLove = social.HasTrait(actorSeat, 5) && !lovesAnyone;

            AddCoefficientRowIf(coefficientRows, 237, tsundereWithoutStrongMatrixLove);
            bool eveningReady = period == CampusPeriod.Evening && ready;

            AddCoefficientRowIf(coefficientRows, 246, eveningReady);
        }
    }

    private void EmitRecipientFlags(SortedSet<int> coefficientRows, RecipientEvaluation evaluation, PlanningInputs inputs, int actorMoodAxis)
    {
        var ((actorSeat, _), period, details, social) = inputs;
        var (action, recipientCandidate, recipientOfTopic, coefficientColumn) = evaluation;
        if (social.AiActivity(recipientCandidate.Seat).IsLunchWithdrawn)
        {
            return;
        }

        int recipient = recipientCandidate.Seat;
        var actor = details.Roster[actorSeat];
        var member = details.Roster[recipient];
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
        for (int moodSourceFactorRow = 15; moodSourceFactorRow <= 18; moodSourceFactorRow++)
        {
            int opinionByteOffset = 0x3a + moodSourceFactorRow - 15;
            bool recipientIsRecordedMoodSource = social.HasOpinionFlag(actorSeat, recipient, opinionByteOffset);

            AddCoefficientRowIf(coefficientRows, moodSourceFactorRow, recipientIsRecordedMoodSource);
        }

        bool acceptedRecipientEncounterHistoryWithoutStrongLove = love != 0 && social.History(actorSeat, 66)
            .Any(
                encounterRequestEvent => encounterRequestEvent.Payload > 0 && encounterRequestEvent.Matches(recipient, actorSeat, -1));

        AddCoefficientRowIf(coefficientRows, 19, acceptedRecipientEncounterHistoryWithoutStrongLove);
        bool hasRecentAcceptedIgnoreRequestAboutRecipient = social.HasHistoryEvent(
            actorSeat,
            65,
            1,
            2,
            -1,
            actorSeat,
            recipient);

        AddCoefficientRowIf(coefficientRows, 20, hasRecentAcceptedIgnoreRequestAboutRecipient);
        bool recipientNotSad = recipientMoodAxis != 4;

        AddCoefficientRowIf(coefficientRows, 21, recipientNotSad);
        bool recipientNotAngry = recipientMoodAxis != 3;

        AddCoefficientRowIf(coefficientRows, 22, recipientNotAngry);
        bool differentClubs = actor.Club != member.Club;

        AddCoefficientRowIf(coefficientRows, 23, differentClubs);
        bool recipientInClassroom = recipientCandidate.Room == (int)CampusRoom.Classroom;

        AddCoefficientRowIf(coefficientRows, 25, recipientInClassroom);
        bool recentLunchWithRecipient = social.HasHistorySeat(
            actorSeat,
            37,
            2,
            recipient);

        AddCoefficientRowIf(coefficientRows, 26, recentLunchWithRecipient);
        bool recentRestWithRecipient = social.HasHistorySeat(
            actorSeat,
            38,
            2,
            recipient);

        AddCoefficientRowIf(coefficientRows, 27, recentRestWithRecipient);
        bool recentPromisedDateWithRecipient = social.HasHistorySeat(
            actorSeat,
            20,
            2,
            recipient);

        AddCoefficientRowIf(coefficientRows, 31, recentPromisedDateWithRecipient);
        int loverStatusFactorRow = lover ? 32 : 33;

        AddCoefficientRowIf(coefficientRows, loverStatusFactorRow, true);
        bool manyRecentPardonsForRecipient = social.History(actorSeat, 71)
            .Any(
                pardonEvent => pardonEvent.Class < 2 && pardonEvent.Payload > 3 && pardonEvent.Matches(recipient, -1, -1));

        AddCoefficientRowIf(coefficientRows, 51, manyRecentPardonsForRecipient);

        AddThirdPartyRows();
        bool easygoingRecentLoveTokenForRecipient = social.HasTrait(actorSeat, 0) && social.HasHistoryEvent(
            actorSeat,
            70,
            null,
            2,
            recipient);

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
        bool pervertedArousedRecipientWithActorOrientationMatch = social.HasTrait(actorSeat, 13) && recipientMoodAxis == 6 &&
            RecipientOrientation() >= 0;

        AddCoefficientRowIf(coefficientRows, 73, pervertedArousedRecipientWithActorOrientationMatch);
        bool seriousRecipientHasNoOutingAbsenceHistory = social.HasTrait(actorSeat, 14) && !social.History(recipient, 45).Any();

        AddCoefficientRowIf(coefficientRows, 74, seriousRecipientHasNoOutingAbsenceHistory);
        bool calmWithSeriousOrNormalRecipient = social.HasTrait(actorSeat, 15) && recipientMoodAxis is 7 or 8;

        AddCoefficientRowIf(coefficientRows, 75, calmWithSeriousOrNormalRecipient);

        bool actorPassive = social.HasTrait(actorSeat, 19);

        AddCoefficientRowIf(coefficientRows, 79, actorPassive);
        bool recipientReceivedAdviceToday = Enumerable.Range((int)CampusAction.EncourageStudy, PlannerPredicateAdviceCount).Any(
            adviceAction => social.HasDailyReceived(recipient, adviceAction));

        AddCoefficientRowIf(coefficientRows, 83, recipientReceivedAdviceToday);

        bool alwaysHungryRecipientWithoutLunch = social.HasTrait(actorSeat, 23) &&
            period == CampusPeriod.Lunch && !social.HasGroupCompletion(recipient, (int)CampusAction.GroupHaveLunch);

        AddCoefficientRowIf(coefficientRows, 86, alwaysHungryRecipientWithoutLunch);
        bool alwaysHungryRecipientWithoutRest = social.HasTrait(actorSeat, 23) &&
            !social.HasGroupCompletion(recipient, (int)CampusAction.GroupTakeRest);

        AddCoefficientRowIf(coefficientRows, 87, alwaysHungryRecipientWithoutRest);
        bool romanticRecipientHasNoLover = social.HasTrait(actorSeat, 24) && !details.Roster.Keys.Any(
            possibleLoverSeat => social.HasLover(recipient, possibleLoverSeat));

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

            if (actor.Gender == 1 && member.Gender == 1 &&
                OrientationPair(actorSeat, true, social) >= 0)
            {
                int partnerCount = StrongLoveCount(recipient);
                bool schemingRecipientHasMostOutgoingStrongLove = details.Roster.Keys.All(
                    comparisonSeat => StrongLoveCount(comparisonSeat) <= partnerCount);

                AddCoefficientRowIf(coefficientRows, 104, schemingRecipientHasMostOutgoingStrongLove);
            }
        }
        bool diligentRecipientSuperiorInBothAbilities = social.HasTrait(actorSeat, 29) &&
            social.AbilityGrade(actorSeat, 0) < social.AbilityGrade(recipient, 0) && social.AbilityGrade(actorSeat, 1) < social.AbilityGrade(recipient, 1);

        AddCoefficientRowIf(coefficientRows, 105, diligentRecipientSuperiorInBothAbilities);
        bool schemingSameClubRecipientSuperiorClubGrade = social.HasTrait(actorSeat, 28) && actor.Club == member.Club &&
            social.AbilityGrade(actorSeat, 2) < social.AbilityGrade(recipient, 2);

        AddCoefficientRowIf(coefficientRows, 106, schemingSameClubRecipientSuperiorClubGrade);
        bool masochistActorSchemingRecipient = social.HasTrait(actorSeat, 31) && social.HasTrait(recipient, 28);

        AddCoefficientRowIf(coefficientRows, 109, masochistActorSchemingRecipient);
        bool recipientRainbow = social.HasTrait(recipient, 38);

        AddCoefficientRowIf(coefficientRows, 115, recipientRainbow);
        int playerSeat = details.PlayerSeat;
        if (Factor(_targetFactors, 116, coefficientColumn) != 1 && actor.Gender == 0 &&
            details.Roster.TryGetValue(playerSeat, out var player) && player.Gender == 0 &&
            RecipientOrientation() >= 0 &&
            (social.HasTrait(actorSeat, 4) || social.HasTrait(actorSeat, 27) || social.HasTrait(actorSeat, 28)))
        {
            var mostNoted = social.History(playerSeat, 1)
                .Where(
                    contactEvent => contactEvent.Payload > 2 && contactEvent.Seats.Length > 0)
                .MaxBy(
                    contactEvent => contactEvent.Payload);
            bool recipientIsPlayersMostFrequentContact = mostNoted?.Seats[0] == recipient;

            AddCoefficientRowIf(coefficientRows, 116, recipientIsPlayersMostFrequentContact);
        }
        bool teacherRecipientHasStatusFlagForOther = actorSeat == GameSession.TeacherSeat &&
            Enumerable.Range(0, GameSession.SeatCount).Any(
                flaggedSeat => flaggedSeat != actorSeat && social.HasStatusSeatFlag(recipient, flaggedSeat));

        AddCoefficientRowIf(coefficientRows, 121, teacherRecipientHasStatusFlagForOther);
        bool teacherRecipientHadAcceptedFightToday = actorSeat == GameSession.TeacherSeat &&
            (social.HasDailyAcceptedSent(recipient, (int)CampusAction.Fight) || social.HasDailyReceived(recipient, (int)CampusAction.Fight, acceptedOnly: true));

        AddCoefficientRowIf(coefficientRows, 122, teacherRecipientHadAcceptedFightToday);
        bool sameClub = actor.Club == member.Club;

        AddCoefficientRowIf(coefficientRows, 124, sameClub);
        bool needsAdvice = social.HasHistoryEvent(
            recipient,
            30,
            null,
            2) ||
            social.HasHistoryEvent(
                recipient,
                23,
                null,
                2) || social.HasHistoryEvent(
                    recipient,
                    25,
                    null,
                    2);
        bool recipientMatrixHasHateLevelBelowNeutral = Enumerable.Range(0, GameSession.SeatCount).Any(
            matrixSeat => social.OrdinaryMatrixLevel(recipient, matrixSeat, 3) < 2);

        AddCoefficientRowIf(coefficientRows, 148, recipientMatrixHasHateLevelBelowNeutral);
        bool recipientHasNoRecentContestOrFightResult = !new[]
            {
                30,
                23,
                25
            }.Any(
                historyType => social.HasHistoryEvent(
                    recipient,
                    historyType,
                    null,
                    2));

        AddCoefficientRowIf(coefficientRows, 149, recipientHasNoRecentContestOrFightResult);
        bool recipientWithoutStatusFlagsOrAcceptedAffection = !Enumerable.Range(0, GameSession.SeatCount).Any(
            flaggedSeat => social.HasStatusSeatFlag(recipient, flaggedSeat)) &&
            !Enumerable.Range((int)CampusAction.Hug, PlannerPredicateAbilityCount).Any(
                affectionAction => social.HasDailyAcceptedSent(recipient, affectionAction));

        AddCoefficientRowIf(coefficientRows, 150, recipientWithoutStatusFlagsOrAcceptedAffection);
        AddCoefficientRowIf(coefficientRows, 151, needsAdvice);
        AddCoefficientRowIf(coefficientRows, 152, needsAdvice);
        bool receivedGetAlongAboutRecipient = social.HasHistoryEvent(
            actorSeat,
            62,
            null,
            null,
            -1,
            actorSeat,
            recipient);

        AddCoefficientRowIf(coefficientRows, 159, receivedGetAlongAboutRecipient);
        for (int abilityKind = 0; abilityKind < PlannerPredicateAbilityCount; abilityKind++)
        {
            bool lower = social.AbilityGrade(recipient, abilityKind) < social.AbilityGrade(actorSeat, abilityKind);
            int teacherLowerGradeRow = 117 + abilityKind;
            bool teacherRecipientHasLowerApplicableGrade = lower && actorSeat == GameSession.TeacherSeat && (abilityKind != 2 || actor.Club == member.Club);

            AddCoefficientRowIf(coefficientRows, teacherLowerGradeRow, teacherRecipientHasLowerApplicableGrade);
            int lowerRecipientGradeRow = 143 + abilityKind * 2;

            AddCoefficientRowIf(coefficientRows, lowerRecipientGradeRow, lower);
        }
        for (int abilityKind = 0; abilityKind < PlannerPredicateAbilityCount; abilityKind++)
        {
            int adviceFromRecipientRow = 172 + abilityKind;
            int adviceAction = (int)CampusAction.EncourageStudy + abilityKind;
            bool receivedAbilityAdviceFromRecipient = social.HasDailyReceived(actorSeat, adviceAction, recipient);

            AddCoefficientRowIf(coefficientRows, adviceFromRecipientRow, receivedAbilityAdviceFromRecipient);
            int sharedTrainingHistoryRow = 175 + abilityKind;
            int trainingHistoryType = 34 + abilityKind;
            bool sharedTrainingAtDayClass = HistoryClassThree(trainingHistoryType);

            AddCoefficientRowIf(coefficientRows, sharedTrainingHistoryRow, sharedTrainingAtDayClass);
            int recipientGradeNotLowerRow = 178 + abilityKind;
            bool recipientGradeNotLower = social.AbilityGrade(actorSeat, abilityKind) <= social.AbilityGrade(recipient, abilityKind);

            AddCoefficientRowIf(coefficientRows, recipientGradeNotLowerRow, recipientGradeNotLower);
        }
        bool sameClubForActivity = actor.Club == member.Club;

        AddCoefficientRowIf(coefficientRows, 185, sameClubForActivity);
        for (int activityHistoryIndex = 0; activityHistoryIndex < PlannerPredicateAbilityCount; activityHistoryIndex++)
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
        bool sameClubMatchingOutfits = schoolDay is not null && actor.Club == member.Club &&
            schoolDay.Outfit(actorSeat) == recipientOutfit;

        AddCoefficientRowIf(coefficientRows, 198, sameClubMatchingOutfits);
        bool recentBestActivityWithRecipient = social.HasHistorySeat(
            actorSeat,
            18,
            2,
            recipient);

        AddCoefficientRowIf(coefficientRows, 199, recentBestActivityWithRecipient);
        bool hasRecentUnresolvedContestWithRecipientInOwnerSlot = social.HasHistoryEvent(
            actorSeat,
            23,
            -1,
            2,
            -1,
            recipient) ||
            social.HasHistoryEvent(
                actorSeat,
                25,
                -1,
                2,
                -1,
                recipient);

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
        {
            EmitEncounterRecipientFlags(coefficientRows, evaluation, inputs, affection);
        }

        int refusals = social.RecentRefusals(actorSeat, recipient, action);
        int attemptWeightCount = social.RecentAttempts(actorSeat, recipient, action);
        bool hasRecentRefusal = refusals > 0;

        AddCoefficientRowIf(coefficientRows, 292, hasRecentRefusal);
        bool tsundereMoreHateThanLoveTokens = social.HasTrait(actorSeat, 5) &&
            social.RelationshipCount(actorSeat, recipient, 0) < social.RelationshipCount(actorSeat, recipient, 3);

        AddCoefficientRowIf(coefficientRows, 300, tsundereMoreHateThanLoveTokens);
        bool recipientReadyBeforeClassWithoutVisit = period == CampusPeriod.BeforeClass &&
            UniformReady(recipient, period, details) && !HasVisitedClassroom(recipient, recipientCandidate.Room);

        AddCoefficientRowIf(coefficientRows, 304, recipientReadyBeforeClassWithoutVisit);
        bool hasRepeatedPardonsOrUnresolvedContestsOverRecipient = social.History(actorSeat, 71).Any(
            pardonEvent =>
            pardonEvent.Class < 2 && pardonEvent.Payload > 2 && pardonEvent.Matches(recipient, -1, -1)) ||
            HasRepeatedUnresolvedContestsOverRecipient();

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
        bool recipientHasManyPartnersOpinionFromAnyone = details.Roster.Keys.Any(
            opinionOwnerSeat => social.HasOpinionFlag(opinionOwnerSeat, recipient, 0x3e));

        AddCoefficientRowIf(coefficientRows, 345, recipientHasManyPartnersOpinionFromAnyone);
        bool recentIgnoredContactWithRecipient = social.HasHistorySeat(
            actorSeat,
            80,
            1,
            recipient);

        AddCoefficientRowIf(coefficientRows, 349, recentIgnoredContactWithRecipient);
        bool recipientRecentlyRecordedRepeatedRefusal = social.HasHistorySeat(
            recipient,
            69,
            1,
            actorSeat);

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
            var encounterContestHistory = social.History(actorSeat, encounterContestCompetitorHistoryType);
            var conversationContestHistory = social.History(actorSeat, conversationContestCompetitorHistoryType);

            return encounterContestHistory.Concat(conversationContestHistory).Count(
                contestResultEvent => contestResultEvent.Class < 2 && contestResultEvent.Payload == -1 && contestResultEvent.Matches(recipient, -1, -1)) > PlannerPredicateRepeatCount;
        }

        bool HistoryClassThree(int historyType)
        {
            return social.History(actorSeat, historyType)
            .Any(
                historyEvent => historyEvent.Class == OrdinaryHistoryDayClass && OrdinaryHistoryIncludesSeat(historyEvent, recipient));
        }

        int StrongLoveCount(int ownerSeat)
        {
            return details.Roster.Keys.Count(
                otherSeat => otherSeat != ownerSeat &&
            social.RelationshipLevel(ownerSeat, otherSeat, 0) == 0);
        }
    }

    private static bool IsOwnChangingRoom(int room, int gender)
    {
        return room == (int)CampusRoom.MaleLockerRoom + gender || room == (int)CampusRoom.MaleShower + gender;
    }

    private static CampusLoveRanks LoveRanks(
        int ownerSeat,
        int recipient,
        CampusSocialState social)
    {
        int maximumLoveCount = -1;
        int previousRecordLoveCount = -1;
        for (int otherSeat = 0; otherSeat < GameSession.SeatCount; otherSeat++)
        {
            int? savedCount = social.OrdinaryLoveCount(ownerSeat, otherSeat);
            if (otherSeat == ownerSeat || savedCount is not { } loveCount || loveCount <= maximumLoveCount)
            {
                continue;
            }

            previousRecordLoveCount = maximumLoveCount;
            maximumLoveCount = loveCount;
        }
        int recipientLoveCount = social.RelationshipCount(ownerSeat, recipient, 0);

        bool matchesMaximumLoveCount = recipientLoveCount == maximumLoveCount;
        bool matchesPreviousLoveRecord = recipientLoveCount == previousRecordLoveCount;

        return new(matchesMaximumLoveCount, matchesPreviousLoveRecord);
    }

    private bool UniformReady(int actorSeat, CampusPeriod period, ClassData details)
    {
        return schoolDay?.Ready(actorSeat) ?? (
        actorSeat == GameSession.TeacherSeat || details.Weekday == DayOfWeek.Sunday || period == CampusPeriod.Evening ||
        period == CampusPeriod.BeforeClass && (details.Weekday != DayOfWeek.Saturday || details.CycleDay != PlannerPredicateUniformExceptionDay));
    }
}
