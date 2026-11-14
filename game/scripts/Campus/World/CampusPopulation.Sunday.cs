using Godot;

public partial class CampusPopulation
{
    private const int SundaySociabilityOffset = 0x6c4;
    private const int SundayLoveAxis = 0;
    private const int SundayFriendshipAxis = 1;
    private const int SundayHighRelationshipLevel = 0;
    private const int SundayMiddleRelationshipLevel = 1;
    private const int SundayHighLoveAttraction = 10;
    private const int SundayMiddleLoveAttraction = 7;
    private const int SundayHighFriendshipAttraction = 5;
    private const int SundayMiddleFriendshipAttraction = 3;
    private const int SundayDateArrivalChance = 70;
    private CampusSocialState? _arrivalSocial;
    private Func<int>? _arrivalDraw;
    private int _arrivalPlayerRoom = (int)CampusRoom.Station;
    private readonly HashSet<int> _sundayReturnees = [];

    internal void MarkSundayDateReturn(int companion)
    {
        _sundayReturnees.Add(companion);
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
        int playerRoom,
        Vector3 playerPosition)
    {
        BeginSunday(
            social,
            draw,
            playerRoom,
            playerPosition,
            returning: true);
        // 55E4C0 uses the home-exit station anchor for marked returnees.
        foreach (int seat in _sundayReturnees)
        {
            if (!_locations.ContainsKey(seat))
            {
                continue;
            }

            var layout = _layout;
            int homeRoom = (int)CampusRoom.MaleHome + _details.Roster[seat].Gender;
            if (layout.TryStationAnchor(homeRoom, 0, out var pose))
            {
                Move(seat, (int)CampusRoom.Station, pose);
            }
        }
        // This set records pending placement only, not the native task's lifetime.
        _sundayReturnees.Clear();
    }

    internal void BeginSunday(
        CampusSocialState social,
        Func<int> draw,
        int playerRoom,
        Vector3 playerPosition,
        bool returning = false)
    {
        _arrivalSocial = social;
        _arrivalDraw = draw;
        _arrivalPlayerRoom = playerRoom;
        _morningArrivals.Clear();
        var present = new List<(int Seat, int Room)>();
        foreach (var (seat, member) in Classmates())
        {
            // 55DAA0's initial call disables the relationship/date fallback.
            bool arrives = returning && _sundayReturnees.Contains(seat);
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
                int homeRoom = (int)CampusRoom.MaleHome + member.Gender;
                _locations[seat] = new(homeRoom, Transform3D.Identity);
                _morningArrivals[seat] = (ArrivalMinimumMilliseconds + draw() % ArrivalDelayChoices) / ArrivalMillisecondsPerSecond;
            }
        }
        Place(present, playerRoom, playerPosition);
    }

    private bool SundayWantsToArrive(
        int seat,
        CampusSocialState social,
        Func<int> draw,
        bool retry,
        CampusPeriod period)
    {
        // 55DE30 reads native sociability at card+6C4, not personality.
        var member = _details.Roster[seat];
        if (member.NativeCard is not { } card)
        {
            return false;
        }

        int sociabilityOffset = RosterCard.PreviewLength(card) + SundaySociabilityOffset;
        int sociability = card[sociabilityOffset];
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
        var presentActors = _locations.Where(
            pair => pair.Value.Room is not ((int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome))
            .Select(
                pair => pair.Key);
        int[] playerSeats = _arrivalPlayerRoom is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome ? [] : [_details.PlayerSeat];
        var present = presentActors.Concat(playerSeats)
            .Distinct()
            .ToArray();
        if (present.Length == 0)
        {
            return false;
        }

        int attraction = 0;
        foreach (int other in present)
        {
            attraction += social.RelationshipLevel(seat, other, SundayLoveAxis) switch
            {
                SundayHighRelationshipLevel => SundayHighLoveAttraction,
                SundayMiddleRelationshipLevel => SundayMiddleLoveAttraction,
                _ => 0
            };
            attraction += social.RelationshipLevel(seat, other, SundayFriendshipAxis) switch
            {
                SundayHighRelationshipLevel => SundayHighFriendshipAttraction,
                SundayMiddleRelationshipLevel => SundayMiddleFriendshipAttraction,
                _ => 0
            };
        }
        if (attraction >= ArrivalLotteryTickets || SundayLottery(
            attraction,
            draw))
        {
            return true;
        }

        // 5199A0 checks either date-promise vector; this third roll is morning-only.
        return period == CampusPeriod.BeforeClass &&
            _details.Roster.Keys.Any(
                other => social.HasDatePromise(seat, other)) && SundayLottery(
                    SundayDateArrivalChance,
                    draw);
    }

    private static bool SundayLottery(int chance, Func<int> draw)
    {
        var tickets = Enumerable.Range(0, ArrivalLotteryTickets)
            .Select(
                i => i < chance)
            .ToArray();
        for (int i = 1; i < tickets.Length; i++)
        {
            int j = draw() % (i + 1);
            (tickets[i], tickets[j]) = (tickets[j], tickets[i]);
        }

        int ticket = draw() % ArrivalLotteryTickets;

        return tickets[ticket];
    }
}
