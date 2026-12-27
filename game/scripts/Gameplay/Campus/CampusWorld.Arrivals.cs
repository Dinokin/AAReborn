using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Class.Social;
using Godot;

namespace AAReborn.Gameplay.Campus;

internal sealed partial class CampusWorld
{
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
    private const int StationHomeAnchorCount = 2;

    private Func<int>? _arrivalDraw;
    private CampusSocialState? _arrivalSocial;

    internal void PlaceMorningArrival(CampusSocialState social, Func<int> draw)
    {
        _roomPoints.Clear();
        CampusActorLocation station = PlayerLocation;

        if (details.Weekday == DayOfWeek.Sunday)
            BeginSunday(social, draw, station.Room, station.Pose.Origin);
        else
            BeginMorning(social, draw, station.Room, station.Pose.Origin);
    }

    internal void BeginMorning(CampusSocialState social, Func<int> draw, int playerRoomId, Vector3 playerPosition)
    {
        _arrivalDraw = draw;
        _morningArrivals.Clear();
        var placements = new List<Placement>();

        foreach ((int seat, RosterMember member) in Classmates())
        {
            if (member.NativeCard is null)
                continue;

            // 55ECD0: preserve precedence, including the shuffled 49/51 lottery.
            int clubIndex = (uint)member.Club < details.Clubs.Count ? member.Club : 0;
            var absent = false;

            if (social.HasTrait(seat, MorningAbsentmindedTrait))
                absent = !ArrivalLottery(LastMorningPresentTicket + 1, draw);
            else
                CampusRandom.ConsumeShuffleDraws(ArrivalLotteryTickets, draw);

            MorningArrivalKind arrivalKind = absent ? MorningArrivalKind.Absent : details.Clubs[clubIndex].Category < PhysicalClubCategoryCount ? MorningArrivalKind.Club : seat == GameSession.TeacherSeat ? MorningArrivalKind.Teacher : social.HasTrait(seat, MorningSeriousTrait) ? MorningArrivalKind.Classroom : social.RelationshipLevel(seat, details.PlayerSeat, MorningLoveAxis) == MorningStrongLoveLevel ? MorningArrivalKind.Station : MorningArrivalKind.Late;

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
                _morningArrivals[seat] = (LateArrivalMinimumMilliseconds + draw() % LateArrivalDelayChoices) / ArrivalMillisecondsPerSecond;

            if (arrivalRoomId >= CampusRoomId.PublicRoomCount)
                Enter(seat, new CampusActorLocation(arrivalRoomId, Transform3D.Identity));
            else
                placements.Add(new Placement(seat, arrivalRoomId));
        }

        // DEVIATION: original places each actor after rolling their arrival; now rolls arrivals first. Reason: exclude every actor being repositioned from occupancy.
        Place(placements, playerRoomId, playerPosition, draw);
    }

    internal void TickMorning(double delta, CampusPeriod period, DayOfWeek weekday, int playerRoomId = (int)CampusRoom.Station)
    {
        _arrivalPlayerRoom = playerRoomId;
        bool sunday = weekday == DayOfWeek.Sunday;

        if (delta <= 0 || (sunday ? period is not (CampusPeriod.BeforeClass or CampusPeriod.Evening) : period != CampusPeriod.BeforeClass))
            return;

        Span<int> seats = stackalloc int[_morningArrivals.Count];
        var count = 0;

        foreach (int seat in _morningArrivals.Keys)
            seats[count++] = seat;

        foreach (int pendingArrivalSeat in seats)
        {
            _morningArrivals[pendingArrivalSeat] -= delta;

            if (_morningArrivals[pendingArrivalSeat] > 0)
                continue;

            if (sunday && _arrivalSocial is { } social && _arrivalDraw is { } draw && !SundayWantsToArrive(pendingArrivalSeat, social, draw, period))
            {
                _morningArrivals[pendingArrivalSeat] = (ArrivalMinimumMilliseconds + draw() % ArrivalDelayChoices) / ArrivalMillisecondsPerSecond;

                continue;
            }

            int homeRoomId = (int)CampusRoom.MaleHome + details.Roster[pendingArrivalSeat].Gender;

            if (MorningStationAnchor(homeRoomId) is not { } pose)
                continue;

            _morningArrivals.Remove(pendingArrivalSeat);
            Move(pendingArrivalSeat, (int)CampusRoom.Station, pose);
            SetMotion(pendingArrivalSeat, new CampusActorMotion(false));
        }
    }

    private static bool ArrivalLottery(int chance, Func<int> draw)
    {
        Span<bool> tickets = stackalloc bool[ArrivalLotteryTickets];

        for (var index = 0; index < tickets.Length; index++)
            tickets[index] = index < chance;

        CampusRandom.ShuffleSpan(tickets, draw);

        int ticket = draw() % ArrivalLotteryTickets;

        return tickets[ticket];
    }

    private Transform3D? MorningStationAnchor(int homeRoomId)
    {
        // 55E800 selects among the gender-specific entrances using 5028B0's shuffle.
        Transform3D? first = routes.DoorExitAnchor((int)CampusRoom.Station, homeRoomId, 0);
        Transform3D? second = routes.DoorExitAnchor((int)CampusRoom.Station, homeRoomId, StationHomeAnchorCount - 1);

        if (first is null || second is null)
            return first ?? second;

        return (_arrivalDraw ?? CampusRandom.Draw)() % StationHomeAnchorCount == 0 ? second : first;
    }

    private enum MorningArrivalKind
    {
        Absent = 0,
        Club = 1,
        Teacher = 2,
        Classroom = 3,
        Station = 4,
        Late = 5
    }
}