using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Storage.Saves;

namespace AAReborn.Gameplay;

public partial class GameSession
{
    private const int MorningBedroomPeriod = 0;
    private CampusPeriodClock? _campusClock;
    private Func<bool>? _canSaveCampus;
    private Func<CampusSnapshot>? _captureCampusSnapshot;
    private ClassSaveResume? _loadedCampusResume;

    internal CampusPeriodClock? ModuleCampusClock => _phase == ClassPhase.Campus ? _campusClock : null;
    internal int ModuleCurrentPeriod => _phase switch
    {
        ClassPhase.Night => (int)CampusPeriod.Home,
        ClassPhase.Morning => (int?)_loadedCampusResume?.Period ?? MorningBedroomPeriod,
        ClassPhase.Campus => (int)(_campusClock?.Period ?? CampusPeriod.BeforeClass),
        _ => throw new ArgumentOutOfRangeException(nameof(_phase))
    };

    private void ResetCampusCheckpoint()
    {
        Modules?.DetachWorld();
        _campusClock = null;
        _canSaveCampus = null;
        _captureCampusSnapshot = null;
        _loadedCampusResume = null;
    }

    internal void AttachCampusClock(CampusPeriodClock clock, Func<bool> canSave, Func<CampusSnapshot> capture)
    {
        _campusClock = clock;
        _canSaveCampus = canSave;
        _captureCampusSnapshot = capture;
    }

    internal void DetachCampusClock(CampusPeriodClock clock)
    {
        if (!ReferenceEquals(_campusClock, clock))
            return;

        Modules?.DetachWorld();
        _campusClock = null;
        _canSaveCampus = null;
        _captureCampusSnapshot = null;
    }

    internal static bool RequiresSundayStation(DayOfWeek weekday, CampusPeriod period)
    {
        return weekday == DayOfWeek.Sunday && period == CampusPeriod.Evening;
    }

    internal bool StartCampusPeriod(CampusPeriodClock clock, CampusPeriod period)
    {
        if (!ReferenceEquals(_campusClock, clock))
            return false;

        var previous = clock.Period;
        if (!clock.Start(period))
            return false;

        Modules?.ChangeWorldPeriod((int)previous, (int)period);

        return true;
    }

    private void BeginModuleMorning()
    {
        // DEVIATION: original has a separate Sleep period; now the evening-to-morning change is committed together. Reason: the bedroom advances the day atomically.
        Modules?.ChangeWorldPeriod((int)CampusPeriod.Home, MorningBedroomPeriod);
    }

    private void BeginModuleCampusPeriod(bool resuming)
    {
        if (!resuming && _campusClock is { } clock)
            Modules?.ChangeWorldPeriod(MorningBedroomPeriod, (int)clock.Period);
    }

    private void CompleteModuleCampusPeriod()
    {
        if (_campusClock is { Period: not CampusPeriod.Home } clock)
            Modules?.ChangeWorldPeriod((int)clock.Period, (int)CampusPeriod.Home);
    }

    internal int SelectTeacherDismissalTableSeat(ClassData details)
    {
        int selected = Social.SelectNewcomer(CampusRandom.Draw);

        return details.Roster.ContainsKey(selected) ? selected : TeacherSeat;
    }

    internal int PrepareCampusPeriod(ClassData details, CampusPeriod period, CampusAutonomy? autonomy, bool retainAutomaticDate)
    {
        int[] loadedSeats = details.Roster.Keys.ToArray();
        Social.SettlePeriod(period, details.Weekday, loadedSeats);
        int newcomer = period is CampusPeriod.BeforeClass or CampusPeriod.Home ? -1 : Social.SelectNewcomer(CampusRandom.Draw);
        autonomy?.Reset(retainAutomaticDate);

        return newcomer;
    }

    internal void InitializeCampusWorld(CampusWorld world, CampusActorLocation entrance, bool beginMorning, CampusWorldCheckpoint? snapshot)
    {
        Social.SchoolDay = world.SchoolDay;
        if (snapshot is not null)
        {
            world.RestoreCheckpoint(snapshot, Social);
        }
        else
        {
            world.Initialize(entrance);
            if (beginMorning)
                world.PlaceMorningArrival(Social, CampusRandom.Draw);
        }

        Modules?.AttachWorld(world);
    }

    internal void PlaceCampusPeriod(CampusWorld world, CampusAutonomy? autonomy, CampusPeriod period, bool sundayStation)
    {
        if (sundayStation)
            world.PlaceSundayEveningPlayer(Social, CampusRandom.Draw);
        else
            world.PlacePlayerForPeriod(period);

        autonomy?.InitializeLunchWithdrawal(period);
    }
}
