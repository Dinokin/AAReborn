using AAReborn.Characters;
using AAReborn.Gameplay.Class.Social;
using Godot;

namespace AAReborn.Gameplay.Campus;

internal sealed partial class CampusWorld
{
    private const int SundayDateStationAnchorCount = 2;
    private const int SundayLoveAxis = 0;
    private const int SundayLikeAxis = 1;
    private const int SundayHighRelationshipLevel = 0;
    private const int SundayMiddleRelationshipLevel = 1;
    private const int SundayStrongLoveTickets = 10;
    private const int SundayModerateLoveTickets = 7;
    private const int SundayStrongLikeTickets = 5;
    private const int SundayModerateLikeTickets = 3;
    private const int SundayDateArrivalChance = 70;
    private readonly Dictionary<int, int> _sundayReturnees = [];
    private int _arrivalPlayerRoom = (int)CampusRoom.Station;

    internal void MarkSundayDatePartyReturn(int companion)
    {
        // 55E800 chooses a home-exit anchor separately for each returnee.
        _sundayReturnees[details.PlayerSeat] = CampusRandom.Draw() % SundayDateStationAnchorCount;
        _sundayReturnees[companion] = CampusRandom.Draw() % SundayDateStationAnchorCount;
    }

    internal Transform3D? SundayDateStationPose(int seat)
    {
        int home = (int)CampusRoom.MaleHome + details.Roster[seat].Gender;

        return routes.DoorExitAnchor((int)CampusRoom.Station, home, _sundayReturnees.GetValueOrDefault(seat));
    }

    internal void PlaceSundayEveningPlayer(CampusSocialState social, Func<int> draw)
    {
        // 55DAA0 resets Sunday attendance at period8. Date returnees bypass its lottery.
        if (_sundayReturnees.Count != 0 && SundayDateStationPose(details.PlayerSeat) is { } stationPose)
            SetPlayerPose(stationPose);

        BeginSundayEvening(social, draw, PlayerLocation.Room, PlayerLocation.Pose.Origin);
    }

    internal void BeginSundayEvening(CampusSocialState social, Func<int> draw, int playerRoomId, Vector3 playerPosition)
    {
        BeginSunday(social, draw, playerRoomId, playerPosition, true);

        // 55E4C0 uses the home-exit station anchor for marked returnees.
        foreach (int returningSeat in _sundayReturnees.Keys)
        {
            if (Locations.ContainsKey(returningSeat) && SundayDateStationPose(returningSeat) is { } pose)
                Move(returningSeat, (int)CampusRoom.Station, pose);
        }

        // This set records pending placement only, not the native task's lifetime.
        _sundayReturnees.Clear();
    }

    internal void BeginSunday(CampusSocialState social, Func<int> draw, int playerRoomId, Vector3 playerPosition, bool returning = false)
    {
        _arrivalSocial = social;
        _arrivalDraw = draw;
        _arrivalPlayerRoom = playerRoomId;
        _morningArrivals.Clear();
        var present = new List<Placement>();

        foreach ((int seat, RosterMember member) in Classmates())
        {
            // 55DAA0's initial call disables the relationship/date fallback.
            bool arrives = returning && _sundayReturnees.ContainsKey(seat);

            if (!arrives)
                arrives = SundayWantsToArrive(seat, social, draw, null);

            if (arrives)
            {
                present.Add(new Placement(seat, (int)CampusRoom.Station));
            }
            else
            {
                int homeRoomId = (int)CampusRoom.MaleHome + member.Gender;
                Enter(seat, new CampusActorLocation(homeRoomId, Transform3D.Identity));
                _morningArrivals[seat] = (ArrivalMinimumMilliseconds + draw() % ArrivalDelayChoices) / ArrivalMillisecondsPerSecond;
            }
        }

        Place(present, playerRoomId, playerPosition, draw);
    }

    private bool SundayWantsToArrive(int actorSeat, CampusSocialState social, Func<int> draw, CampusPeriod? retryPeriod)
    {
        // 55DE30 reads native 6C4; the social actor maps serialized sociability at 69B.
        RosterMember member = details.Roster[actorSeat];

        if (member.NativeCard is null)
            return false;

        int sociability = social.Sociability(actorSeat);

        ReadOnlySpan<int> rates =
        [
            10,
            25,
            40,
            55,
            70
        ];

        if ((uint)sociability >= rates.Length)
            return false;

        if (ArrivalLottery(rates[sociability], draw))
            return true;

        if (retryPeriod is null)
            return false;

        var hasCompany = false;
        var arrivalTicketCount = 0;

        foreach (int presentSeat in PresentSundaySeats())
        {
            hasCompany = true;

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

        if (!hasCompany)
            return false;

        if (arrivalTicketCount >= ArrivalLotteryTickets || ArrivalLottery(arrivalTicketCount, draw))
            return true;

        // 5199A0 checks either date-promise vector; this third roll is morning-only.
        if (retryPeriod == CampusPeriod.BeforeClass)
            foreach (int datePartnerSeat in details.Roster.Keys)
            {
                if (social.HasDatePromise(actorSeat, datePartnerSeat))
                    return ArrivalLottery(SundayDateArrivalChance, draw);
            }

        return false;
    }

    private IEnumerable<int> PresentSundaySeats()
    {
        // 55F2C0 includes all activities outside homes 43/44, including the PC.
        IEnumerable<int> presentActorSeats = Locations.Where(pair => pair.Value.Room is not ((int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome)).Select(pair => pair.Key);
        int[] presentPlayerSeats = _arrivalPlayerRoom is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome ? [] : [details.PlayerSeat];

        return presentActorSeats.Concat(presentPlayerSeats).Distinct();
    }
}