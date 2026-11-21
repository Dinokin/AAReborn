using Godot;

public partial class CampusPopulation
{
    private const int SundayLoveAxis = 0;
    private const int SundayLikeAxis = 1;
    private const int SundayHighRelationshipLevel = 0;
    private const int SundayMiddleRelationshipLevel = 1;
    private const int SundayStrongLoveTickets = 10;
    private const int SundayModerateLoveTickets = 7;
    private const int SundayStrongLikeTickets = 5;
    private const int SundayModerateLikeTickets = 3;
    private const int SundayDateArrivalChance = 70;
    private CampusSocialState? _arrivalSocial;
    private Func<int>? _arrivalDraw;
    private int _arrivalPlayerRoom = (int)CampusRoom.Station;
    private readonly Dictionary<int, int> _sundayReturnees = [];

    internal void MarkSundayDateReturn(int seat, int stationVariant = 0)
    {
        _sundayReturnees[seat] = stationVariant;
    }

    internal Transform3D? SundayDateStationPose(int seat)
    {
        int home = (int)CampusRoom.MaleHome + _details.Roster[seat].Gender;

        return _layout.DoorExitAnchor((int)CampusRoom.Station, home, _sundayReturnees.GetValueOrDefault(seat));
    }

    internal bool HasSundayDateReturn
    {
        get
        {
            return _sundayReturnees.Count != 0;
        }
    }

    internal void BeginSundayEvening(
        CampusSocialState social,
        Func<int> draw,
        int playerRoomId,
        Vector3 playerPosition)
    {
        BeginSunday(
            social,
            draw,
            playerRoomId,
            playerPosition,
            returning: true);
        // 55E4C0 uses the home-exit station anchor for marked returnees.
        foreach (int returningSeat in _sundayReturnees.Keys)
        {
            if (_world.Locations.ContainsKey(returningSeat) && SundayDateStationPose(returningSeat) is { } pose)
                Move(returningSeat, (int)CampusRoom.Station, pose);
        }
        // This set records pending placement only, not the native task's lifetime.
        _sundayReturnees.Clear();
    }

    internal void BeginSunday(
        CampusSocialState social,
        Func<int> draw,
        int playerRoomId,
        Vector3 playerPosition,
        bool returning = false)
    {
        _arrivalSocial = social;
        _arrivalDraw = draw;
        _arrivalPlayerRoom = playerRoomId;
        _morningArrivals.Clear();
        var present = new List<(int Seat, int Room)>();
        foreach (var (seat, member) in Classmates())
        {
            // 55DAA0's initial call disables the relationship/date fallback.
            bool arrives = returning && _sundayReturnees.ContainsKey(seat);
            if (!arrives)
            {
                CampusPeriod arrivalPeriod = returning ? CampusPeriod.Evening : CampusPeriod.BeforeClass;
                arrives = SundayWantsToArrive(
                    seat,
                    social,
                    draw,
                    retry: false,
                    arrivalPeriod);
            }
            if (arrives)
            {
                present.Add((seat, (int)CampusRoom.Station));
            }
            else
            {
                int homeRoomId = (int)CampusRoom.MaleHome + member.Gender;
                _world.PlaceTemporarily(seat, new(homeRoomId, Transform3D.Identity));
                _morningArrivals[seat] = (ArrivalMinimumMilliseconds + draw() % ArrivalDelayChoices) / ArrivalMillisecondsPerSecond;
            }
        }
        _world.Place(present, playerRoomId, playerPosition, draw);
    }

    private bool SundayWantsToArrive(
        int actorSeat,
        CampusSocialState social,
        Func<int> draw,
        bool retry,
        CampusPeriod period)
    {
        // 55DE30 reads native 6C4; the social actor maps serialized sociability at 69B.
        var member = _details.Roster[actorSeat];
        if (member.NativeCard is null)
        {
            return false;
        }

        int sociability = social.Sociability(actorSeat);
        int[] rates = [10, 25, 40, 55, 70];
        if ((uint)sociability >= rates.Length)
        {
            return false;
        }

        if (SundayLottery(
            rates[sociability],
            draw))
        {
            return true;
        }

        if (!retry)
        {
            return false;
        }
        // 55F2C0 includes all activities outside homes 43/44, including the PC.
        var presentActorSeats = _world.Locations.Where(
            pair => pair.Value.Room is not ((int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome))
            .Select(
                pair => pair.Key);
        int[] presentPlayerSeats = _arrivalPlayerRoom is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome ? [] : [_details.PlayerSeat];
        var present = presentActorSeats.Concat(presentPlayerSeats)
            .Distinct()
            .ToArray();
        if (present.Length == 0)
        {
            return false;
        }

        int arrivalTicketCount = 0;
        foreach (int presentSeat in present)
        {
            arrivalTicketCount += social.RelationshipLevel(actorSeat, presentSeat, SundayLoveAxis) switch
            {
                SundayHighRelationshipLevel => SundayStrongLoveTickets,
                SundayMiddleRelationshipLevel => SundayModerateLoveTickets,
                _ => 0
            };
            arrivalTicketCount += social.RelationshipLevel(actorSeat, presentSeat, SundayLikeAxis) switch
            {
                SundayHighRelationshipLevel => SundayStrongLikeTickets,
                SundayMiddleRelationshipLevel => SundayModerateLikeTickets,
                _ => 0
            };
        }
        if (arrivalTicketCount >= ArrivalLotteryTickets || SundayLottery(
            arrivalTicketCount,
            draw))
        {
            return true;
        }

        // 5199A0 checks either date-promise vector; this third roll is morning-only.
        return period == CampusPeriod.BeforeClass &&
            _details.Roster.Keys.Any(
                datePartnerSeat => social.HasDatePromise(actorSeat, datePartnerSeat)) && SundayLottery(
                    SundayDateArrivalChance,
                    draw);
    }

    private static bool SundayLottery(int chance, Func<int> draw)
    {
        var tickets = Enumerable.Range(0, ArrivalLotteryTickets)
            .Select(
                ticketIndex => ticketIndex < chance)
            .ToArray();
        for (int shuffleIndex = 1; shuffleIndex < tickets.Length; shuffleIndex++)
        {
            int swapIndex = draw() % (shuffleIndex + 1);
            (tickets[shuffleIndex], tickets[swapIndex]) = (tickets[swapIndex], tickets[shuffleIndex]);
        }

        int ticket = draw() % ArrivalLotteryTickets;

        return tickets[ticket];
    }
}
