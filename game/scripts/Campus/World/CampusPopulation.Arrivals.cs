using Godot;

public partial class CampusPopulation
{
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

            var fields = card.AsSpan(RosterCard.PreviewLength(card));
            // 55ECD0: preserve precedence, including the shuffled 49/51 lottery.
            var lottery = Enumerable.Range(0, 100)
                .Select(
                    i => i > 48)
                .ToArray();
            for (int i = 1; i < lottery.Length; i++)
            {
                int j = draw() % (i + 1);
                (lottery[i], lottery[j]) = (lottery[j], lottery[i]);
            }
            int club = (uint)member.Club < _details.Clubs.Count ? member.Club : 0;
            bool absent = fields[0x6dc] != 0 && lottery[draw() % 100];
            int state = absent ? 0 : _details.Clubs[club].Category < 5 ? 1 :
                seat == 24 ? 2 : fields[0x6d9] != 0 ? 3 :
                social.RelationshipLevel(seat, _details.PlayerSeat, 0) == 0 ? 4 : 5;
            int room = state switch
            {
                1 => CampusSchedule.ClubRoom(seat, _details),
                2 => 16,
                3 => 19,
                4 => 39,
                _ => 43 + member.Gender
            };
            SchoolDay.Start(seat, state == 1 && seat != 24 ? 3 : 0, room);
            if (state == 5)
            {
                _morningArrivals[seat] = (60000 + draw() % 240001) / 1000.0;
            }

            if (room >= 40)
            {
                _locations[seat] = (room, Transform3D.Identity);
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
        int playerRoom = 39)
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
                _morningArrivals[seat] = (30000 + draw() % 30001) / 1000.0;
                continue;
            }
            // 55E800 enters station 39 through the gender-specific home anchor.
            if (!_layout.TryStationAnchor(43 + _details.Roster[seat].Gender, 0, out var pose))
            {
                continue;
            }

            _morningArrivals.Remove(seat);
            Move(seat, 39, pose);
            SetMotion(seat, false);
        }
    }
}
