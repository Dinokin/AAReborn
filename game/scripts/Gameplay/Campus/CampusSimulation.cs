using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Gameplay.Events;
using AAReborn.Settings;
using AAReborn.Storage.Saves;
using Godot;

namespace AAReborn.Gameplay.Campus;

internal sealed partial class CampusSimulation
{
    private readonly GameSession _session;
    private float _npcSpeed;
    private CampusEncounterRequest? _skipClassEncounter;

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
    internal bool CanSaveSnapshot => !PlayerBusy && !ForcedTravel && Activities.IncomingGroup is null && Activities.Outing is null && Fight is null && Autonomy is { IsPlayerSlapRecovering: false, CanCaptureCheckpoint: true } && _session.Modules?.HasActiveInteraction != true;
    private Transform3D? ClothesArrival { get; set; }
    private Transform3D? ClubDeskArrival { get; set; }
    private Transform3D? StatueArrival { get; set; }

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

    internal ClassData? ApplyModuleRoster()
    {
        // DEVIATION: AA2U mutates seats immediately. Wait until the activity releases its participants so delayed callbacks cannot target a removed or replacement character.
        if (PlayerBusy || World.PlayerTravel.InDoorway || Activities.Outing is not null || Activities.IncomingGroup is not null || Activities.Departure is not null || Fight is not null || GroupEncounterApproach is not null)
            return null;

        return _session.ApplyModuleCampusRoster();
    }

    internal bool ApplyModuleCharacter(int seat, RosterMember member)
    {
        if (Details.Roster.GetValueOrDefault(seat)?.CharacterId != member.CharacterId)
            return false;

        Details.Roster[seat] = member;

        return true;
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

    internal RosterMember? ReconcileRoster(ClassData roster, RosterMember currentPlayer, Action<int, CampusRosterRemoval> presentRemoval, Action stopWalking)
    {
        int previousSeat = Details.PlayerSeat;

        foreach ((int seat, RosterMember member) in Details.Roster.ToArray())
        {
            if (roster.Roster.GetValueOrDefault(seat)?.CharacterId != member.CharacterId)
                presentRemoval(seat, RemoveMember(seat));
        }

        foreach ((int seat, RosterMember member) in roster.Roster)
        {
            if (!Details.Roster.ContainsKey(seat))
                World.AddModuleClassmate(seat, member, Clock.Period);
        }

        int playerSeat = roster.PlayerSeat;

        if (!roster.Roster.TryGetValue(playerSeat, out RosterMember? player) || (playerSeat == previousSeat && player.CharacterId == currentPlayer.CharacterId))
            return null;

        stopWalking();
        World.SelectModulePlayer(previousSeat, new SelectedPlayerIdentity(playerSeat, player.CharacterId));
        Autonomy?.TakeManualPlayerControl();

        return player;
    }

    internal CampusRosterRemoval? CompleteSpecialRemoval(CampusSpecialRemoval removal) => _session.CompleteSpecialRemoval(removal) ? RemoveMember(removal.Seat) : null;

    private CampusRosterRemoval RemoveMember(int seat)
    {
        World.RemoveClassmate(seat, Autonomy);
        StationDeparture? departure = Activities.CancelOutingDeparture(seat);
        bool stopPursuit = World.PlayerTravel.PursuitSeat == seat;
        World.PlayerTravel.ClearQueuedPursuit(seat);

        return new CampusRosterRemoval(departure, stopPursuit);
    }

    internal void RecordSkipClass(CampusSocialOutcome outcome)
    {
        _session.Social.RecordSkipClass(outcome.InitiatorSeat, outcome.RecipientSeat, Clock.Period);
    }

    internal CampusEncounterRequest? CompleteSkipClass(CampusSocialOutcome outcome, int room)
    {
        SkipClassContinuation continuation = Autonomy!.CompleteSkipClass(outcome, room, Clock);
        _skipClassEncounter = continuation.DeferredEncounter ?? _skipClassEncounter;

        return continuation.ImmediateEncounter;
    }

    internal CampusEncounterRequest? TakeDeferredEncounter(int room)
    {
        if (_skipClassEncounter is not { } encounter)
            return null;

        _skipClassEncounter = null;

        return encounter with
        {
            EncounterRoom = room
        };
    }

    internal CampusSnapshot CaptureSnapshot(Func<CampusPresentationCheckpoint> capturePresentation)
    {
        var travel = new CampusPlayerTravelActionsCheckpoint
        {
            ClothesArrival = ClothesArrival,
            ClubDeskArrival = ClubDeskArrival,
            StatueArrival = StatueArrival,
            SpecialDoorEncounter = SpecialDoorEncounter,
            SkipClassEncounter = _skipClassEncounter,
            GroupEncounterApproach = GroupEncounterApproach
        };

        var player = new CampusPlayerCheckpoint(Activities.CaptureCheckpoint(), travel, PeriodNewcomerSeat, Events.PregnancyExpulsionPending)
        {
            AutoPlayerControl = AutoPlayerControl
        };

        return new CampusSnapshot(Clock.CaptureCheckpoint(), World.CaptureCheckpoint(), Autonomy!.CaptureCheckpoint(), player)
        {
            Social = _session.Social.CaptureCheckpoint(),
            Session = _session.CaptureCampusSession(),
            VisibleState = capturePresentation()
        };
    }

    internal void RestorePlayerCheckpoint()
    {
        if (Resume?.Player is not { } checkpoint)
            return;

        AutoPlayerControl = checkpoint.AutoPlayerControl;
        Activities.RestoreCheckpoint(checkpoint.Activities);
        ClothesArrival = checkpoint.Travel.ClothesArrival;
        ClubDeskArrival = checkpoint.Travel.ClubDeskArrival;
        StatueArrival = checkpoint.Travel.StatueArrival;
        SpecialDoorEncounter = checkpoint.Travel.SpecialDoorEncounter;
        _skipClassEncounter = checkpoint.Travel.SkipClassEncounter;
        GroupEncounterApproach = checkpoint.Travel.GroupEncounterApproach;
        PeriodNewcomerSeat = checkpoint.PeriodNewcomer;
        Events.PregnancyExpulsionPending = checkpoint.PregnancyExpulsionPending;
    }
}