using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Settings;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private const int MaximumCursorHue = 240;

    internal bool CountsPlaytime => RoomAvailable && (Visible || HasActiveEncounter) && CanProcess() && !_map.Visible && _groupSubject is null;

    private static bool TimedPeriod => GameSettings.Instance.GetValue("additional", "period_length_enabled").AsBool();

    internal int? CursorHue
    {
        get
        {
            if (!CampusSchedule.IsFreeTime(Period) || _map.Visible)
                return null;

            double remaining = _periodClock.RemainingFraction(ReadPeriodTiming());

            // 4E6F90/4E70A0 convert remaining capacity/time into integer HSV degrees, blue to red.
            return (int)(MaximumCursorHue * Math.Clamp(remaining, 0, 1));
        }
    }

    internal bool CanSaveSnapshot => ReadSaveAvailability();

    private bool ReadSaveAvailability()
    {
        // DEVIATION: AAU can save during period changes; AAReborn waits for the campus controls. Reason: resume a playable state.
        return IsVisibleInTree() && CanProcess() && ReadControlAvailability() is { RoomReady: true, Locks: CampusControlLock.None } &&
            _world.PlayerLocation.Room == _room.PresentedRoom && !RoomProjectionPending && !ForcedTravel && !_terminalRequestPending && _clubPicker is null && _clothesSelector is null &&
            _activities.IncomingGroup is null && _activities.Outing is null && _activityPresentation is null && _manualFight is null &&
            _autonomy is { IsPlayerSlapRecovering: false, CanCaptureCheckpoint: true } && GameSession.Instance.Modules?.HasActiveInteraction != true;
    }

    private void StartPeriod(CampusPeriod period)
    {
        if (GameSession.Instance.StartCampusPeriod(_periodClock, period))
            PeriodStarted?.Invoke(period);
    }

    private bool TickPeriodClock(double delta)
    {
        var timing = ReadPeriodTiming();
        bool playerEncounterActive = !timing.Timed && _autonomy?.ReadAiActivity(_details.PlayerSeat).IsEncounterActive == true;

        return _periodClock.Tick(delta, timing, playerEncounterActive);
    }

    private static CampusPeriodTiming ReadPeriodTiming()
    {
        double deadline = CampusPeriodClock.SecondsPerMinute * GameSettings.Instance.GetValue("additional", "period_minutes").AsDouble();

        return new(TimedPeriod, deadline);
    }

    private void ApplyConversationCost(CampusSocialOutcome? outcome)
    {
        _periodClock.ChargeConversation(outcome, TimedPeriod);
    }
}
