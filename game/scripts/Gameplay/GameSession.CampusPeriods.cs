using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Modules;
using AAReborn.Storage.Saves;

namespace AAReborn.Gameplay;

public partial class GameSession
{
    private CampusSimulation? _campus;
    private Func<bool>? _canSaveCampus;
    private Func<CampusPresentationCheckpoint>? _captureCampusPresentation;

    private bool _dispatchingModuleSleep;
    private ClassSaveResume? _loadedCampusResume;
    private CampusPeriodClock? _campusClock => _campus?.Clock;

    internal CampusPeriodClock? ModuleCampusClock => _phase == ClassPhase.Campus ? _campusClock : null;

    internal int ModuleCurrentPeriod => _dispatchingModuleSleep
        ? (int)ModuleBedroomPeriod.Sleep
        : _phase switch
        {
            ClassPhase.Night => (int)CampusPeriod.Home,
            ClassPhase.Morning => (int?)_loadedCampusResume?.Period ?? (int)ModuleBedroomPeriod.Morning,
            ClassPhase.Campus => (int)(_campusClock?.Period ?? CampusPeriod.BeforeClass),
            _ => throw new ArgumentOutOfRangeException(nameof(_phase))
        };

    private void ResetCampusCheckpoint()
    {
        Modules?.DetachWorld();
        _campus = null;
        _canSaveCampus = null;
        _captureCampusPresentation = null;
        _loadedCampusResume = null;
    }

    internal void AttachCampus(CampusSimulation campus, Func<bool> canSave, Func<CampusPresentationCheckpoint> capture)
    {
        _campus = campus;
        _canSaveCampus = canSave;
        _captureCampusPresentation = capture;
    }

    internal void DetachCampus(CampusSimulation campus)
    {
        if (!ReferenceEquals(_campus, campus))
            return;

        Modules?.DetachWorld();
        _campus = null;
        _canSaveCampus = null;
        _captureCampusPresentation = null;
    }

    internal static bool RequiresSundayStation(DayOfWeek weekday, CampusPeriod period) => weekday == DayOfWeek.Sunday && period == CampusPeriod.Evening;

    internal bool StartCampusPeriod(CampusPeriodClock clock, CampusPeriod period, CampusWorld world)
    {
        if (!ReferenceEquals(_campusClock, clock))
            return false;

        CampusPeriod previous = clock.Period;

        if (!clock.Start(period))
            return false;

        Modules?.ChangeWorldPeriod((int)previous, (int)period);
        // Period handlers can reset appearance before the scheduled room changes apply it again.
        world.PublishScheduledRoomChanges(ModuleMemberAt);

        return true;
    }

    private void BeginModuleSleep()
    {
        // DEVIATION: original enters a separate Sleep phase; now Sleep is visible during module dispatch. Reason: the bedroom advances the day in one action.
        _dispatchingModuleSleep = true;

        try
        {
            Modules?.ChangeWorldPeriod((int)CampusPeriod.Home, (int)ModuleBedroomPeriod.Sleep);
        }
        finally
        {
            _dispatchingModuleSleep = false;
        }
    }

    private void BeginModuleMorning()
    {
        Modules?.ChangeWorldPeriod((int)ModuleBedroomPeriod.Sleep, (int)ModuleBedroomPeriod.Morning);
    }

    private void BeginModuleCampusPeriod(bool resuming)
    {
        if (!resuming && _campusClock is { } clock)
            Modules?.ChangeWorldPeriod((int)ModuleBedroomPeriod.Morning, (int)clock.Period);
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
        Social.SettlePeriod(period, details.Weekday, details.Roster.Keys);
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
            world.PlacePlayerForPeriod(period, CollectScheduledRoomChanges(period));

        autonomy?.InitializeLunchWithdrawal(period);
    }

    internal bool CollectScheduledRoomChanges(CampusPeriod period) => _campusClock?.Period != period && Modules?.HasListeners(AauEventId.RoomChanged) == true;

    private enum ModuleBedroomPeriod
    {
        Morning = 0,
        Sleep = 10
    }
}