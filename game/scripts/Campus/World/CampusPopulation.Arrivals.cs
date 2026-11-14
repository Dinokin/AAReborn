using Godot;

public partial class CampusPopulation
{
    private enum MorningArrivalKind
    {
        Absent = 0,
        Club = 1,
        Teacher = 2,
        Classroom = 3,
        Station = 4,
        Late = 5
    }

    private const int ArrivalMinimumMilliseconds = 30000;
    private const int ArrivalDelayChoices = 30001;
    private const double ArrivalMillisecondsPerSecond = 1000.0;
    private const int LateArrivalMinimumMilliseconds = 60000;
    private const int LateArrivalDelayChoices = 240001;
    private const int ArrivalLotteryTickets = 100;
    private const int LastMorningPresentTicket = 48;
    private const int PhysicalClubCategoryCount = 5;
    private const int MorningAbsenceTraitOffset = 0x6dc;
    private const int MorningClassroomTraitOffset = 0x6d9;
    private const int MorningLoveAxis = 0;
    private const int MorningStrongLoveLevel = 0;
    private const int PopulationPublicRoomCount = 40;

    private readonly Dictionary<int, double> _morningArrivals = [];

    internal void BeginMorning(
        CampusSocialState social,
        Func<int> draw,
        int playerRoom,
        Vector3 playerPosition)
    {
        _morningArrivals.Clear();
        var placements = new List<(int Seat, int Room)>();
        foreach (var (seat, member) in Classmates())
        {
            if (member.NativeCard is not { } card)
            {
                continue;
            }

            int previewLength = RosterCard.PreviewLength(card);
            var fields = card.AsSpan(previewLength);
            // 55ECD0: preserve precedence, including the shuffled 49/51 lottery.
            var lottery = Enumerable.Range(0, ArrivalLotteryTickets)
                .Select(
                    i => i > LastMorningPresentTicket)
                .ToArray();
            for (int i = 1; i < lottery.Length; i++)
            {
                int j = draw() % (i + 1);
                (lottery[i], lottery[j]) = (lottery[j], lottery[i]);
            }
            int club = (uint)member.Club < _details.Clubs.Count ? member.Club : 0;
            bool absent = false;
            if (fields[MorningAbsenceTraitOffset] != 0)
            {
                var tickets = lottery;
                int ticket = draw() % ArrivalLotteryTickets;
                absent = tickets[ticket];
            }
            var state = absent ? MorningArrivalKind.Absent : _details.Clubs[club].Category < PhysicalClubCategoryCount ? MorningArrivalKind.Club :
                seat == ClassSaves.TeacherSeat ? MorningArrivalKind.Teacher : fields[MorningClassroomTraitOffset] != 0 ? MorningArrivalKind.Classroom :
                social.RelationshipLevel(seat, _details.PlayerSeat, MorningLoveAxis) == MorningStrongLoveLevel ? MorningArrivalKind.Station : MorningArrivalKind.Late;
            int room = state switch
            {
                MorningArrivalKind.Club => CampusSchedule.ClubRoom(seat, _details),
                MorningArrivalKind.Teacher => (int)CampusRoom.StaffRoom,
                MorningArrivalKind.Classroom => (int)CampusRoom.Classroom,
                MorningArrivalKind.Station => (int)CampusRoom.Station,
                MorningArrivalKind.Absent or MorningArrivalKind.Late => (int)CampusRoom.MaleHome + member.Gender,
                _ => (int)CampusRoom.MaleHome + member.Gender
            };
            global::CampusSchoolDay receiverSchoolDay = SchoolDay;
            int computedSeat = seat;
            int computedOutfit = state == MorningArrivalKind.Club && seat != ClassSaves.TeacherSeat ? (int)WardrobeSlot.Club : (int)WardrobeSlot.Uniform;
            receiverSchoolDay.Start(computedSeat, computedOutfit, room);
            if (state == MorningArrivalKind.Late)
            {
                _morningArrivals[seat] = (LateArrivalMinimumMilliseconds + draw() % LateArrivalDelayChoices) / ArrivalMillisecondsPerSecond;
            }

            if (room >= PopulationPublicRoomCount)
            {
                _locations[seat] = new(room, Transform3D.Identity);
            }
            else
            {
                placements.Add((seat, room));
            }
        }
        Place(placements, playerRoom, playerPosition);
    }

    internal void TickMorning(
        double delta,
        CampusPeriod period,
        DayOfWeek weekday,
        int playerRoom = (int)CampusRoom.Station)
    {
        _arrivalPlayerRoom = playerRoom;
        bool sunday = weekday == DayOfWeek.Sunday;
        if (delta <= 0 || (sunday ? period is not (CampusPeriod.BeforeClass or CampusPeriod.Evening) : period != CampusPeriod.BeforeClass))
        {
            return;
        }

        foreach (int seat in _morningArrivals.Keys.ToArray())
        {
            _morningArrivals[seat] -= delta;
            if (_morningArrivals[seat] > 0)
            {
                continue;
            }

            if (sunday && _arrivalSocial is { } social && _arrivalDraw is { } draw &&
                !SundayWantsToArrive(
                    seat,
                    social,
                    draw,
                    retry: true,
                    period))
            {
                _morningArrivals[seat] = (ArrivalMinimumMilliseconds + draw() % ArrivalDelayChoices) / ArrivalMillisecondsPerSecond;
                continue;
            }
            // 55E800 enters station 39 through the gender-specific home anchor.
            var layout = _layout;
            int homeRoom = (int)CampusRoom.MaleHome + _details.Roster[seat].Gender;
            if (!layout.TryStationAnchor(homeRoom, 0, out var pose))
            {
                continue;
            }

            _morningArrivals.Remove(seat);
            Move(seat, (int)CampusRoom.Station, pose);
            SetMotion(seat, false);
        }
    }
}
