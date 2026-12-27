using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.AI;

internal sealed partial class NpcPlanner
{
    private const int PlannerPredicateMinimumGroupPeers = 3;
    private const int PlannerPredicateHighAbilityGrade = 6;
    private const int PlannerPredicateLowAbilityGrade = 3;
    private const int PlannerPredicateWeekLength = 7;
    private const int PlannerPredicateMaximumOutfit = 3;
    private const int PlannerPredicateCampusClubLimit = 5;

    private CoefficientRows ActionCoefficientRows(int action, TargetedAttempt attempt, PlanningInputs inputs, bool hasEligibleTriad)
    {
        ((int actorSeat, int actorRoom), CampusPeriod period, ClassData details, CampusSocialState social) = inputs;
        (_, IReadOnlyList<NpcCandidate> subjects, int actorMoodAxis) = attempt;
        var coefficientRows = new CoefficientRows();
        int currentOutfit = schoolDay?.Outfit(actorSeat) ?? (int)WardrobeSlot.Uniform;
        ClothingPreviewState clothing = schoolDay?.ClothingState(actorSeat) ?? ClothingPreviewState.Dressed;
        bool notWearingDressedSkirt = !((_eligibility?.ActorHasSkirt ?? CharacterAppearanceState.HasSkirt(details.Roster[actorSeat], currentOutfit)) && clothing == ClothingPreviewState.Dressed);
        AddCoefficientRowIf(coefficientRows, 24, notWearingDressedSkirt);
        AddCoefficientRowIf(coefficientRows, 39, !hasEligibleTriad);
        _ = _columns[action].ActionFactorColumn;
        coefficientRows.Add(0);
        RosterMember member = details.Roster[actorSeat];
        int[] roster = attempt.Roster ??= details.Roster.Keys.Where(otherSeat => otherSeat != actorSeat).ToArray();
        bool ready = UniformReady(actorSeat, period, details);
        bool visited = HasVisitedClassroom(actorSeat, actorRoom);
        bool completedGroupLunch = social.HasGroupCompletion(actorSeat, (int)CampusAction.GroupHaveLunch);
        bool completedGroupRest = social.HasGroupCompletion(actorSeat, (int)CampusAction.GroupTakeRest);
        bool notBeforeClass = period != CampusPeriod.BeforeClass;

        AddCoefficientRowIf(coefficientRows, 5, notBeforeClass);
        bool tooFewRoomPeers = attempt.RoomPeers < PlannerPredicateMinimumGroupPeers;

        AddCoefficientRowIf(coefficientRows, 6, tooFewRoomPeers);
        bool actorIsTeacher = actorSeat == GameSession.TeacherSeat;

        AddCoefficientRowIf(coefficientRows, 8, actorIsTeacher);
        bool noClubPeers = roster.All(otherSeat => details.Roster[otherSeat].Club != member.Club);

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
        var competitiveWithSuperiorPeer = false;

        if (social.HasTrait(actorSeat, 27))
        {
            int intelligence = social.AbilityGrade(actorSeat, 0);
            int strength = social.AbilityGrade(actorSeat, 1);
            competitiveWithSuperiorPeer = roster.Any(HasSuperiorGrades);

            bool HasSuperiorGrades(int seat) => social.AbilityGrade(seat, 0) > intelligence && social.AbilityGrade(seat, 1) > strength;
        }

        AddCoefficientRowIf(coefficientRows, 76, competitiveWithSuperiorPeer);

        if (social.HasTrait(actorSeat, 28))
        {
            int[] loves = roster.Where(otherSeat => social.RelationshipLevel(actorSeat, otherSeat, 0) == 0).ToArray();
            int[] hates = roster.Where(otherSeat => social.RelationshipLevel(actorSeat, otherSeat, 3) < 2).ToArray();
            bool schemingHasStrongLove = loves.Length > 0;

            AddCoefficientRowIf(coefficientRows, 78, schemingHasStrongLove);
            bool schemingLovedPeerLovesThird = loves.Any(lovedSeat => roster.Any(thirdSeat => thirdSeat != lovedSeat && social.RelationshipLevel(lovedSeat, thirdSeat, 0) < 2));

            AddCoefficientRowIf(coefficientRows, 79, schemingLovedPeerLovesThird);
            bool schemingLovedPeerIsLoved = loves.Any(lovedSeat => roster.Any(thirdSeat => thirdSeat != lovedSeat && social.RelationshipLevel(thirdSeat, lovedSeat, 0) < 2));

            AddCoefficientRowIf(coefficientRows, 80, schemingLovedPeerIsLoved);
            bool schemingHasHate = hates.Length > 0;

            AddCoefficientRowIf(coefficientRows, 81, schemingHasHate);
            bool schemingHatedPeerLovesThird = hates.Any(hatedSeat => roster.Any(thirdSeat => thirdSeat != hatedSeat && social.RelationshipLevel(hatedSeat, thirdSeat, 0) == 0));

            AddCoefficientRowIf(coefficientRows, 82, schemingHatedPeerLovesThird);
        }

        bool actorDiligent = social.HasTrait(actorSeat, 29);

        AddCoefficientRowIf(coefficientRows, 83, actorDiligent);
        bool actorSweaty = social.HasTrait(actorSeat, 32);

        AddCoefficientRowIf(coefficientRows, 88, actorSweaty);
        // 57B1E0 emits the actor's Rainbow flag at row96, independently of recipient row115.
        bool actorRainbow = social.HasTrait(actorSeat, 38);

        AddCoefficientRowIf(coefficientRows, 96, actorRainbow);

        foreach (NpcCandidate subject in subjects)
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

        for (var abilityKind = 0; abilityKind < PlannerPredicateAbilityCount; abilityKind++)
        {
            int abilityGrade = social.AbilityGrade(actorSeat, abilityKind);
            int highAbilityGradeRow = 106 + abilityKind * 2;
            bool hasHighAbilityGrade = abilityGrade >= PlannerPredicateHighAbilityGrade;

            AddCoefficientRowIf(coefficientRows, highAbilityGradeRow, hasHighAbilityGrade);
            int lowAbilityGradeRow = 107 + abilityKind * 2;
            bool hasLowAbilityGrade = abilityGrade < PlannerPredicateLowAbilityGrade;

            AddCoefficientRowIf(coefficientRows, lowAbilityGradeRow, hasLowAbilityGrade);
        }

        bool recentConversationContestWitness = social.HasHistoryEvent(actorSeat, 13, null, 2);

        AddCoefficientRowIf(coefficientRows, 112, recentConversationContestWitness);
        bool recentFightWitness = social.HasHistoryEvent(actorSeat, 15, null, 2);

        AddCoefficientRowIf(coefficientRows, 113, recentFightWitness);
        bool recentSlapWitness = social.HasHistoryEvent(actorSeat, 16, null, 2);

        AddCoefficientRowIf(coefficientRows, 114, recentSlapWitness);
        bool recentAffectionWitness = social.HasHistoryEvent(actorSeat, 10, null, 2) || social.HasHistoryEvent(actorSeat, 9, null, 2) || social.HasHistoryEvent(actorSeat, 11, null, 2);

        AddCoefficientRowIf(coefficientRows, 115, recentAffectionWitness);
        bool recentEncounterWitness = social.HasHistoryEvent(actorSeat, 7, null, 2);

        AddCoefficientRowIf(coefficientRows, 116, recentEncounterWitness);
        bool acceptedGoodRumorReceived = social.HasHistoryEvent(actorSeat, 59, 1, null, -1, actorSeat);

        AddCoefficientRowIf(coefficientRows, 118, acceptedGoodRumorReceived);
        bool acceptedGoodRumorSent = social.HasHistoryEvent(actorSeat, 59, 1, null, actorSeat);

        AddCoefficientRowIf(coefficientRows, 119, acceptedGoodRumorSent);
        bool acceptedBadRumorReceived = social.HasHistoryEvent(actorSeat, 60, 1, null, -1, actorSeat);

        AddCoefficientRowIf(coefficientRows, 120, acceptedBadRumorReceived);
        bool acceptedBadRumorSent = social.HasHistoryEvent(actorSeat, 60, 1, null, actorSeat);

        AddCoefficientRowIf(coefficientRows, 121, acceptedBadRumorSent);
        bool acceptedGetAlongReceived = social.HasHistoryEvent(actorSeat, 62, 1, null, -1, actorSeat);

        AddCoefficientRowIf(coefficientRows, 122, acceptedGetAlongReceived);
        bool acceptedWantToGetAlongSent = social.HasHistoryEvent(actorSeat, 61, 1, null, actorSeat);

        AddCoefficientRowIf(coefficientRows, 123, acceptedWantToGetAlongSent);
        bool acceptedLoveQuestionReceived = social.HasHistoryEvent(actorSeat, 63, 1, null, -1, actorSeat);

        AddCoefficientRowIf(coefficientRows, 124, acceptedLoveQuestionReceived);
        bool acceptedLoveQuestionSent = social.HasHistoryEvent(actorSeat, 63, 1, null, actorSeat);

        AddCoefficientRowIf(coefficientRows, 125, acceptedLoveQuestionSent);
        int zeroBasedDay = details.CycleDay - 1;
        int week = Math.Max(zeroBasedDay, 0) / PlannerPredicateWeekLength;

        if (week is 1 or 3 or 5)
        {
            int preAssessmentWeekRow = 126 + (week - 1) / 2;

            AddCoefficientRowIf(coefficientRows, preAssessmentWeekRow, true);
        }

        for (var abilityAdviceIndex = 0; abilityAdviceIndex < PlannerPredicateAbilityCount; abilityAdviceIndex++)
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
        bool eveningAfterDayGoHome = period == CampusPeriod.Evening && social.History(actorSeat, 33).Any(goHomeEvent => goHomeEvent.Class == OrdinaryHistoryDayClass);

        AddCoefficientRowIf(coefficientRows, 143, eveningAfterDayGoHome);
        bool weekdayMorningRecentGoToClass = details.Weekday != DayOfWeek.Sunday && period == CampusPeriod.BeforeClass && social.HasHistoryEvent(actorSeat, 32, null, 2);

        AddCoefficientRowIf(coefficientRows, 144, weekdayMorningRecentGoToClass);
        bool weekdayMorningAfterDayGoHome = details.Weekday != DayOfWeek.Sunday && period == CampusPeriod.BeforeClass && social.History(actorSeat, 33).Any(goHomeEvent => goHomeEvent.Class == OrdinaryHistoryDayClass);

        AddCoefficientRowIf(coefficientRows, 145, weekdayMorningAfterDayGoHome);
        bool actorLowestVirtue = social.Virtue(actorSeat) == 0;

        AddCoefficientRowIf(coefficientRows, 150, actorLowestVirtue);
        bool actorLowVirtue = social.Virtue(actorSeat) == 1;

        AddCoefficientRowIf(coefficientRows, 151, actorLowVirtue);
        bool lostFightToNeutralLoveOrLikeOpponent = social.History(actorSeat, 30).Any(fightEvent => fightEvent.Payload == 1 && fightEvent.Seats.Length > 0 && (social.RelationshipLevel(actorSeat, fightEvent.Seats[0], 0) == 2 || social.RelationshipLevel(actorSeat, fightEvent.Seats[0], 1) == 2));

        AddCoefficientRowIf(coefficientRows, 157, lostFightToNeutralLoveOrLikeOpponent);
        int? clubActivityRoom = CampusSchedule.ActivityRoomId(CampusPeriod.ClubActivity, details, member);
        bool inOwnLockerOrClubRoom = actorRoom == (int)CampusRoom.MaleLockerRoom + member.Gender || actorRoom == clubActivityRoom;

        AddCoefficientRowIf(coefficientRows, 172, inOwnLockerOrClubRoom);
        bool veryRecentEncounterWitness = social.HasHistoryEvent(actorSeat, 7, null, 1);

        AddCoefficientRowIf(coefficientRows, 190, veryRecentEncounterWitness);
        bool recentNoticedSummons = social.HasHistoryEvent(actorSeat, 56, null, 1);

        AddCoefficientRowIf(coefficientRows, 193, recentNoticedSummons);
        bool matrixHasNonneutralHate = Enumerable.Range(0, GameSession.SeatCount).Any(matrixSeat => social.OrdinaryMatrixLevel(actorSeat, matrixSeat, 3) is not -1 and < 2);

        AddCoefficientRowIf(coefficientRows, 206, matrixHasNonneutralHate);
        bool matrixHasNoPositiveAffection = Enumerable.Range(0, GameSession.SeatCount).All(matrixSeat => social.OrdinaryMatrixLevel(actorSeat, matrixSeat, 0) is -1 or >= 2 && social.OrdinaryMatrixLevel(actorSeat, matrixSeat, 1) is -1 or >= 2);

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
        bool eveningUnreadyInLowerCategoryClubRoom = period == CampusPeriod.Evening && !ready && actorRoom == clubActivityRoom && (uint)member.Club < details.Clubs.Count && details.Clubs[member.Club].Category < PlannerPredicateCampusClubLimit;

        AddCoefficientRowIf(coefficientRows, 248, eveningUnreadyInLowerCategoryClubRoom);
        EmitFamilyActionFlags();

        if (CampusSocialState.IsEncounterConversation(action))
            EmitEncounterActionFlags(coefficientRows, action, attempt, inputs);

        if (attempt.HistoryRows is null)
        {
            attempt.HistoryRows = new CoefficientRows();
            EmitOrdinaryActionHistoryFlags(attempt.HistoryRows, actorSeat, actorRoom, period, details, social);
        }

        coefficientRows.Merge(attempt.HistoryRows);
        EmitOrdinarySharedActionFlags(coefficientRows, action, actorSeat, actorRoom, period, actorMoodAxis, details, subjects, social);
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
                    EmitConfessionActionFlags(coefficientRows, actorSeat, roster, social);

                    return;
                default:
                    return;
            }
        }

        void EmitMassageActionPredicates()
        {
            bool recentMassageAsSecondParticipant = social.HasHistoryEvent(actorSeat, 57, null, 2, -1, actorSeat);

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

            var lovesAnyone = false;
            var moderateLove = false;

            for (var seat = 0; seat < GameSession.SeatCount; seat++)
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
}