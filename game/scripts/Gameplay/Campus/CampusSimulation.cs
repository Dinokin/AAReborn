using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.ClassSaves;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Activities;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Events;
using AAReborn.Settings;

namespace AAReborn.Gameplay.Campus;

internal sealed partial class CampusSimulation
{
    private readonly GameSession _session;
    private float _npcSpeed;

    internal CampusSimulation(GameSession session, ClassData details, ClassSaveResume? resume)
    {
        _session = session;
        Resume = resume?.Snapshot;

        if (Resume is { } saved && !details.Roster.Keys.SequenceEqual(saved.World.RosterOrder))
        {
            // Class saves keep file order, while the NPC scheduler shuffles the live campus roster.
            var orderedRoster = new Dictionary<int, RosterMember>(details.Roster.Count);

            foreach (int seat in saved.World.RosterOrder)
                orderedRoster.Add(seat, details.Roster[seat]);

            details = details with
            {
                Roster = orderedRoster
            };
        }

        Details = details;
        Activities = new CampusPlayerActivities(session.Social);
        Clock = new CampusPeriodClock(session.Social, details, Assets.Instance.ReadMember);

        if (Resume is { } snapshot)
            Clock.RestoreCheckpoint(snapshot.Clock, resume!.Period!.Value);
        else
            Clock.Reset(CampusPeriod.BeforeClass);
    }

    internal ClassData Details { get; }
    internal CampusPlayerActivities Activities { get; }
    internal CampusPeriodClock Clock { get; }
    internal CampusWorld World { get; private set; } = null!;
    internal CampusAutonomy? Autonomy { get; private set; }
    internal CampusEvents Events { get; } = new();
    internal CampusSnapshot? Resume { get; set; }
    internal int PeriodNewcomerSeat { get; private set; } = -1;
    internal bool AutoPlayerControl { get; private set; }
    internal CampusPeriodTiming PeriodTiming { get; private set; }
    internal bool OffersScheduledEffort => CampusEvents.OffersEffort(Clock.Period) && !World.SchoolDay.IsAbsentFromOuting(Details.PlayerSeat);
    internal bool HasNewcomerIntroduction => Clock.Period == CampusPeriod.Homeroom && Details.Roster.ContainsKey(PeriodNewcomerSeat);

    internal void CreateWorld(OriginalCampusRooms rooms)
    {
        World = new CampusWorld(Details, rooms.Routes, rooms.ClassmateSpawns, new CampusMovementSources(static () => Assets.Instance.Personalities, GameSettings.CampusPlayerSpeedMultiplier));
    }

    internal void InitializeWorld(CampusActorLocation entrance, int? pregnancyExpulsion)
    {
        bool beginMorning = pregnancyExpulsion is null && Clock.Period == CampusPeriod.BeforeClass;
        _session.InitializeCampusWorld(World, entrance, beginMorning, Resume?.World);
    }

    internal void StartAutonomy(CampusAutonomyCallbacks callbacks)
    {
        Autonomy = new CampusAutonomy(Details, World, _session.Social, callbacks with
        {
            ChangeClub = _session.ChangeCampusClub,
            Checkpoint = Resume?.Autonomy
        })
        {
            PlayerEncounterGroupCost = ChargeGroupEncounter
        };
    }

    private void ChargeGroupEncounter()
    {
        Clock.ChargeGroupEncounter(PeriodTiming.Timed);
    }

    internal void PreparePeriod(CampusPeriod period, bool retainAutomaticDate)
    {
        PeriodNewcomerSeat = _session.PrepareCampusPeriod(Details, period, Autonomy, retainAutomaticDate);
    }

    internal void SyncAutoPlayer(bool enabled)
    {
        AutoPlayerControl = enabled;
        Autonomy!.SyncAutoPlayer(enabled);
    }

    internal void RefreshSettings()
    {
        GameSettings settings = GameSettings.Instance;
        double deadline = CampusPeriodClock.SecondsPerMinute * settings.GetValue("additional", "period_minutes").AsDouble();
        PeriodTiming = new CampusPeriodTiming(settings.GetValue("additional", "period_length_enabled").AsBool(), deadline);
        _npcSpeed = settings.GetValue("additional", "npc_speed_enabled").AsBool() ? settings.GetValue("additional", "npc_speed").AsSingle() : 1f;
    }

    internal CampusPeriod NextRequestedPeriod() => Clock.NextPeriod(Details, World.SchoolDay.IsAbsentFromOuting(Details.PlayerSeat));

    internal bool TickPeriodClock(double delta)
    {
        bool playerEncounterActive = !PeriodTiming.Timed && Autonomy?.ReadAiActivity(Details.PlayerSeat).IsEncounterActive == true;

        return Clock.Tick(delta, PeriodTiming, playerEncounterActive);
    }

    internal void Detach()
    {
        _session.DetachCampus(this);
        World?.DetachSchoolDay(_session.Social);
        Events.Cancel();
        Autonomy?.DetachCampusSources();
    }

    internal void TickPopulation(double delta)
    {
        int playerRoom = World.PlayerLocation.Room;
        World.PlayerTravel.SetRate(World.PlayerAnimationRate(_session.Social));
        World.TickMorning(delta, Clock.Period, Details.Weekday, playerRoom);
        Autonomy?.Update(delta, Clock.Period, _npcSpeed, playerRoom);
    }
}