internal sealed partial class NpcPlanner
{
    private const int OrdinarySharedCycleDays = 14;
    private const int OrdinarySharedLastCycleDay = 13;

    // 57B1E0 emits these flags once, before selecting an action column. Their
    // shipped coefficients being one does not make them action-specific rules.
    private void EmitOrdinarySharedActionFlags(
        SortedSet<int> flags,
        int column,
        int action,
        int seat,
        int room,
        CampusPeriod period,
        int mood,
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
        const int row101AssessmentGrade = 5;
        const int row104GradeMaximumExclusive = 2;
        const int periodCompletionType = 39;
        const int receivedAction32 = 32;
        const int receivedAction97 = 97;
        const int dailyAction89 = 89;
        const int closeContactKindCount = (int)CampusAction.Touch - (int)CampusAction.Caress + 1;
        const int touchKind = (int)CampusAction.Touch - (int)CampusAction.Caress;
        const int kissKind = (int)CampusAction.Kiss - (int)CampusAction.Caress;
        const int popularityThreshold = 3;
        const int historyValueCount = 4;
        const int pairCountThreshold = 4;
        const int ordinaryHistory19 = 19;
        const int ordinaryHistory22 = 22;
        const int ordinaryHistory24 = 24;
        const int ordinaryHistory26 = 26;
        const int ordinaryHistory29 = 29;
        const int ordinaryHistory7 = 7;
        const int ordinaryHistory72 = 72;
        const int ordinaryHistory46 = 46;
        const int ordinaryHistory69 = 69;
        const int ordinaryHistory73 = 73;
        const int ordinaryHistory20 = 20;
        const int ordinaryHistory13 = 13;
        const int ordinaryHistory57 = 57;
        const int ordinaryHistory32 = 32;
        const int ordinaryHistory44 = 44;
        const int ordinaryHistory25 = 25;
        const int ordinaryHistory23 = 23;
        int elapsedDays = details.CycleDay - 1;
        int week = Math.Max(elapsedDays, 0) / daysPerWeek;
        EmitOrdinaryActionHistoryFlags(
            flags,
            seat,
            room,
            period,
            details,
            social);
        bool sundayDate = details.Weekday == DayOfWeek.Sunday && period == CampusPeriod.BeforeClass &&
            details.Roster.Keys.Any(
                other => social.HasDatePromise(seat, other));
        bool row1Applies = !details.Roster.Keys.Any(
            other => social.HasOpinionFlag(seat, other, firstOpinionOffset));

        Multiply(1, row1Applies);
        bool row2Applies = !details.Roster.Keys.Any(
            other => social.HasOpinionFlag(seat, other, secondOpinionOffset));

        Multiply(2, row2Applies);
        bool row3Applies = !social.HasHistoryEvent(
            seat,
            ordinaryHistory19,
            null,
            null,
            seat);

        Multiply(3, row3Applies);
        bool row4Applies = period == CampusPeriod.BeforeClass;

        Multiply(4, row4Applies);
        bool row7Applies = period == CampusPeriod.BeforeClass && details.Weekday == DayOfWeek.Saturday && details.CycleDay % OrdinarySharedCycleDays == 0;

        Multiply(7, row7Applies);
        bool row12Applies = period != CampusPeriod.Evening;

        Multiply(12, row12Applies);
        Multiply(20, sundayDate);
        bool row21Applies = !sundayDate;

        Multiply(21, row21Applies);
        bool row22Applies = week == 5;

        Multiply(22, row22Applies);
        bool apologyCause = details.Roster.Keys.Any(
            other => social.HasOpinionFlag(other, seat, grievanceOpinionOffset)) ||
            social.HasHistoryEvent(
                seat,
                ordinaryHistory22,
                0,
                null,
                seat);
        if (!apologyCause)
        {
            var firstHistory = social.History(seat, ordinaryHistory24);
            var secondHistory = social.History(seat, ordinaryHistory26);
            apologyCause = firstHistory.Concat(secondHistory).Any(
                entry => entry.Class < historyMaximumClassExclusive && entry.Value != -1);
        }

        if (!apologyCause)
        {
            apologyCause = social.HasHistoryEvent(
                seat,
                ordinaryHistory29,
                null,
                2,
                seat) ||
                details.Roster.Keys.Any(
                    other => social.HasLover(seat, other) && social.HasHistorySeat(
                        other,
                        ordinaryHistory7,
                        2,
                        seat));
        }
        bool row23Applies = !apologyCause;

        Multiply(23, row23Applies);
        bool row25Applies = !social.HasHistoryEvent(
            seat,
            ordinaryHistory72,
            null,
            1,
            seat);

        Multiply(25, row25Applies);
        bool row26Applies = details.Weekday is not (DayOfWeek.Sunday or DayOfWeek.Saturday) && period != CampusPeriod.Evening;

        Multiply(26, row26Applies);
        bool activeAgreement = details.Roster.Keys.Any(
            other => social.EncounterTargetState(seat, other).AgreementTo is > 0);
        bool row27Applies = !activeAgreement;

        Multiply(27, row27Applies);
        bool row28Applies = details.Roster[seat].Gender == 0;

        Multiply(28, row28Applies);
        Multiply(29, activeAgreement);
        bool row30Applies = !social.History(seat, ordinaryHistory46).Any(
            entry =>
            {
                var seats = entry.Seats;
                byte player = (byte)details.PlayerSeat;

                return seats.Contains(player);
            });

        Multiply(30, row30Applies);
        bool row31Applies = !social.HasTrait(seat, 35);

        Multiply(31, row31Applies);
        bool row32Applies = !new[]
            {
                7,
                8
            }.Any(
                type => social.HasHistoryEvent(
                    details.PlayerSeat,
                    type,
                    null,
                    2,
                    seat));

        Multiply(32, row32Applies);
        bool row33Applies = !social.History(seat, ordinaryHistory69).Any(
            entry => entry.Class < shortHistoryMaximumClassExclusive);

        Multiply(33, row33Applies);
        bool row34Applies = !details.Roster.Keys.Any(
            other => other != seat && social.History(other, ordinaryHistory73).Any(
                entry => entry.Class < historyMaximumClassExclusive));

        Multiply(34, row34Applies);
        bool row35Applies = !details.Roster.Keys.Any(
            other => other != seat && social.History(other, ordinaryHistory20).Any());

        Multiply(35, row35Applies);
        bool row36Applies = !social.History(seat, ordinaryHistory7).Any();

        Multiply(36, row36Applies);
        bool row37Applies = !details.Roster.Keys.Any(
            other => social.HasOrdinaryStoredAction(
                seat,
                other,
                (int)CampusAction.ForceEncounter,
                sent: false));

        Multiply(37, row37Applies);
        bool row38Applies = !social.History(seat, ordinaryHistory13).Any(
            entry => entry.Class < shortHistoryMaximumClassExclusive);

        Multiply(38, row38Applies);
        bool row40Applies = social.HasHistoryEvent(
            seat,
            ordinaryHistory20,
            2,
            2);

        Multiply(40, row40Applies);
        bool row41Applies = social.HasHistoryEvent(
            seat,
            ordinaryHistory20,
            3,
            2);

        Multiply(41, row41Applies);
        bool row70Applies = !social.HasTrait(seat, 23) && social.HasPeriodEventCompletion(seat, periodCompletionType);

        Multiply(70, row70Applies);
        bool row73Applies = social.HasTrait(seat, 26) && details.Roster.Keys.Count(
            other => social.RelationshipLevel(seat, other, 0) < 2) > 1;

        Multiply(73, row73Applies);
        bool row74Applies = social.HasTrait(seat, 27) && new[]
            {
                30,
                23,
                25
            }.Any(
                type => social.HasHistoryEvent(
                    seat,
                    type,
                    1,
                    null));

        Multiply(74, row74Applies);
        bool row75Applies = social.HasTrait(seat, 27) && details.Roster.Keys.Any(
            other => other != seat && details.Roster[seat].Gender == details.Roster[other].Gender &&
            social.IntroductionPopularityTier(seat) < social.IntroductionPopularityTier(other));

        Multiply(75, row75Applies);
        foreach (int trait in new[]
        {
            0,
            1,
            2,
            3,
            6,
            11
        })
        {
            int coefficientRow = 42 + trait;
            bool coefficientApplies = social.HasTrait(seat, trait);

            Multiply(coefficientRow, coefficientApplies);
        }

        for (int trait = firstTraitInRange; trait <= lastTraitInRange; trait++)
        {
            int coefficientRow2 = 43 + trait;
            bool coefficientApplies2 = social.HasTrait(seat, trait);

            Multiply(coefficientRow2, coefficientApplies2);
        }

        if (action != (int)CampusAction.Confess)
        {
            bool row46Applies = social.HasTrait(seat, 4);

            Multiply(46, row46Applies);
        }

        bool row56Applies = social.HasTrait(seat, 14) && OrdinaryCampusTime(period, details);

        Multiply(56, row56Applies);
        bool row64Applies = social.HasTrait(seat, 21) && OrdinaryCampusTime(period, details);

        Multiply(64, row64Applies);
        bool row77Applies = social.HasTrait(seat, 28) && details.Roster.Keys.Any(
            other => other != seat && social.HasTrait(other, 31));

        Multiply(77, row77Applies);
        bool row86Applies = social.HasTrait(seat, 31);

        Multiply(86, row86Applies);
        bool row84Applies = social.HasTrait(seat, 30) && OrdinaryCampusTime(period, details);

        Multiply(84, row84Applies);
        bool row85Applies = !social.HasTrait(seat, 30) && OrdinaryCampusTime(period, details);

        Multiply(85, row85Applies);
        bool row91Applies = !social.HasTrait(seat, 33);

        Multiply(91, row91Applies);
        bool row92Applies = social.HasTrait(seat, 34);

        Multiply(92, row92Applies);
        if (!CampusSocialState.IsEncounterConversation(action))
        {
            bool row93Applies = social.HasTrait(seat, 35);

            Multiply(93, row93Applies);
        }

        bool row94Applies = social.HasTrait(seat, 36);

        Multiply(94, row94Applies);
        bool row95Applies = social.HasTrait(seat, 37);

        Multiply(95, row95Applies);
        bool row101Applies = details.Roster.Keys.Any(
            other => other != seat && social.OrdinaryAssessmentGrade(other, week) == row101AssessmentGrade);

        Multiply(101, row101Applies);
        bool row103Applies = social.HasDailyAcceptedReceived(seat, (int)CampusAction.Insult);

        Multiply(103, row103Applies);
        bool row104Applies = social.OrdinaryAssessmentGrade(seat, week) is >= 0 and < row104GradeMaximumExclusive;

        Multiply(104, row104Applies);
        bool row105Applies = social.HasDailyReceived(seat, (int)CampusAction.BreakUp);

        Multiply(105, row105Applies);
        bool row129Applies = social.HasHistoryEvent(
            seat,
            ordinaryHistory57,
            null,
            2,
            -1,
            seat);

        Multiply(129, row129Applies);
        bool row130Applies = social.HasHistoryEvent(
            seat,
            ordinaryHistory57,
            null,
            2,
            seat);

        Multiply(130, row130Applies);
        if (action != (int)CampusAction.Massage)
        {
            bool row131Applies = IsOwnChangingRoom(room, details.Roster[seat].Gender);

            Multiply(131, row131Applies);
        }

        bool row132Applies = AcceptedDailyEither((int)CampusAction.HaveFun) || AcceptedDailyEither((int)CampusAction.GroupHaveFun);

        Multiply(132, row132Applies);
        bool row133Applies = AcceptedDailyEither((int)CampusAction.GoToKaraoke) || AcceptedDailyEither((int)CampusAction.GroupGoToKaraoke);

        Multiply(133, row133Applies);
        bool row134Applies = Enumerable.Range(0, ClassSaves.SeatCount).Any(
            other => social.DailyConversation(seat, other, (int)CampusAction.StudyAtHome).Acceptances != 0 ||
                social.DailyConversation(other, seat, receivedAction32).Acceptances != 0);

        Multiply(134, row134Applies);
        bool row142Applies = period == CampusPeriod.Evening && social.HasHistoryEvent(
            seat,
            ordinaryHistory32,
            null,
            2);

        Multiply(142, row142Applies);
        bool row149Applies = social.HasHistoryEvent(
            seat,
            ordinaryHistory44,
            null,
            2);

        Multiply(149, row149Applies);
        int virtue = social.Virtue(seat);
        if (virtue is >= 2 and <= 4 && action != (int)CampusAction.StudyAtHome &&
            !(CampusSocialState.IsEncounterConversation(action) && virtue >= 3))
        {
            int coefficientRow3 = 150 + virtue;

            Multiply(coefficientRow3, true);
        }

        bool row156Applies = social.HasDailyReceived(seat, receivedAction97);

        Multiply(156, row156Applies);
        var nearby = population.Where(
            other => other.Room == room)
            .Select(
                other => other.Seat)
            .Append(seat)
            .Distinct()
            .ToArray();
        var operation34 = nearby.Where(
            other => social.AiActivity(other).Action == (int)CampusAction.Fight).ToHashSet();
        bool row159Applies = operation34.Count != 0 && nearby.Any(
            other => !operation34.Contains(other) &&
            social.OrdinaryMatrixLevel(seat, other, 3) == 0);

        Multiply(159, row159Applies);
        bool row160Applies = details.Roster.Values.Count(
            member => member.Club == details.Roster[seat].Club) == 1;

        Multiply(160, row160Applies);
        bool row162Applies = week != 0;

        Multiply(162, row162Applies);
        for (int kind = 0; kind < closeContactKindCount; kind++)
        {
            if (!(kind == touchKind && action is (int)CampusAction.Touch or (int)CampusAction.InviteToEncounter || kind == kissKind && action == (int)CampusAction.Touch))
            {
                int coefficientRow4 = 165 + kind;
                bool coefficientApplies4 = details.Roster.Keys.Any(
                    other =>
                    {
                        int firstAction = (int)CampusAction.Caress + kind;
                        if (social.RecentAcceptances(seat, other, firstAction) != 0)
                        {
                            return true;
                        }

                        int secondAction = (int)CampusAction.Caress + kind;

                        return social.RecentAcceptances(other, seat, secondAction) != 0;
                    });

                Multiply(coefficientRow4, coefficientApplies4);
            }
        }

        if (!(CampusSocialState.IsEncounterConversation(action) && action is (int)CampusAction.Touch or (int)CampusAction.InviteToEncounter))
        {
            bool row170Applies = population.Count(
                other => other.Room == room && other.Seat != seat) == 1;

            Multiply(170, row170Applies);
        }

        bool row171Applies = population.Count(
            other => other.Room == room && other.Seat != seat) != 1;

        Multiply(171, row171Applies);
        bool row173Applies = social.IntroductionPopularityTier(seat) >= popularityThreshold;

        Multiply(173, row173Applies);
        bool row175Applies = social.HasDailyAcceptedSent(seat, (int)CampusAction.Touch);

        Multiply(175, row175Applies);
        if (action != (int)CampusAction.InviteToEncounter)
        {
            bool row180Applies = details.Roster.Keys.Any(
                other => social.DailyConversation(seat, other, dailyAction89).Total != 0);

            Multiply(180, row180Applies);
        }

        for (int value = 0; value < historyValueCount; value++)
        {
            int coefficientRow5 = 183 + value;
            bool coefficientApplies5 = social.HasHistoryEvent(
                seat,
                ordinaryHistory20,
                value,
                0);

            Multiply(coefficientRow5, coefficientApplies5);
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
            int coefficientRow6 = pair.Item1;
            int historyClass = pair.Item1 == 201 ? 2 : 1;
            bool coefficientApplies6 = social.HasHistoryEvent(
                seat,
                pair.Item2,
                null,
                historyClass);

            Multiply(coefficientRow6, coefficientApplies6);
        }

        bool row188Applies = social.HasHistoryEvent(
            seat,
            ordinaryHistory25,
            1,
            2);

        Multiply(188, row188Applies);
        if (action != (int)CampusAction.Confess)
        {
            bool row197Applies = social.HasHistoryEvent(
                seat,
                ordinaryHistory23,
                0,
                0);

            Multiply(197, row197Applies);
        }

        bool row198Applies = social.HasHistoryEvent(
            seat,
            ordinaryHistory23,
            1,
            0);

        Multiply(198, row198Applies);
        bool row203Applies = details.Weekday is DayOfWeek.Friday or DayOfWeek.Saturday;

        Multiply(203, row203Applies);
        if (action is not ((int)CampusAction.StudyAtHome or (int)CampusAction.Confess or (int)CampusAction.Touch or (int)CampusAction.InviteToEncounter))
        {
            bool row204Applies = Enumerable.Range(0, ClassSaves.SeatCount).Any(
                other => social.OrdinaryMatrixLevel(seat, other, 0) == 0);

            Multiply(204, row204Applies);
            bool row205Applies = Enumerable.Range(0, ClassSaves.SeatCount).Any(
                other => social.OrdinaryMatrixLevel(seat, other, 0) == 1);

            Multiply(205, row205Applies);
        }
        if (action is not ((int)CampusAction.AskToShow or (int)CampusAction.ForceEncounter))
        {
            bool row208Applies = !social.HasTrait(seat, 28);

            Multiply(208, row208Applies);
        }

        if (action != (int)CampusAction.InviteToEncounter)
        {
            bool row210Applies = seat == ClassSaves.TeacherSeat && virtue > 1;

            Multiply(210, row210Applies);
        }

        bool row211Applies = social.HasDailyAcceptedReceived(seat, (int)CampusAction.EncourageFriendliness);

        Multiply(211, row211Applies);
        if (!CampusSocialState.IsEncounterConversation(action))
        {
            bool row212Applies = social.HasDailyAcceptedReceived(seat, (int)CampusAction.Reprimand);

            Multiply(212, row212Applies);
        }

        bool row213Applies = !social.HasTrait(seat, 35);

        Multiply(213, row213Applies);
        bool row214Applies = seat != ClassSaves.TeacherSeat || virtue != 0;

        Multiply(214, row214Applies);
        if (action is not ((int)CampusAction.AskToShow or (int)CampusAction.ForceEncounter))
        {
            bool row233Applies = social.HasTrait(seat, 28) && details.Roster.Keys.Any(
                other => social.HasTrait(other, 35));

            Multiply(233, row233Applies);
        }

        bool row235Applies = details.Roster.Keys.Any(
            other => social.HasOpinionFlag(other, seat, grievanceOpinionOffset));

        Multiply(235, row235Applies);
        bool row236Applies = details.Roster.Keys.Any(
            other => social.HasHistoryEvent(
                seat,
                ordinaryHistory22,
                0,
                null,
                seat,
                other));

        Multiply(236, row236Applies);
        bool row238Applies = !(details.Weekday == DayOfWeek.Friday && details.CycleDay % OrdinarySharedCycleDays == OrdinarySharedLastCycleDay);

        Multiply(238, row238Applies);
        bool row239Applies = details.Weekday == DayOfWeek.Friday && details.CycleDay % OrdinarySharedCycleDays == OrdinarySharedLastCycleDay;

        Multiply(239, row239Applies);
        bool anyAgreement = details.Roster.Keys.Any(
            other => social.EncounterTargetState(seat, other) is var state &&
            (state.AgreementFrom is not null || state.AgreementTo is not null));
        bool row240Applies = social.HasTrait(seat, 25) && anyAgreement;

        Multiply(240, row240Applies);
        bool row241Applies = virtue > 1 && anyAgreement;

        Multiply(241, row241Applies);
        if (action != (int)CampusAction.StudyAtHome)
        {
            bool row246Applies = period == CampusPeriod.Evening && UniformReady(seat, period, details);

            Multiply(246, row246Applies);
        }

        bool row249Applies = new[]
            {
                39,
                40,
                41
            }.Any(
                type => social.HasHistoryEvent(
                    seat,
                    type,
                    null,
                    1));

        Multiply(249, row249Applies);
        bool row252Applies = social.AiActivity(seat).Activity68 != 0;

        Multiply(252, row252Applies);
        int traitCount = new[]
        {
            10,
            12,
            26
        }.Count(
            trait => social.HasTrait(seat, trait));
        bool row253Applies = traitCount == 1;

        Multiply(253, row253Applies);
        bool row254Applies = traitCount == 2;

        Multiply(254, row254Applies);
        if (action != (int)CampusAction.InviteToEncounter)
        {
            bool row255Applies = mood != PlannerEveryoneMood;

            Multiply(255, row255Applies);
        }

        bool row257Applies = seat == details.PlayerSeat && Setting("pc_auto_mode");

        Multiply(257, row257Applies);
        bool row258Applies = seat == details.PlayerSeat && Setting("pc_auto_mode") && OrdinaryCampusTime(period, details);

        Multiply(258, row258Applies);
        bool row259Applies = Enumerable.Range(0, ClassSaves.SeatCount).Count(
            other => social.EncounterTargetState(seat, other).PairCount != 0) > pairCountThreshold;

        Multiply(259, row259Applies);

        return;

        bool AcceptedDailyEither(int id)
        {
            return social.HasDailyAcceptedSent(seat, id) || social.HasDailyAcceptedReceived(seat, id);
        }

        void Multiply(int row, bool enabled)
        {
            Flag(flags, row, enabled);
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
