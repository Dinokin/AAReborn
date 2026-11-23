using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Events;
using AAReborn.Settings;
using AAReborn.Storage.Saves;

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

    // DEVIATION: AAU can save during period changes; AAReborn accepts quicksave after the new period is committed. Reason: keep the saved period and settled progress together.
    internal bool CanQuicksave => RoomAvailable && !_goingHome && !_encounterTerminalActive && !_terminalRequestPending &&
        (_periodTransition is null || _events.Phase != CampusEventPhase.FadingOut);

    internal ClassSaveResume ReadSaveResume()
    {
        return new(Period, _periodTransition is not null && _events.Phase == CampusEventPhase.Result);
    }

    private void StartPeriod(CampusPeriod period)
    {
        if (_periodClock.Start(period, _details))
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
