using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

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

    private float GroupWeight(
        int group,
        int actorSeat,
        int actorRoom,
        CampusPeriod period,
        int actorMoodAxis,
        int sociability,
        ClassData details,
        NpcCandidate[] targets,
        CampusSocialState social)
    {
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
                global::System.Collections.Generic.SortedSet<int> groupCoefficientRows = coefficientRows;
                int traitFactorRow = 21 + traitIndex;
                groupCoefficientRows.Add(traitFactorRow);
            }
        }

        var related = details.Roster.Keys.Where(
            otherSeat => otherSeat != actorSeat);
        if (related.Any(
            otherSeat => social.HasLover(actorSeat, otherSeat)))
        {
            coefficientRows.Add(62);
        }

        if (related.Any(
            otherSeat => social.RelationshipLevel(actorSeat, otherSeat, 0) == 0))
        {
            coefficientRows.Add(63);
        }

        if (related.Any(
            otherSeat => social.RelationshipLevel(actorSeat, otherSeat, 0) == 1))
        {
            coefficientRows.Add(64);
        }

        if (related.Any(
            otherSeat => social.RelationshipLevel(actorSeat, otherSeat, 3) != 2))
        {
            coefficientRows.Add(65);
        }

        bool hasReservationInCurrentRoom = social.HasNpcRoomReservation(actorSeat, actorRoom);

        AddCoefficientRowIf(coefficientRows, 60, hasReservationInCurrentRoom);
        if (actorRoom == (int)CampusRoom.Station && details.Weekday == DayOfWeek.Sunday &&
            period is >= CampusPeriod.BeforeClass and <= CampusPeriod.BeforeClubs &&
            related.Any(
                otherSeat => social.HasDatePromise(actorSeat, otherSeat)))
        {
            coefficientRows.Add(61);
        }

        for (int adviceIndex = 0; adviceIndex < PlannerPredicateAdviceCount; adviceIndex++)
        {
            int coefficientRow = 66 + adviceIndex;
            global::AAReborn.Gameplay.Class.Social.CampusSocialState socialState = social;
            int adviceRecipientSeat = actorSeat;
            int adviceAction = (int)CampusAction.EncourageStudy + adviceIndex;
            bool coefficientApplies = socialState.HasDailyAcceptedReceived(adviceRecipientSeat, adviceAction);

            AddCoefficientRowIf(coefficientRows, coefficientRow, coefficientApplies);
        }

        if (actorSeat == GameSession.TeacherSeat)
        {
            coefficientRows.Add(71);
        }

        return CoefficientProduct(_groupFactors, group, coefficientRows);
    }

    private void EmitActionFlags(
        SortedSet<int> coefficientRows,
        int action,
        int actorSeat,
        int actorRoom,
        CampusPeriod period,
        int actorMoodAxis,
        ClassData details,
        NpcCandidate[] targets,
        IReadOnlyList<NpcCandidate> subjects,
        CampusSocialState social)
    {
        int currentOutfit = schoolDay?.Outfit(actorSeat) ?? (int)WardrobeSlot.Uniform;
        var clothing = schoolDay?.ClothingState(actorSeat) ?? ClothingPreviewState.Dressed;
        bool notWearingDressedSkirt = !((_eligibility?.ActorHasSkirt ?? CharacterAppearanceState.HasSkirt(details.Roster[actorSeat], currentOutfit)) && clothing == ClothingPreviewState.Dressed);
        AddCoefficientRowIf(coefficientRows, 24, notWearingDressedSkirt);
        bool noEligibleTriad = !social.OrdinaryHasEligibleTriad(actorSeat, details.CycleDay);
        AddCoefficientRowIf(coefficientRows, 39, noEligibleTriad);
        int coefficientColumn = _columns[action].ActionFactorColumn;
        coefficientRows.Add(0);
        var member = details.Roster[actorSeat];
        var roster = details.Roster.Keys.Where(
            otherSeat => otherSeat != actorSeat).ToArray();
        bool groupAction = CampusGroupRules.Supports(action);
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
        bool competitiveWithSuperiorPeer = social.HasTrait(actorSeat, 27) && roster.Any(
            otherSeat =>
            social.AbilityGrade(otherSeat, 0) > social.AbilityGrade(actorSeat, 0) && social.AbilityGrade(otherSeat, 1) > social.AbilityGrade(actorSeat, 1));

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
        for (int positive = 0; positive < 2; positive++)
        {
            int subjectMoodAxis = positive == 0 ? 4 : 3;
            int firstRow = positive == 0 ? 97 : 99;
            bool strongAffectionSubjectHasMood = subjects.Any(
                subjectCandidate => subjectCandidate.Seat != actorSeat && EffectiveMoodAxis(subjectCandidate.Seat, social) == subjectMoodAxis && Affinity(actorSeat, subjectCandidate.Seat, social) == 0);

            AddCoefficientRowIf(coefficientRows, firstRow, strongAffectionSubjectHasMood);
            int positiveAffectionMoodRow = firstRow + 1;
            bool positiveAffectionSubjectHasMood = subjects.Any(
                subjectCandidate => subjectCandidate.Seat != actorSeat && EffectiveMoodAxis(subjectCandidate.Seat, social) == subjectMoodAxis && Affinity(actorSeat, subjectCandidate.Seat, social) < 2);

            AddCoefficientRowIf(coefficientRows, positiveAffectionMoodRow, positiveAffectionSubjectHasMood);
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
            global::AAReborn.Gameplay.Class.Social.CampusSocialState socialState = social;
            int adviceRecipientSeat = actorSeat;
            int adviceAction = (int)CampusAction.EncourageStudy + abilityAdviceIndex;
            bool receivedAcceptedAbilityAdvice = socialState.HasDailyReceived(adviceRecipientSeat, adviceAction, acceptedOnly: true);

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
                coefficientColumn,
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
            coefficientColumn,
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

        return;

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
                        coefficientColumn,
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

            bool lovesAnyone = Enumerable.Range(0, GameSession.SeatCount).Any(
                matrixSeat => social.OrdinaryMatrixLevel(actorSeat, matrixSeat, 0) == 0);
            AddCoefficientRowIf(coefficientRows, 204, lovesAnyone);
            bool matrixHasModerateLove = Enumerable.Range(0, GameSession.SeatCount).Any(
                matrixSeat => social.OrdinaryMatrixLevel(actorSeat, matrixSeat, 0) == 1);

            AddCoefficientRowIf(coefficientRows, 205, matrixHasModerateLove);
            bool tsundereWithoutStrongMatrixLove = social.HasTrait(actorSeat, 5) && !lovesAnyone;

            AddCoefficientRowIf(coefficientRows, 237, tsundereWithoutStrongMatrixLove);
            bool eveningReady = period == CampusPeriod.Evening && ready;

            AddCoefficientRowIf(coefficientRows, 246, eveningReady);
        }
    }

    private void EmitRecipientFlags(
        SortedSet<int> coefficientRows,
        int action,
        int coefficientColumn,
        int actorSeat,
        NpcCandidate recipientCandidate,
        int? recipientOfTopic,
        CampusPeriod period,
        int actorMoodAxis,
        ClassData details,
        CampusSocialState social)
    {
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
        EmitOrdinarySharedRecipientFlags(
            coefficientRows,
            coefficientColumn,
            action,
            actorSeat,
            recipientCandidate,
            recipientOfTopic,
            period,
            details,
            social);
        bool actorHasGrievanceAgainstRecipient = social.HasOpinionFlag(actorSeat, recipient, 6);

        AddCoefficientRowIf(coefficientRows, 13, actorHasGrievanceAgainstRecipient);
        for (int moodSourceFactorRow = 15; moodSourceFactorRow <= 18; moodSourceFactorRow++)
        {
            global::AAReborn.Gameplay.Class.Social.CampusSocialState socialState = social;
            int opinionOwnerSeat = actorSeat;
            int opinionTargetSeat = recipient;
            int opinionByteOffset = 0x3a + moodSourceFactorRow - 15;
            bool recipientIsRecordedMoodSource = socialState.HasOpinionFlag(opinionOwnerSeat, opinionTargetSeat, opinionByteOffset);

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
        bool lover = social.HasLover(actorSeat, recipient);
        int loverStatusFactorRow = lover ? 32 : 33;

        AddCoefficientRowIf(coefficientRows, loverStatusFactorRow, true);
        bool manyRecentPardonsForRecipient = social.History(actorSeat, 71)
            .Any(
                pardonEvent => pardonEvent.Class < 2 && pardonEvent.Payload > 3 && pardonEvent.Matches(recipient, -1, -1));

        AddCoefficientRowIf(coefficientRows, 51, manyRecentPardonsForRecipient);

        var others = details.Roster.Keys.Where(
            otherSeat => otherSeat != actorSeat && otherSeat != recipient);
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
        bool charmingLovedRecipientHasOtherLover = social.HasTrait(actorSeat, 4) &&
            social.RelationshipLevel(recipient, actorSeat, 0) == 0 && others.Any(
                thirdSeat => social.HasLover(recipient, thirdSeat));

        AddCoefficientRowIf(coefficientRows, 60, charmingLovedRecipientHasOtherLover);
        bool obedientMutualStrongLike = social.HasTrait(actorSeat, 8) && like == 0 && social.RelationshipLevel(recipient, actorSeat, 1) == 0;

        AddCoefficientRowIf(coefficientRows, 67, obedientMutualStrongLike);
        bool obedientMutualStrongLove = social.HasTrait(actorSeat, 8) && love == 0 && social.RelationshipLevel(recipient, actorSeat, 0) == 0;

        AddCoefficientRowIf(coefficientRows, 68, obedientMutualStrongLove);
        bool positiveActorEnergetic = social.HasTrait(actorSeat, 9) && actorMoodAxis == 0;

        AddCoefficientRowIf(coefficientRows, 69, positiveActorEnergetic);
        bool shyWithHighSociabilityRecipient = social.HasTrait(actorSeat, 10) && social.Sociability(recipient) > 2;

        AddCoefficientRowIf(coefficientRows, 70, shyWithHighSociabilityRecipient);
        bool jealousLovedThirdLovesRecipient = social.HasTrait(actorSeat, 11) && others.Any(
            lovedThirdSeat =>
            social.RelationshipLevel(actorSeat, lovedThirdSeat, 0) == 0 && social.RelationshipLevel(lovedThirdSeat, recipient, 0) < 2);

        AddCoefficientRowIf(coefficientRows, 71, jealousLovedThirdLovesRecipient);
        bool indecisiveWithoutRecipientAffection = social.HasTrait(actorSeat, 26) && Affinity(recipient, actorSeat, social) > 1;

        AddCoefficientRowIf(coefficientRows, 72, indecisiveWithoutRecipientAffection);
        bool pervertedArousedRecipientWithActorOrientationMatch = social.HasTrait(actorSeat, 13) && recipientMoodAxis == 6 &&
            RecipientOrientation() >= 0;

        AddCoefficientRowIf(coefficientRows, 73, pervertedArousedRecipientWithActorOrientationMatch);
        bool seriousRecipientHasNoOutingAbsenceHistory = social.HasTrait(actorSeat, 14) && !social.History(recipient, 45).Any();

        AddCoefficientRowIf(coefficientRows, 74, seriousRecipientHasNoOutingAbsenceHistory);
        bool calmWithSeriousOrNormalRecipient = social.HasTrait(actorSeat, 15) && recipientMoodAxis is 7 or 8;

        AddCoefficientRowIf(coefficientRows, 75, calmWithSeriousOrNormalRecipient);
        bool jealousSharedLikeChain = social.HasTrait(actorSeat, 11) && others.Any(
            likedThirdSeat =>
            social.RelationshipLevel(actorSeat, likedThirdSeat, 1) < 2 && social.RelationshipLevel(likedThirdSeat, recipient, 1) < 2);

        AddCoefficientRowIf(coefficientRows, 77, jealousSharedLikeChain);
        bool actorPassive = social.HasTrait(actorSeat, 19);

        AddCoefficientRowIf(coefficientRows, 79, actorPassive);
        if (social.HasTrait(actorSeat, 20))
        {
            bool meddlesomeLikedThirdDoesNotLikeRecipient = others.Any(
                likedThirdSeat =>
                social.RelationshipLevel(actorSeat, likedThirdSeat, 1) < 2 && social.RelationshipLevel(likedThirdSeat, recipient, 1) > 1);

            AddCoefficientRowIf(coefficientRows, 81, meddlesomeLikedThirdDoesNotLikeRecipient);
            bool meddlesomeLikedThirdStronglyLovesRecipient = others.Any(
                likedThirdSeat =>
                social.RelationshipLevel(actorSeat, likedThirdSeat, 1) < 2 && social.RelationshipLevel(likedThirdSeat, recipient, 0) == 0);

            AddCoefficientRowIf(coefficientRows, 82, meddlesomeLikedThirdStronglyLovesRecipient);
        }
        bool recipientReceivedAdviceToday = Enumerable.Range((int)CampusAction.EncourageStudy, PlannerPredicateAdviceCount).Any(
            adviceAction => social.HasDailyReceived(recipient, adviceAction));

        AddCoefficientRowIf(coefficientRows, 83, recipientReceivedAdviceToday);
        bool classPresidentRecipientHasMutualHate = social.HasTrait(actorSeat, 21) && others.Any(
            thirdSeat =>
            social.RelationshipLevel(recipient, thirdSeat, 3) < 2 && social.RelationshipLevel(thirdSeat, recipient, 3) < 2);

        AddCoefficientRowIf(coefficientRows, 84, classPresidentRecipientHasMutualHate);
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
            bool schemingLovedRecipientHasOtherAdmirer = love == 0 && others.Any(
                admirerSeat =>
                social.RelationshipLevel(admirerSeat, recipient, 0) < 2);

            AddCoefficientRowIf(coefficientRows, 100, schemingLovedRecipientHasOtherAdmirer);
            bool schemingLovedRecipientStronglyLovesThird = love == 0 && others.Any(
                thirdSeat =>
                social.RelationshipLevel(recipient, thirdSeat, 0) == 0);

            AddCoefficientRowIf(coefficientRows, 101, schemingLovedRecipientStronglyLovesThird);
            bool schemingNonneutralHateForRecipient = hate < 2;

            AddCoefficientRowIf(coefficientRows, 102, schemingNonneutralHateForRecipient);
            bool schemingHatedRecipientHasStrongAdmirer = hate < 2 && others.Any(
                admirerSeat =>
                social.RelationshipLevel(admirerSeat, recipient, 0) == 0);

            AddCoefficientRowIf(coefficientRows, 103, schemingHatedRecipientHasStrongAdmirer);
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
            (social.HasDailyAcceptedSent(recipient, (int)CampusAction.Fight) || social.HasDailyAcceptedReceived(recipient, (int)CampusAction.Fight));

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
            global::AAReborn.Gameplay.Class.Social.CampusSocialState socialState = social;
            int adviceRecipientSeat = actorSeat;
            int adviceAction = (int)CampusAction.EncourageStudy + abilityKind;
            bool receivedAbilityAdviceFromRecipient = socialState.HasDailyReceived(adviceRecipientSeat, adviceAction, recipient);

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
        EmitFamilyRecipientFlags();

        bool encounter = CampusSocialState.IsEncounterConversation(action);
        if (encounter)
        {
            EmitEncounterRecipientFlags(
                coefficientRows,
                coefficientColumn,
                action,
                actorSeat,
                recipientCandidate,
                details,
                social,
                love,
                lover);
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

        return;

        void EmitFamilyRecipientFlags()
        {
            switch (action)
            {
                case (int)CampusAction.Massage:
                    EmitMassageRecipientFlags(
                        coefficientRows,
                        coefficientColumn,
                        actorSeat,
                        recipientCandidate,
                        details,
                        social,
                        love);

                    return;
                case (int)CampusAction.StudyAtHome:
                    EmitHomeStudyRecipientFlags(
                        coefficientRows,
                        coefficientColumn,
                        actorSeat,
                        recipientCandidate,
                        details,
                        social,
                        love,
                        lover);

                    return;
                case (int)CampusAction.Confess:
                    EmitConfessionRecipientFlags(
                        coefficientRows,
                        coefficientColumn,
                        actorSeat,
                        recipientCandidate,
                        details,
                        social,
                        love,
                        lover);

                    return;
                default:
                    return;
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

    private void EmitMassageRecipientFlags(
        SortedSet<int> coefficientRows,
        int coefficientColumn,
        int actorSeat,
        NpcCandidate recipientCandidate,
        ClassData details,
        CampusSocialState social,
        int love)
    {
        // 57E960 biases the selection toward recent massage partners and people in their activity room.
        int recipient = recipientCandidate.Seat;
        if (social.HasTrait(actorSeat, 26) && love < 2)
        {
            var (highest, matchesPreviousLoveRecord) = LoveRanks(
                actorSeat,
                recipient,
                details,
                social);
            AddCoefficientRowIf(coefficientRows, 92, highest);
            AddCoefficientRowIf(coefficientRows, 93, matchesPreviousLoveRecord);
        }
        bool recentMassageWithRecipientFirst = social.HasHistoryEvent(
            actorSeat,
            57,
            null,
            2,
            recipient);

        AddCoefficientRowIf(coefficientRows, 181, recentMassageWithRecipientFirst);
        bool dayClassAboveOneMassageOutcome = social.History(actorSeat, 57).Any(
            massageEvent =>
            massageEvent.Class == OrdinaryHistoryDayClass && massageEvent.Payload > 1 && massageEvent.Matches(actorSeat));

        AddCoefficientRowIf(coefficientRows, 182, dayClassAboveOneMassageOutcome);
        bool recipientInChangingOrActorClubRoom = IsOwnChangingRoom(recipientCandidate.Room, details.Roster[recipient].Gender) ||
            recipientCandidate.Room == CampusSchedule.ClubRoomId(actorSeat, details);

        AddCoefficientRowIf(coefficientRows, 186, recipientInChangingOrActorClubRoom);
        bool hasRecentWitnessedMassageWithCandidateAndStronglyLovedOther = social.History(actorSeat, CampusSocialState.MassageWitnessHistoryType).Any(
            historyEvent =>
            historyEvent.Class < OrdinaryHistoryDayClass && historyEvent.Seats.Length >= 2 &&
            (historyEvent.Seats[0] == recipient && social.RelationshipLevel(actorSeat, historyEvent.Seats[1], 0) == 0 ||
             historyEvent.Seats[1] == recipient && social.RelationshipLevel(actorSeat, historyEvent.Seats[0], 0) == 0));

        AddCoefficientRowIf(coefficientRows, 218, hasRecentWitnessedMassageWithCandidateAndStronglyLovedOther);

        return;
    }

    private static bool IsOwnChangingRoom(int room, int gender)
    {
        return room == (int)CampusRoom.MaleLockerRoom + gender || room == (int)CampusRoom.MaleShower + gender;
    }

    private static CampusLoveRanks LoveRanks(
        int ownerSeat,
        int recipient,
        ClassData details,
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

    private void EmitHomeStudyRecipientFlags(
        SortedSet<int> coefficientRows,
        int coefficientColumn,
        int actorSeat,
        NpcCandidate recipientCandidate,
        ClassData details,
        CampusSocialState social,
        int love,
        bool lover)
    {
        int recipient = recipientCandidate.Seat;
        bool sameGender = details.Roster[actorSeat].Gender == details.Roster[recipient].Gender;
        int orientation = OrientationPair(actorSeat, sameGender, social);
        int virtue = social.Virtue(actorSeat);
        bool singleMinded = social.HasTrait(actorSeat, 25);
        var history = social.HomeStudyTargetState(actorSeat, recipient);
        var others = details.Roster.Keys.Where(
            otherSeat => otherSeat != actorSeat)
            .Order()
            .ToArray();
        var (highestLove, previousLove) = LoveRanks(
            actorSeat,
            recipient,
            details,
            social);
        bool negativeDominates = false;
        if (virtue <= 1)
        {
            int[] counts = Enumerable.Range(0, OrdinaryHistoryAxisCount)
                .Select(
                    axis => social.RelationshipCount(actorSeat, recipient, axis))
                .ToArray();
            int maximumAxisTokenCount = counts.Max();
            negativeDominates = counts.Any(
                axisTokenCount => axisTokenCount > 0 && axisTokenCount < maximumAxisTokenCount) &&
                (counts[3] == maximumAxisTokenCount || virtue == 1 && counts[2] == maximumAxisTokenCount);
        }

        // These 57E960 predicates all set zero-weight gates in the shipped column for action 31.
        bool actorOrientationMismatch = orientation < 0;

        AddCoefficientRowIf(coefficientRows, 29, actorOrientationMismatch);
        bool bothOrientationsMismatch = orientation < 0 && OrientationPair(recipient, sameGender, social) < 0;

        AddCoefficientRowIf(coefficientRows, 34, bothOrientationsMismatch);
        var agreement = social.EncounterTargetState(actorSeat, recipient);
        bool outgoingAgreementUnearned = agreement.AgreementTo == 0;

        AddCoefficientRowIf(coefficientRows, 35, outgoingAgreementUnearned);
        bool outgoingAgreementEarned = agreement.AgreementTo is > 0;

        AddCoefficientRowIf(coefficientRows, 36, outgoingAgreementEarned);
        bool hasIncomingAgreement = agreement.AgreementFrom is not null;

        AddCoefficientRowIf(coefficientRows, 37, hasIncomingAgreement);
        bool hasRecentFirstContactRefusalWithRecipient = social.HasHistorySeat(
            actorSeat,
            49,
            2,
            recipient);

        AddCoefficientRowIf(coefficientRows, 38, hasRecentFirstContactRefusalWithRecipient);
        int lowVirtueNegativeDominanceRow = 39 + virtue;
        bool lowVirtueNegativeDominance = virtue <= 1 && negativeDominates;

        AddCoefficientRowIf(coefficientRows, lowVirtueNegativeDominanceRow, lowVirtueNegativeDominance);
        bool normalVirtueWithoutPositiveLove = virtue == 2 && love > 1;

        AddCoefficientRowIf(coefficientRows, 41, normalVirtueWithoutPositiveLove);
        bool highVirtueWithoutStrongLove = virtue == 3 && love != 0;

        AddCoefficientRowIf(coefficientRows, 42, highVirtueWithoutStrongLove);
        bool highVirtueNonloverWithoutStrongLove = virtue == 3 && !lover && love != 0;

        AddCoefficientRowIf(coefficientRows, 43, highVirtueNonloverWithoutStrongLove);
        bool highestVirtueWithoutTopStrongLove = virtue == 4 && (love != 0 || !highestLove);

        AddCoefficientRowIf(coefficientRows, 44, highestVirtueWithoutTopStrongLove);
        bool highestVirtueWithoutLoverTopStrongLove = virtue == 4 && (!lover || love != 0 || !highestLove);

        AddCoefficientRowIf(coefficientRows, 45, highestVirtueWithoutLoverTopStrongLove);
        bool rivalLover = social.HasOtherLover(recipient, actorSeat);
        bool singlemindedNonloverWithAnotherLover = singleMinded && !lover && others.Any(
            possibleLoverSeat => social.HasLover(actorSeat, possibleLoverSeat));

        AddCoefficientRowIf(coefficientRows, 286, singlemindedNonloverWithAnotherLover);
        bool singlemindedWithoutTopPositiveLove = singleMinded && (love >= 2 || !highestLove);

        AddCoefficientRowIf(coefficientRows, 287, singlemindedWithoutTopPositiveLove);
        bool highVirtueRecipientHasOtherLover = virtue > 2 && rivalLover;

        AddCoefficientRowIf(coefficientRows, 291, highVirtueRecipientHasOtherLover);
        bool tsundereWithoutStrongLove = social.HasTrait(actorSeat, 5) && love != 0;

        AddCoefficientRowIf(coefficientRows, 299, tsundereWithoutStrongLove);

        if (social.HasTrait(actorSeat, 26) && love < 2)
        {
            AddCoefficientRowIf(coefficientRows, 92, highestLove);
            AddCoefficientRowIf(coefficientRows, 93, previousLove);
        }
        bool homeStudyWithRecipientAtDayClass = social.History(actorSeat, 42).Any(
            homeStudyEvent =>
            homeStudyEvent.Class == OrdinaryHistoryDayClass && OrdinaryHistoryIncludesSeat(homeStudyEvent, recipient));

        AddCoefficientRowIf(coefficientRows, 194, homeStudyWithRecipientAtDayClass);
        if (virtue is >= 2 and <= 4 && history.DaysLovers < (virtue == 4 ? OrdinaryHistoryLongLoverDelay : virtue - 1) && history.PairCount == 0)
        {
            int shortLoverWithoutEncounterRow = 219 + virtue;

            AddCoefficientRowIf(coefficientRows, shortLoverWithoutEncounterRow, true);
        }

        bool mediumCompatibility = history.Compatibility is >= OrdinaryHistoryMediumCompatibility and < OrdinaryHistoryHighCompatibility;

        AddCoefficientRowIf(coefficientRows, 224, mediumCompatibility);
        bool highCompatibility = history.Compatibility >= OrdinaryHistoryHighCompatibility;

        AddCoefficientRowIf(coefficientRows, 225, highCompatibility);
        bool normalVirtueRecipientHasOtherLover = virtue == 2 && rivalLover;

        AddCoefficientRowIf(coefficientRows, 290, normalVirtueRecipientHasOtherLover);
        bool actorOrientationPartialMatch = orientation == 0;

        AddCoefficientRowIf(coefficientRows, 319, actorOrientationPartialMatch);

        return;
    }

    // 55E4C0 and 4EC590 mark the teacher, Sunday, and matching outfits ready.
    private bool UniformReady(int actorSeat, CampusPeriod period, ClassData details)
    {
        return schoolDay?.Ready(actorSeat) ?? (
        actorSeat == GameSession.TeacherSeat || details.Weekday == DayOfWeek.Sunday || period == CampusPeriod.Evening ||
        period == CampusPeriod.BeforeClass && (details.Weekday != DayOfWeek.Saturday || details.CycleDay != PlannerPredicateUniformExceptionDay));
    }
}
