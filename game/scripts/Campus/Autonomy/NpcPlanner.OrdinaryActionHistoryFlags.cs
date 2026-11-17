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
        const int cyclePhase = 2;
        const int scheduleHistoryType = 44;
        const int conversationHistoryType = 30;
        const int witnessHistoryType = 7;
        const int otherWitnessHistoryType = 8;
        const int compatibilityHistoryType = 47;
        const int reactionHistoryType = 53;
        const int specialHistoryType = 72;
        const int kissHistoryType = 4;
        const int scheduleHistoryClass = 3;
        const int beforeClassHistoryValue = 3;
        const int lunchHistoryValue = 5;
        const int beforeClubsTupleSeat = 7;
        const int historyMaximumClassExclusive = 3;
        const int shortHistoryMaximumClassExclusive = 2;
        const int pairSeatCount = 2;
        const int assessmentGradeMaximumExclusive = 3;
        const int lowPopularityMaximumExclusive = 2;
        const int compatibilityValueThreshold = 199;
        const int compatibilitySumThreshold = 299;
        const int firstLoverCountThreshold = 3;
        const int noLoverRosterCountThreshold = 9;
        const int acceptedAction70 = 70;
        const int recentAction67 = 67;
        const int concernOpinionOffset = 7;
        var roster = details.Roster.Keys;
        var lovers = Enumerable.Range(0, ClassSaves.SeatCount).Where(
            other => social.OrdinaryLoverFlag(seat, other) != 0).ToArray();
        int virtue = social.Virtue(seat);
        bool row16Applies = details.Roster[seat].Gender != 0 && virtue > 2 && social.CycleRisk(seat, details.CycleDay) == cyclePhase;

        Multiply(16, row16Applies);
        bool closeReserved = social.OrdinaryReservedSeats(seat).Any(
            other => Affinity(seat, other, social) < 2);
        bool row14Applies = social.HasOutgoingRoomReservation(seat) && closeReserved;

        Multiply(14, row14Applies);
        bool row15Applies = social.HasOutgoingRoomReservation(seat) && !closeReserved;

        Multiply(15, row15Applies);
        bool strongDate = roster.Any(
            other => social.HasDatePromise(seat, other) && Affinity(seat, other, social) == 0);
        Multiply(17, strongDate);
        bool row18Applies = roster.Any(
            other => social.HasDatePromise(seat, other)) && !strongDate;

        Multiply(18, row18Applies);
        bool row72Applies = social.HasTrait(seat, 25) && lovers.Any(
            other => social.OrdinaryMatrixLevel(seat, other, 2) > 1 && social.OrdinaryMatrixLevel(seat, other, 3) > 1);

        Multiply(72, row72Applies);
        bool row87Applies = !social.HasTrait(seat, 31) && social.HasDailyReceived(seat, (int)CampusAction.Insult);

        Multiply(87, row87Applies);
        bool row89Applies = social.HasTrait(seat, 33);

        Multiply(89, row89Applies);
        bool row90Applies = social.HasTrait(seat, 33) && lovers.Any(
            other => social.EncounterTargetState(seat, other) is var pair && pair.PairCount != 0 && pair.ContactCount != 0);

        Multiply(90, row90Applies);
        bool row146Applies = period == CampusPeriod.BeforeClass && social.History(seat, scheduleHistoryType).Any(
            entry => entry.Class == scheduleHistoryClass && entry.Value == beforeClassHistoryValue);

        Multiply(146, row146Applies);
        bool row147Applies = period == CampusPeriod.Lunch && social.History(seat, scheduleHistoryType).Any(
            entry => entry.Class == scheduleHistoryClass && entry.Value == lunchHistoryValue);

        Multiply(147, row147Applies);
        // 57D163 pushes literal tuple seat7 to51C970.
        bool row148Applies = period == CampusPeriod.BeforeClubs && social.History(seat, scheduleHistoryType).Any(
            entry => entry.Class == scheduleHistoryClass && entry.Matches(beforeClubsTupleSeat));

        Multiply(148, row148Applies);
        bool row155Applies = roster.Any(
            other => roster.Count(
                third => social.HasLover(other, third)) > 1);

        Multiply(155, row155Applies);
        bool row158Applies = roster.Any(
            other => other != seat && social.RelationshipLevel(seat, other, 1) == 0 && social.History(other, conversationHistoryType).Any(
                entry =>
            entry.Value == 1 && entry.Seats.Length >= pairSeatCount && entry.Seats[0] != seat && entry.Seats[1] != seat));

        Multiply(158, row158Applies);
        bool row161Applies = social.OrdinaryAssessmentGrade(seat, 0) is >= 0 and < assessmentGradeMaximumExclusive;

        Multiply(161, row161Applies);
        bool row163Applies = lovers.Any(
            other => social.OrdinaryMatrixLevel(seat, other, 0) == 2 && social.OrdinaryMatrixLevel(seat, other, 1) == 2);

        Multiply(163, row163Applies);
        bool row164Applies = roster.Any(
            other => social.RelationshipLevel(seat, other, 0) == 0 && !roster.Any(
                third => social.HasLover(other, third)));

        Multiply(164, row164Applies);
        // 577DA0: EAX is current room, ECX is seat, stack argument is gender.
        int gender = details.Roster[seat].Gender;
        bool row169Applies = room == (int)CampusRoom.Station || seat < ClassSaves.TeacherSeat && (room is (int)CampusRoom.GymnasiumFront or (int)CampusRoom.AthleticField || room == (int)CampusRoom.MaleRestroom + gender || room == (int)CampusRoom.MaleShower + gender) || seat == ClassSaves.TeacherSeat && room == (int)CampusRoom.JapaneseStyleRoom;

        Multiply(169, row169Applies);
        bool row174Applies = social.History(seat, witnessHistoryType).Any(
            entry => entry.Class < historyMaximumClassExclusive && entry.Seats.Take(pairSeatCount).Any(
                other => social.HasLover(seat, other)));

        Multiply(174, row174Applies);
        bool row176Applies = social.IntroductionPopularityTier(seat) < lowPopularityMaximumExclusive;

        Multiply(176, row176Applies);
        bool row177Applies = roster.Any(
            other => social.RelationshipLevel(seat, other, 0) == 0 && social.HasHistoryEvent(
                other,
                otherWitnessHistoryType,
                null,
                1,
                seat));

        Multiply(177, row177Applies);
        bool row178Applies = social.History(seat, otherWitnessHistoryType).Any(
            entry => entry.Kind == otherWitnessHistoryType && entry.Class < shortHistoryMaximumClassExclusive && entry.Seats.Length > 0 && social.RelationshipLevel(seat, entry.Seats[0], 0) == 0);

        Multiply(178, row178Applies);
        bool row179Applies = social.History(seat, witnessHistoryType).Any(
            entry => entry.Kind == witnessHistoryType && entry.Class < historyMaximumClassExclusive && entry.Seats.Length >= pairSeatCount && entry.Seats[1] != seat &&
            entry.Seats.Take(pairSeatCount).Any(
                other => social.HasLover(seat, other)));

        Multiply(179, row179Applies);
        bool row181Applies = !social.HasOutgoingRoomReservation(seat);

        Multiply(181, row181Applies);
        bool row182Applies = social.HasNpcRoomReservation(seat, room);

        Multiply(182, row182Applies);
        bool row200Applies = social.History(seat, compatibilityHistoryType).Any(
            entry => entry.Class == 0 && entry.Value > compatibilityValueThreshold);

        Multiply(200, row200Applies);
        bool row192Applies = social.HasHistoryEvent(
            seat,
            reactionHistoryType,
            null,
            1);

        Multiply(192, row192Applies);
        bool row199Applies = social.History(seat, compatibilityHistoryType)
                .Where(
                    entry => entry.Class < historyMaximumClassExclusive)
                .Sum(
                    entry => entry.Value) > compatibilitySumThreshold;

        Multiply(199, row199Applies);
        bool row202Applies = !OrdinaryCampusTime(period, details);

        Multiply(202, row202Applies);
        bool row209Applies = social.HasTrait(seat, 25) && lovers.Length != 0;

        Multiply(209, row209Applies);
        bool row215Applies = social.HasHistoryEvent(
            seat,
            specialHistoryType,
            null,
            2,
            seat,
            details.PlayerSeat);

        Multiply(215, row215Applies);
        bool row216Applies = virtue == 1 && lovers.Length > firstLoverCountThreshold;

        Multiply(216, row216Applies);
        bool row217Applies = virtue == 2 && lovers.Length > 1;

        Multiply(217, row217Applies);
        bool row218Applies = virtue == 3 && lovers.Length > 1;

        Multiply(218, row218Applies);
        bool row219Applies = virtue == 4 && lovers.Length != 0;

        Multiply(219, row219Applies);
        bool row220Applies = social.HasTrait(seat, 25) && lovers.Length >= 2;

        Multiply(220, row220Applies);
        bool row221Applies = virtue >= 3 && lovers.Length >= 2;

        Multiply(221, row221Applies);
        bool row222Applies = lovers.Length == 0 && roster.Count(
            other => roster.Any(
                third => social.HasLover(other, third))) > noLoverRosterCountThreshold;

        Multiply(222, row222Applies);
        bool row223Applies = lovers.Any(
            other => !social.HasHistorySeat(
                seat,
                kissHistoryType,
                int.MaxValue,
                other));

        Multiply(223, row223Applies);
        bool row224Applies = lovers.Any(
            other => social.EncounterTargetState(seat, other).PairCount == 0);

        Multiply(224, row224Applies);
        bool row225Applies = lovers.Any(
            other => !DailyAccepted(other, (int)CampusAction.Hug));

        Multiply(225, row225Applies);
        bool row226Applies = lovers.Any(
            other => !DailyAccepted(other, (int)CampusAction.Kiss) && !DailyAccepted(other, acceptedAction70) && !new[]
                {
                    PlannerGoodMorningKissAction,
                    PlannerGoodbyeKissAction,
                    PlannerUnpromptedKissAction
                }.Any(
                    id => DailyPresent(other, id)));

        Multiply(226, row226Applies);
        bool row227Applies = lovers.Any(
            other => !DailyAccepted(other, (int)CampusAction.Touch));

        Multiply(227, row227Applies);
        bool row228Applies = lovers.Any(
            other => social.EncounterTargetState(seat, other).ContactCount == 0);

        Multiply(228, row228Applies);
        bool row229Applies = lovers.Any(
            other => !PeriodAccepted(other, (int)CampusAction.Hug) && !PeriodAccepted(other, (int)CampusAction.Kiss) && !PeriodAccepted(other, (int)CampusAction.Touch) && !PeriodAccepted(other, acceptedAction70) &&
            !new[]
            {
                PlannerGoodMorningKissAction,
                PlannerGoodbyeKissAction,
                PlannerUnpromptedKissAction
            }.Any(
                id => social.HasRecentAction(seat, other, id) || social.HasRecentAction(other, seat, id)));

        Multiply(229, row229Applies);
        bool row230Applies = period == CampusPeriod.Evening && roster.Any(
            other => social.EncounterTargetState(seat, other) is var pair && pair.PairCount != 0 && pair.ContactCount == 0);

        Multiply(230, row230Applies);
        bool row231Applies = period == CampusPeriod.Evening && social.HasTrait(seat, 13) && !roster.Any(
            other => social.EncounterTargetState(seat, other).ContactCount != 0);

        Multiply(231, row231Applies);
        bool row232Applies = roster.Any(
            other => social.HasRecentAction(seat, other, recentAction67) || social.HasRecentAction(other, seat, recentAction67));

        Multiply(232, row232Applies);
        bool row237Applies = social.HasTrait(seat, 5) && !Enumerable.Range(0, ClassSaves.SeatCount).Any(
            other => social.OrdinaryMatrixLevel(seat, other, 0) == 0);

        Multiply(237, row237Applies);
        bool row250Applies = social.History(seat, compatibilityHistoryType).Any(
            entry => entry.Class < shortHistoryMaximumClassExclusive && entry.RuntimeValue == 1);

        Multiply(250, row250Applies);
        bool row251Applies = !roster.Any(
            other => social.HasOpinionFlag(seat, other, concernOpinionOffset));

        Multiply(251, row251Applies);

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
