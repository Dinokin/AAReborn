using Godot;

public partial class CampusPopulation
{
    private CampusSocialState? _arrivalSocial;
    private Func<int>? _arrivalDraw;
    private int _arrivalPlayerRoom = 39;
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
            if (_locations.ContainsKey(seat) && _layout.TryStationAnchor(43 + _details.Roster[seat].Gender, 0, out var pose))
            {
                Move(seat, 39, pose);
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
            if ((returning && _sundayReturnees.Contains(seat)) ||
                SundayWantsToArrive(
                    seat,
                    social,
                    draw,
                    retry: false,
                    returning ? CampusPeriod.Evening : CampusPeriod.BeforeClass))
            {
                present.Add((seat, 39));
            }
            else
            {
                _locations[seat] = (43 + member.Gender, Transform3D.Identity);
                _morningArrivals[seat] = (30000 + draw() % 30001) / 1000.0;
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

        int sociability = card[RosterCard.PreviewLength(card) + 0x6c4];
        int[] rates = [10, 25, 40, 55, 70];
        if ((uint)sociability >= rates.Length)
        {
            return false;
        }

        if (SundayLottery(rates[sociability], draw))
        {
            return true;
        }

        if (!retry)
        {
            return false;
        }
        // 55F2C0 includes all activities outside homes 43/44, including the PC.
        var present = _locations.Where(
            pair => pair.Value.Room is not (43 or 44))
            .Select(
                pair => pair.Key)
            .Concat(_arrivalPlayerRoom is 43 or 44 ? Array.Empty<int>() : new[]
            {
                _details.PlayerSeat
            })
            .Distinct()
            .ToArray();
        if (present.Length == 0)
        {
            return false;
        }

        int attraction = 0;
        foreach (int other in present)
        {
            attraction += social.RelationshipLevel(seat, other, 0) switch
            {
                0 => 10,
                1 => 7,
                _ => 0
            };
            attraction += social.RelationshipLevel(seat, other, 1) switch
            {
                0 => 5,
                1 => 3,
                _ => 0
            };
        }
        if (attraction >= 100 || SundayLottery(attraction, draw))
        {
            return true;
        }

        // 5199A0 checks either date-promise vector; this third roll is morning-only.
        return period == CampusPeriod.BeforeClass &&
            _details.Roster.Keys.Any(
                other => social.HasDatePromise(seat, other)) && SundayLottery(70, draw);
    }

    private static bool SundayLottery(int chance, Func<int> draw)
    {
        var tickets = Enumerable.Range(0, 100)
            .Select(
                i => i < chance)
            .ToArray();
        for (int i = 1; i < tickets.Length; i++)
        {
            int j = draw() % (i + 1);
            (tickets[i], tickets[j]) = (tickets[j], tickets[i]);
        }

        return tickets[draw() % 100];
    }
}
