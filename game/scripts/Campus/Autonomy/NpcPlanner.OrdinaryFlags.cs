internal sealed partial class NpcPlanner
{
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
        int week = Math.Max(details.CycleDay - 1, 0) / 7;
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
        Multiply(
            1,
            !details.Roster.Keys.Any(
                other => social.HasOpinionFlag(seat, other, 4)));
        Multiply(
            2,
            !details.Roster.Keys.Any(
                other => social.HasOpinionFlag(seat, other, 5)));
        Multiply(3, !social.HasHistoryEvent(
            seat,
            19,
            null,
            null,
            seat));
        Multiply(4, period == CampusPeriod.BeforeClass);
        Multiply(7, period == CampusPeriod.BeforeClass && details.Weekday == DayOfWeek.Saturday && details.CycleDay % 14 == 0);
        Multiply(12, period != CampusPeriod.Evening);
        Multiply(20, sundayDate);
        Multiply(21, !sundayDate);
        Multiply(22, week == 5);
        bool apologyCause = details.Roster.Keys.Any(
            other => social.HasOpinionFlag(other, seat, 6)) ||
            social.HasHistoryEvent(
                seat,
                22,
                0,
                null,
                seat) ||
            social.History(seat, 24)
                .Concat(social.History(seat, 26))
                .Any(
                    entry => entry.Class < 3 && entry.Value != -1) ||
            social.HasHistoryEvent(
                seat,
                29,
                null,
                2,
                seat) ||
            details.Roster.Keys.Any(
                other => social.HasLover(seat, other) && social.HasHistorySeat(
                    other,
                    7,
                    2,
                    seat));
        Multiply(23, !apologyCause);
        Multiply(25, !social.HasHistoryEvent(
            seat,
            72,
            null,
            1,
            seat));
        Multiply(26, details.Weekday is not (DayOfWeek.Sunday or DayOfWeek.Saturday) && period != CampusPeriod.Evening);
        bool activeAgreement = details.Roster.Keys.Any(
            other => social.EncounterTargetState(seat, other).AgreementTo is > 0);
        Multiply(27, !activeAgreement);
        Multiply(28, details.Roster[seat].Gender == 0);
        Multiply(29, activeAgreement);
        Multiply(
            30,
            !social.History(seat, 46).Any(
                entry => entry.Seats.Contains((byte)details.PlayerSeat)));
        Multiply(31, !social.HasTrait(seat, 35));
        Multiply(
            32,
            !new[]
            {
                7,
                8
            }.Any(
                type => social.HasHistoryEvent(
                    details.PlayerSeat,
                    type,
                    null,
                    2,
                    seat)));
        Multiply(
            33,
            !social.History(seat, 69).Any(
                entry => entry.Class < 2));
        Multiply(
            34,
            !details.Roster.Keys.Any(
                other => other != seat && social.History(other, 73).Any(
                    entry => entry.Class < 3)));
        Multiply(
            35,
            !details.Roster.Keys.Any(
                other => other != seat && social.History(other, 20).Any()));
        Multiply(36, !social.History(seat, 7).Any());
        Multiply(
            37,
            !details.Roster.Keys.Any(
                other => social.HasOrdinaryStoredAction(
                    seat,
                    other,
                    38,
                    sent: false)));
        Multiply(
            38,
            !social.History(seat, 13).Any(
                entry => entry.Class < 2));
        Multiply(40, social.HasHistoryEvent(
            seat,
            20,
            2,
            2));
        Multiply(41, social.HasHistoryEvent(
            seat,
            20,
            3,
            2));
        Multiply(70, !social.HasTrait(seat, 23) && social.HasPeriodEventCompletion(seat, 39));
        Multiply(
            73,
            social.HasTrait(seat, 26) && details.Roster.Keys.Count(
                other => social.RelationshipLevel(seat, other, 0) < 2) > 1);
        Multiply(
            74,
            social.HasTrait(seat, 27) && new[]
            {
                30,
                23,
                25
            }.Any(
                type => social.HasHistoryEvent(
                    seat,
                    type,
                    1,
                    null)));
        Multiply(
            75,
            social.HasTrait(seat, 27) && details.Roster.Keys.Any(
                other => other != seat && details.Roster[seat].Gender == details.Roster[other].Gender &&
            social.IntroductionPopularityTier(seat) < social.IntroductionPopularityTier(other)));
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
            Multiply(42 + trait, social.HasTrait(seat, trait));
        }

        for (int trait = 16; trait <= 18; trait++)
        {
            Multiply(43 + trait, social.HasTrait(seat, trait));
        }

        if (action != 41)
        {
            Multiply(46, social.HasTrait(seat, 4));
        }

        Multiply(56, social.HasTrait(seat, 14) && OrdinaryCampusTime(period, details));
        Multiply(64, social.HasTrait(seat, 21) && OrdinaryCampusTime(period, details));
        Multiply(
            77,
            social.HasTrait(seat, 28) && details.Roster.Keys.Any(
                other => other != seat && social.HasTrait(other, 31)));
        Multiply(86, social.HasTrait(seat, 31));
        Multiply(84, social.HasTrait(seat, 30) && OrdinaryCampusTime(period, details));
        Multiply(85, !social.HasTrait(seat, 30) && OrdinaryCampusTime(period, details));
        Multiply(91, !social.HasTrait(seat, 33));
        Multiply(92, social.HasTrait(seat, 34));
        if (!CampusSocialState.IsEncounterConversation(action))
        {
            Multiply(93, social.HasTrait(seat, 35));
        }

        Multiply(94, social.HasTrait(seat, 36));
        Multiply(95, social.HasTrait(seat, 37));
        Multiply(
            101,
            details.Roster.Keys.Any(
                other => other != seat && social.OrdinaryAssessmentGrade(other, week) == 5));
        Multiply(103, social.HasDailyAcceptedReceived(seat, 33));
        Multiply(104, social.OrdinaryAssessmentGrade(seat, week) is >= 0 and < 2);
        Multiply(105, social.HasDailyReceived(seat, 43));
        Multiply(129, social.HasHistoryEvent(
            seat,
            57,
            null,
            2,
            -1,
            seat));
        Multiply(130, social.HasHistoryEvent(
            seat,
            57,
            null,
            2,
            seat));
        if (action != 23)
        {
            Multiply(131, IsOwnChangingRoom(room, details.Roster[seat].Gender));
        }

        Multiply(132, AcceptedDailyEither(28) || AcceptedDailyEither(58));
        Multiply(133, AcceptedDailyEither(30) || AcceptedDailyEither(60));
        if (action != 31)
        {
            Multiply(134, social.HasDailyAcceptedSent(seat, 31) || social.HasDailyAcceptedReceived(seat, 32));
        }

        Multiply(142, period == CampusPeriod.Evening && social.HasHistoryEvent(
            seat,
            32,
            null,
            2));
        Multiply(149, social.HasHistoryEvent(
            seat,
            44,
            null,
            2));
        int virtue = social.Virtue(seat);
        if (virtue is >= 2 and <= 4 && action != 31 &&
            !(CampusSocialState.IsEncounterConversation(action) && virtue >= 3))
        {
            Multiply(150 + virtue, true);
        }

        Multiply(156, social.HasDailyReceived(seat, 97));
        var nearby = population.Where(
            other => other.Room == room)
            .Select(
                other => other.Seat)
            .Append(seat)
            .Distinct()
            .ToArray();
        var operation34 = nearby.Where(
            other => social.AiActivity(other).Action == 34).ToHashSet();
        Multiply(
            159,
            operation34.Count != 0 && nearby.Any(
                other => !operation34.Contains(other) &&
            social.OrdinaryMatrixLevel(seat, other, 3) == 0));
        Multiply(
            160,
            details.Roster.Values.Count(
                member => member.Club == details.Roster[seat].Club) == 1);
        Multiply(162, week != 0);
        for (int kind = 0; kind < 4; kind++)
        {
            if (!(kind == 3 && action is 47 or 48 || kind == 2 && action == 47))
            {
                Multiply(
                    165 + kind,
                    details.Roster.Keys.Any(
                        other =>
                    social.RecentAcceptances(seat, other, 44 + kind) != 0 || social.RecentAcceptances(other, seat, 44 + kind) != 0));
            }
        }

        if (!(CampusSocialState.IsEncounterConversation(action) && action is 47 or 48))
        {
            Multiply(
                170,
                population.Count(
                    other => other.Room == room && other.Seat != seat) == 1);
        }

        Multiply(
            171,
            population.Count(
                other => other.Room == room && other.Seat != seat) != 1);
        Multiply(173, social.IntroductionPopularityTier(seat) >= 3);
        Multiply(175, social.HasDailyAcceptedSent(seat, 47));
        if (action != 48)
        {
            Multiply(
                180,
                details.Roster.Keys.Any(
                    other => social.DailyConversation(seat, other, 89).Total != 0));
        }

        for (int value = 0; value < 4; value++)
        {
            Multiply(183 + value, social.HasHistoryEvent(
                seat,
                20,
                value,
                0));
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
            Multiply(pair.Item1, social.HasHistoryEvent(
                seat,
                pair.Item2,
                null,
                pair.Item1 == 201 ? 2 : 1));
        }

        Multiply(188, social.HasHistoryEvent(
            seat,
            25,
            1,
            2));
        if (action != 41)
        {
            Multiply(197, social.HasHistoryEvent(
                seat,
                23,
                0,
                0));
        }

        Multiply(198, social.HasHistoryEvent(
            seat,
            23,
            1,
            0));
        Multiply(203, details.Weekday is DayOfWeek.Friday or DayOfWeek.Saturday);
        if (action is not (31 or 41 or 47 or 48))
        {
            Multiply(
                204,
                details.Roster.Keys.Any(
                    other => other != seat && social.RelationshipLevel(seat, other, 0) == 0));
            Multiply(
                205,
                details.Roster.Keys.Any(
                    other => other != seat && social.RelationshipLevel(seat, other, 0) == 1));
        }
        if (action is not (36 or 38))
        {
            Multiply(208, !social.HasTrait(seat, 28));
        }

        if (action != 48)
        {
            Multiply(210, seat == 24 && virtue > 1);
        }

        Multiply(211, social.HasDailyAcceptedReceived(seat, 8));
        if (!CampusSocialState.IsEncounterConversation(action))
        {
            Multiply(212, social.HasDailyAcceptedReceived(seat, 9));
        }

        Multiply(213, !social.HasTrait(seat, 35));
        Multiply(214, seat != 24 || virtue != 0);
        if (action is not (36 or 38))
        {
            Multiply(
                233,
                social.HasTrait(seat, 28) && details.Roster.Keys.Any(
                    other => social.HasTrait(other, 35)));
        }

        Multiply(
            235,
            details.Roster.Keys.Any(
                other => social.HasOpinionFlag(other, seat, 6)));
        Multiply(
            236,
            details.Roster.Keys.Any(
                other => social.HasHistoryEvent(
                    seat,
                    22,
                    0,
                    null,
                    seat,
                    other)));
        Multiply(238, !(details.Weekday == DayOfWeek.Friday && details.CycleDay % 14 == 13));
        Multiply(239, details.Weekday == DayOfWeek.Friday && details.CycleDay % 14 == 13);
        bool anyAgreement = details.Roster.Keys.Any(
            other => social.EncounterTargetState(seat, other) is var state &&
            (state.AgreementFrom is not null || state.AgreementTo is not null));
        Multiply(240, social.HasTrait(seat, 25) && anyAgreement);
        Multiply(241, virtue > 1 && anyAgreement);
        if (action != 31)
        {
            Multiply(246, period == CampusPeriod.Evening && UniformReady(seat, period, details));
        }

        Multiply(
            249,
            new[]
            {
                39,
                40,
                41
            }.Any(
                type => social.HasHistoryEvent(
                    seat,
                    type,
                    null,
                    1)));
        Multiply(252, social.AiActivity(seat).Activity68 != 0);
        int traitCount = new[]
        {
            10,
            12,
            26
        }.Count(
            trait => social.HasTrait(seat, trait));
        Multiply(253, traitCount == 1);
        Multiply(254, traitCount == 2);
        if (action != 48)
        {
            Multiply(255, mood != 6);
        }

        Multiply(257, seat == details.PlayerSeat && Setting("pc_auto_mode"));
        Multiply(258, seat == details.PlayerSeat && Setting("pc_auto_mode") && OrdinaryCampusTime(period, details));
        Multiply(
            259,
            details.Roster.Keys.Count(
                other => social.EncounterTargetState(seat, other).PairCount != 0) > 4);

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
            !(details.Weekday == DayOfWeek.Saturday && details.CycleDay % 14 == 0));
    }
}
