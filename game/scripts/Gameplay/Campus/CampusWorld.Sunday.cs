using Godot;
using AAReborn.Characters;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Campus;

internal sealed partial class CampusWorld
{
    private const int SundayDateStationAnchorCount = 2;
    private CampusSocialState? _arrivalSocial;
    private Func<int>? _arrivalDraw;
    private int _arrivalPlayerRoom = (int)CampusRoom.Station;
    private readonly Dictionary<int, int> _sundayReturnees = [];

    internal void MarkSundayDateReturn(int seat, int stationVariant = 0)
    {
        _sundayReturnees[seat] = stationVariant;
    }

    internal void MarkAutomaticSundayDateReturn(int companion)
    {
        // 55E800 chooses a home-exit anchor separately for each returnee.
        MarkSundayDateReturn(details.PlayerSeat, CampusSocialState.Draw() % SundayDateStationAnchorCount);
        MarkSundayDateReturn(companion, CampusSocialState.Draw() % SundayDateStationAnchorCount);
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
            if (Locations.ContainsKey(returningSeat) && SundayDateStationPose(returningSeat) is { } pose)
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
        var present = new List<Placement>();
        foreach (var (seat, member) in Classmates())
        {
            // 55DAA0's initial call disables the relationship/date fallback.
            bool arrives = returning && _sundayReturnees.ContainsKey(seat);
            if (!arrives)
            {
                CampusPeriod arrivalPeriod = returning ? CampusPeriod.Evening : CampusPeriod.BeforeClass;
                arrives = CampusSchedule.SundayWantsToArrive(seat, social, draw, new(details, arrivalPeriod));
            }
            if (arrives)
            {
                present.Add(new(seat, (int)CampusRoom.Station));
            }
            else
            {
                int homeRoomId = (int)CampusRoom.MaleHome + member.Gender;
                PlaceAtHome(seat, new(homeRoomId, Transform3D.Identity));
                _morningArrivals[seat] = (ArrivalMinimumMilliseconds + draw() % ArrivalDelayChoices) / ArrivalMillisecondsPerSecond;
            }
        }
        Place(present, playerRoomId, playerPosition, draw);
    }

    private IEnumerable<int> PresentSundaySeats()
    {
        // 55F2C0 includes all activities outside homes 43/44, including the PC.
        var presentActorSeats = Locations.Where(
            pair => pair.Value.Room is not ((int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome))
            .Select(
                pair => pair.Key);
        int[] presentPlayerSeats = _arrivalPlayerRoom is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome ? [] : [details.PlayerSeat];

        return presentActorSeats.Concat(presentPlayerSeats).Distinct();

    }

}
