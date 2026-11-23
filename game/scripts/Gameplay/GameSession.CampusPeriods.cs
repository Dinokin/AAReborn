using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Storage.Saves;

namespace AAReborn.Gameplay;

public partial class GameSession
{
    private CampusPeriodClock? _campusClock;
    private ClassSaveResume? _loadedCampusResume;

    internal ClassSaveResume? CampusResume => _phase == ClassPhase.Campus && _campusClock is { } clock
        ? new(clock.Period, clock.ScheduledResultShown) : _loadedCampusResume;

    private void ResetCampusCheckpoint()
    {
        _campusClock = null;
        _pendingCampusPlayer = null;
        _loadedCampusResume = null;
    }

    internal void AttachCampusClock(CampusPeriodClock clock)
    {
        if (!ReferenceEquals(_campusClock, clock))
            _pendingCampusPlayer = null;

        _campusClock = clock;
    }

    internal void DetachCampusClock(CampusPeriodClock clock)
    {
        if (ReferenceEquals(_campusClock, clock))
        {
            _pendingCampusPlayer = null;
            _campusClock = null;
        }
    }

    internal static bool RequiresSundayStation(DayOfWeek weekday, CampusPeriod period)
    {
        return weekday == DayOfWeek.Sunday && period == CampusPeriod.Evening;
    }

    internal bool StartCampusPeriod(CampusPeriodClock clock, ClassData details, CampusPeriod period)
    {
        if (!ReferenceEquals(_campusClock, clock) || !clock.Start(period))
            return false;

        ChangeCampusTimingPeriod(details, period);

        return true;
    }

    internal void ChangeCampusTimingPeriod(ClassData details, CampusPeriod period)
    {
        Social.BeginPeriodTiming(period);
        Modules?.ChangeTimingPeriod(details, period);
    }

    internal int SelectTeacherDismissalTableSeat(ClassData details)
    {
        int selected = Social.SelectNewcomer(CampusSocialState.Draw);

        return details.Roster.ContainsKey(selected) ? selected : TeacherSeat;
    }

    internal int PrepareCampusPeriod(ClassData details, CampusPeriod period, CampusAutonomy? autonomy, bool retainAutomaticDate)
    {
        // 448000 advances the clock before calling settlement at 55EF10.
        ChangeCampusTimingPeriod(details, period);
        int[] loadedSeats = details.Roster.Keys.ToArray();
        Social.SettlePeriod(period, details.Weekday, loadedSeats);
        int newcomer = period is CampusPeriod.BeforeClass or CampusPeriod.Home ? -1 : Social.SelectNewcomer(CampusSocialState.Draw);
        autonomy?.Reset(retainAutomaticDate);

        return newcomer;
    }

    internal void InitializeCampusWorld(CampusWorld world, CampusActorLocation station, bool beginMorning)
    {
        world.AttachSchoolDay(Social);
        world.Initialize(station);
        if (beginMorning)
            world.PlaceMorningArrival(Social, CampusSocialState.Draw);
    }

    internal void PlaceCampusPeriod(CampusWorld world, CampusAutonomy? autonomy, CampusPeriod period, bool sundayStation)
    {
        if (sundayStation)
            world.PlaceSundayEveningPlayer(Social, CampusSocialState.Draw);
        else
            world.PlacePlayerForPeriod(period);

        autonomy?.InitializeLunchWithdrawal(period);
    }
}
