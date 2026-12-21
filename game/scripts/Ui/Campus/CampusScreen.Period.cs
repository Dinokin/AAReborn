using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;
using AAReborn.Settings;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private const int MaximumCursorHue = 240;
    private float _npcSpeed;

    private CampusPeriodTiming _periodTiming;

    internal bool CountsPlaytime => RoomAvailable && (Visible || HasActiveEncounter) && CanProcess() && !_map.Visible && _groupSubject is null;
    private bool TimedPeriod => _periodTiming.Timed;

    internal int? CursorHue
    {
        get
        {
            if (!CampusSchedule.IsFreeTime(Period) || _map.Visible)
                return null;

            double remaining = _periodClock.RemainingFraction(_periodTiming);

            // 4E6F90/4E70A0 convert remaining capacity/time into integer HSV degrees, blue to red.
            return (int)(MaximumCursorHue * Math.Clamp(remaining, 0, 1));
        }
    }

    private void RefreshSimulationSettings()
    {
        GameSettings settings = GameSettings.Instance;
        double deadline = CampusPeriodClock.SecondsPerMinute * settings.GetValue("additional", "period_minutes").AsDouble();
        _periodTiming = new CampusPeriodTiming(settings.GetValue("additional", "period_length_enabled").AsBool(), deadline);
        _npcSpeed = settings.GetValue("additional", "npc_speed_enabled").AsBool() ? settings.GetValue("additional", "npc_speed").AsSingle() : 1f;
    }

    internal bool CanSaveSnapshot() =>
        // DEVIATION: AAU can save during period changes; AAReborn waits for the campus controls. Reason: resume a playable state.
        IsVisibleInTree() &&
        CanProcess() &&
        ReadControlAvailability() is { RoomReady: true, Locks: CampusControlLock.None } &&
        _world.PlayerLocation.Room == _room.PresentedRoom &&
        !RoomProjectionPending &&
        !ForcedTravel &&
        !_terminalRequestPending &&
        _clubPicker is null &&
        _clothesSelector is null &&
        _activities.IncomingGroup is null &&
        _activities.Outing is null &&
        _activityPresentation is null &&
        _manualFight is null &&
        _autonomy is { IsPlayerSlapRecovering: false, CanCaptureCheckpoint: true } &&
        GameSession.Instance.Modules?.HasActiveInteraction != true;

    private void StartPeriod(CampusPeriod period)
    {
        if (GameSession.Instance.StartCampusPeriod(_periodClock, period, _world))
            PeriodStarted?.Invoke(period);
    }

    private bool TickPeriodClock(double delta)
    {
        bool playerEncounterActive = !_periodTiming.Timed && _autonomy?.ReadAiActivity(_details.PlayerSeat).IsEncounterActive == true;

        return _periodClock.Tick(delta, _periodTiming, playerEncounterActive);
    }
}