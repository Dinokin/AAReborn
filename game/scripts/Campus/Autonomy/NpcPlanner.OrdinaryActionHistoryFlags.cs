internal sealed partial class NpcPlanner
{
    private void EmitOrdinaryActionHistoryFlags(
        SortedSet<int> flags,
        int seat,
        int room,
        CampusPeriod period,
        ClassData details,
        CampusSocialState social)
    {
        var roster = details.Roster.Keys;
        var lovers = roster.Where(
            other => social.HasLover(seat, other)).ToArray();
        int virtue = social.Virtue(seat);
        Multiply(16, details.Roster[seat].Gender != 0 && virtue > 2 && social.CycleRisk(seat, details.CycleDay) == 2);
        bool closeReserved = social.OrdinaryReservedSeats(seat).Any(
            other => Affinity(seat, other, social) < 2);
        Multiply(14, social.HasOutgoingRoomReservation(seat) && closeReserved);
        Multiply(15, social.HasOutgoingRoomReservation(seat) && !closeReserved);
        bool strongDate = roster.Any(
            other => social.HasDatePromise(seat, other) && Affinity(seat, other, social) == 0);
        Multiply(17, strongDate);
        Multiply(
            18,
            roster.Any(
                other => social.HasDatePromise(seat, other)) && !strongDate);
        Multiply(
            72,
            social.HasTrait(seat, 25) && lovers.Any(
                other => social.RelationshipLevel(seat, other, 2) > 1 && social.RelationshipLevel(seat, other, 3) > 1));
        Multiply(87, !social.HasTrait(seat, 31) && social.HasDailyReceived(seat, 33));
        Multiply(89, social.HasTrait(seat, 33));
        Multiply(
            90,
            social.HasTrait(seat, 33) && lovers.Any(
                other => social.EncounterTargetState(seat, other) is var pair && pair.PairCount != 0 && pair.ContactCount != 0));
        Multiply(
            146,
            period == CampusPeriod.BeforeClass && social.History(seat, 44).Any(
                entry => entry.Class == 3 && entry.Value == 3));
        Multiply(
            147,
            period == CampusPeriod.Lunch && social.History(seat, 44).Any(
                entry => entry.Class == 3 && entry.Value == 5));
        // 57D163 pushes literal tuple seat7 to51C970.
        Multiply(
            148,
            period == CampusPeriod.BeforeClubs && social.History(seat, 44).Any(
                entry => entry.Class == 3 && entry.Matches(7)));
        Multiply(
            155,
            roster.Any(
                other => roster.Count(
                    third => social.HasLover(other, third)) > 1));
        Multiply(
            158,
            roster.Any(
                other => other != seat && social.RelationshipLevel(seat, other, 1) == 0 && social.History(other, 30).Any(
                    entry =>
            entry.Value == 1 && entry.Seats.Length >= 2 && entry.Seats[0] != seat && entry.Seats[1] != seat)));
        Multiply(161, social.OrdinaryAssessmentGrade(seat, 0) is >= 0 and < 3);
        Multiply(
            163,
            lovers.Any(
                other => social.RelationshipLevel(seat, other, 0) == 2 && social.RelationshipLevel(seat, other, 1) == 2));
        Multiply(
            164,
            roster.Any(
                other => social.RelationshipLevel(seat, other, 0) == 0 && !roster.Any(
                    third => social.HasLover(other, third))));
        // 577DA0: EAX is current room, ECX is seat, stack argument is gender.
        int gender = details.Roster[seat].Gender;
        Multiply(169, room == 39 || seat < 24 && (room is 2 or 29 || room == 20 + gender || room == 6 + gender) || seat == 24 && room == 35);
        Multiply(
            174,
            social.History(seat, 7).Any(
                entry => entry.Class < 3 && entry.Seats.Take(2).Any(
                    other => social.HasLover(seat, other))));
        Multiply(176, social.IntroductionPopularityTier(seat) < 2);
        Multiply(
            177,
            roster.Any(
                other => social.RelationshipLevel(seat, other, 0) == 0 && social.HasHistoryEvent(
                    other,
                    8,
                    null,
                    1,
                    seat)));
        Multiply(
            178,
            social.History(seat, 8).Any(
                entry => entry.Kind == 8 && entry.Class < 2 && entry.Seats.Length > 0 && social.RelationshipLevel(seat, entry.Seats[0], 0) == 0));
        Multiply(
            179,
            social.History(seat, 7).Any(
                entry => entry.Kind == 7 && entry.Class < 3 && entry.Seats.Length >= 2 && entry.Seats[1] != seat &&
            entry.Seats.Take(2).Any(
                other => social.HasLover(seat, other))));
        Multiply(181, !social.HasOutgoingRoomReservation(seat));
        Multiply(182, social.HasNpcRoomReservation(seat, room));
        Multiply(
            200,
            social.History(seat, 47).Any(
                entry => entry.Class == 0 && entry.Value > 199));
        Multiply(192, social.HasHistoryEvent(
            seat,
            53,
            null,
            1));
        Multiply(
            199,
            social.History(seat, 47)
                .Where(
                    entry => entry.Class < 3)
                .Sum(
                    entry => entry.Value) > 299);
        Multiply(202, !OrdinaryCampusTime(period, details));
        Multiply(209, social.HasTrait(seat, 25) && lovers.Length != 0);
        Multiply(215, social.HasHistoryEvent(
            seat,
            72,
            null,
            2,
            seat,
            details.PlayerSeat));
        Multiply(216, virtue == 1 && lovers.Length > 3);
        Multiply(217, virtue == 2 && lovers.Length > 1);
        Multiply(218, virtue == 3 && lovers.Length > 1);
        Multiply(219, virtue == 4 && lovers.Length != 0);
        Multiply(220, social.HasTrait(seat, 25) && lovers.Length >= 2);
        Multiply(221, virtue >= 3 && lovers.Length >= 2);
        Multiply(
            222,
            lovers.Length == 0 && roster.Count(
                other => roster.Any(
                    third => social.HasLover(other, third))) > 9);
        Multiply(
            223,
            lovers.Any(
                other => !social.HasHistorySeat(
                    seat,
                    4,
                    int.MaxValue,
                    other)));
        Multiply(
            224,
            lovers.Any(
                other => social.EncounterTargetState(seat, other).PairCount == 0));
        Multiply(
            225,
            lovers.Any(
                other => !DailyAccepted(other, 45)));
        Multiply(
            226,
            lovers.Any(
                other => !DailyAccepted(other, 46) && !DailyAccepted(other, 70) && !new[]
                {
                    84,
                    85,
                    86
                }.Any(
                    id => DailyPresent(other, id))));
        Multiply(
            227,
            lovers.Any(
                other => !DailyAccepted(other, 47)));
        Multiply(
            228,
            lovers.Any(
                other => social.EncounterTargetState(seat, other).ContactCount == 0));
        Multiply(
            229,
            lovers.Any(
                other => !PeriodAccepted(other, 45) && !PeriodAccepted(other, 46) && !PeriodAccepted(other, 47) && !PeriodAccepted(other, 70) &&
            !new[]
            {
                84,
                85,
                86
            }.Any(
                id => social.HasRecentAction(seat, other, id) || social.HasRecentAction(other, seat, id))));
        Multiply(
            230,
            period == CampusPeriod.Evening && roster.Any(
                other => social.EncounterTargetState(seat, other) is var pair && pair.PairCount != 0 && pair.ContactCount == 0));
        Multiply(
            231,
            period == CampusPeriod.Evening && social.HasTrait(seat, 13) && !roster.Any(
                other => social.EncounterTargetState(seat, other).ContactCount != 0));
        Multiply(
            232,
            roster.Any(
                other => social.HasRecentAction(seat, other, 67) || social.HasRecentAction(other, seat, 67)));
        Multiply(
            237,
            social.HasTrait(seat, 5) && !roster.Any(
                other => social.RelationshipLevel(seat, other, 0) == 0));
        Multiply(
            250,
            social.History(seat, 47).Any(
                entry => entry.Class < 2 && entry.RuntimeValue == 1));
        Multiply(
            251,
            !roster.Any(
                other => social.HasOpinionFlag(seat, other, 7)));

        bool DailyAccepted(int other, int action)
        {
            return social.DailyConversation(seat, other, action).Acceptances != 0 || social.DailyConversation(other, seat, action).Acceptances != 0;
        }

        bool DailyPresent(int other, int action)
        {
            return social.DailyConversation(seat, other, action).Total != 0 || social.DailyConversation(other, seat, action).Total != 0;
        }

        bool PeriodAccepted(int other, int action)
        {
            return social.RecentAcceptances(seat, other, action) != 0 || social.RecentAcceptances(other, seat, action) != 0;
        }

        void Multiply(int row, bool enabled)
        {
            Flag(flags, row, enabled);
        }
    }
}
