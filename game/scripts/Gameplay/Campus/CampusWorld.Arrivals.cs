using Godot;
using AAReborn.Characters.Appearance;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.AI;

namespace AAReborn.Gameplay.Campus;

internal sealed partial class CampusWorld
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
    private const int MorningAbsentmindedTrait = 17;
    private const int MorningSeriousTrait = 14;
    private const int MorningLoveAxis = 0;
    private const int MorningStrongLoveLevel = 0;
    private const int PopulationPublicRoomCount = 40;
    private const int StationHomeAnchorCount = 2;

    private readonly Dictionary<int, double> _morningArrivals = [];

    internal void PlaceMorningArrival(CampusSocialState social, Func<int> draw)
    {
        _roomPoints.Clear();
        var station = PlayerLocation;
        if (details.Weekday == DayOfWeek.Sunday)
            BeginSunday(social, draw, station.Room, station.Pose.Origin);
        else
            BeginMorning(social, draw, station.Room, station.Pose.Origin);
    }

    internal void BeginMorning(
        CampusSocialState social,
        Func<int> draw,
        int playerRoomId,
        Vector3 playerPosition)
    {
        _arrivalDraw = draw;
        _morningArrivals.Clear();
        var placements = new List<Placement>();
        foreach (var (seat, member) in Classmates())
        {
            if (member.NativeCard is null)
            {
                continue;
            }

            // 55ECD0: preserve precedence, including the shuffled 49/51 lottery.
            int clubIndex = (uint)member.Club < details.Clubs.Count ? member.Club : 0;
            bool absent = false;
            if (social.HasTrait(seat, MorningAbsentmindedTrait))
            {
                var lottery = Enumerable.Range(0, ArrivalLotteryTickets)
                    .Select(ticketIndex => ticketIndex > LastMorningPresentTicket)
                    .ToArray();
                CampusRandom.Shuffle(lottery, draw);
                int ticket = draw() % ArrivalLotteryTickets;
                absent = lottery[ticket];
            }
            else
            {
                CampusRandom.ConsumeShuffleDraws(ArrivalLotteryTickets, draw);
            }
            var arrivalKind = absent ? MorningArrivalKind.Absent : details.Clubs[clubIndex].Category < PhysicalClubCategoryCount ? MorningArrivalKind.Club :
                seat == GameSession.TeacherSeat ? MorningArrivalKind.Teacher : social.HasTrait(seat, MorningSeriousTrait) ? MorningArrivalKind.Classroom :
                social.RelationshipLevel(seat, details.PlayerSeat, MorningLoveAxis) == MorningStrongLoveLevel ? MorningArrivalKind.Station : MorningArrivalKind.Late;
            int arrivalRoomId = arrivalKind switch
            {
                MorningArrivalKind.Club => CampusSchedule.ClubRoomId(seat, details),
                MorningArrivalKind.Teacher => (int)CampusRoom.StaffRoom,
                MorningArrivalKind.Classroom => (int)CampusRoom.Classroom,
                MorningArrivalKind.Station => (int)CampusRoom.Station,
                MorningArrivalKind.Absent or MorningArrivalKind.Late => (int)CampusRoom.MaleHome + member.Gender,
                _ => (int)CampusRoom.MaleHome + member.Gender
            };
            int startingOutfitIndex = arrivalKind == MorningArrivalKind.Club && seat != GameSession.TeacherSeat ? (int)WardrobeSlot.Club : (int)WardrobeSlot.Uniform;
            SchoolDay.InitializeActorState(seat, startingOutfitIndex, -1);
            if (arrivalKind == MorningArrivalKind.Late)
            {
                _morningArrivals[seat] = (LateArrivalMinimumMilliseconds + draw() % LateArrivalDelayChoices) / ArrivalMillisecondsPerSecond;
            }

            if (arrivalRoomId >= PopulationPublicRoomCount)
            {
                Enter(seat, new(arrivalRoomId, Transform3D.Identity));
            }
            else
            {
                placements.Add(new(seat, arrivalRoomId));
            }
        }
        // DEVIATION: original places each actor after rolling their arrival; now rolls arrivals first. Reason: exclude every actor being repositioned from occupancy.
        Place(placements, playerRoomId, playerPosition, draw);
    }

    internal void TickMorning(
        double delta,
        CampusPeriod period,
        DayOfWeek weekday,
        int playerRoomId = (int)CampusRoom.Station)
    {
        _arrivalPlayerRoom = playerRoomId;
        bool sunday = weekday == DayOfWeek.Sunday;
        if (delta <= 0 || (sunday ? period is not (CampusPeriod.BeforeClass or CampusPeriod.Evening) : period != CampusPeriod.BeforeClass))
        {
            return;
        }

        foreach (int pendingArrivalSeat in _morningArrivals.Keys.ToArray())
        {
            _morningArrivals[pendingArrivalSeat] -= delta;
            if (_morningArrivals[pendingArrivalSeat] > 0)
            {
                continue;
            }

            if (sunday && _arrivalSocial is { } social && _arrivalDraw is { } draw &&
                !CampusSchedule.SundayWantsToArrive(pendingArrivalSeat, social, draw, new(details, period, PresentSundaySeats)))
            {
                _morningArrivals[pendingArrivalSeat] = (ArrivalMinimumMilliseconds + draw() % ArrivalDelayChoices) / ArrivalMillisecondsPerSecond;
                continue;
            }
            int homeRoomId = (int)CampusRoom.MaleHome + details.Roster[pendingArrivalSeat].Gender;
            if (MorningStationAnchor(homeRoomId) is not { } pose)
                continue;

            _morningArrivals.Remove(pendingArrivalSeat);
            Move(pendingArrivalSeat, (int)CampusRoom.Station, pose);
            SetMotion(pendingArrivalSeat, new(false));
        }
    }

    private Transform3D? MorningStationAnchor(int homeRoomId)
    {
        // 55E800 selects among the gender-specific entrances using 5028B0's shuffle.
        var first = routes.DoorExitAnchor((int)CampusRoom.Station, homeRoomId, 0);
        var second = routes.DoorExitAnchor((int)CampusRoom.Station, homeRoomId, StationHomeAnchorCount - 1);
        if (first is null || second is null)
            return first ?? second;

        return (_arrivalDraw ?? CampusRandom.Draw)() % StationHomeAnchorCount == 0 ? second : first;
    }
}
