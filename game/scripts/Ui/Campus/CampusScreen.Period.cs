using Godot;
using AAReborn.AssetLoading;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Events;
using AAReborn.Settings;
using AAReborn.Storage.Saves;
using AAReborn.Formats.Original;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private const int PeriodSecondsPerMinute = 60;
    private const float PeriodIdleStaminaFraction = 0.03f;
    private const int MaximumPeriodStamina = 999;
    private const int MaximumCursorHue = 240;

    private int[]? _commandCosts;
    private double _periodIdleElapsed;

    private int PeriodStamina
    {
        get => GameSession.Instance.Social.Stamina(_details.PlayerSeat);
        set
        {
            GameSession.Instance.Social.SetStamina(_details.PlayerSeat, value);
        }
    }

    internal bool CountsPlaytime
    {
        get
        {
            return RoomAvailable && (Visible || HasActiveEncounter) && CanProcess() && !_map.Visible && _groupSubject is null;
        }
    }

    private int PeriodCapacity
    {
        get
        {
            return GameSession.Instance.Social.StaminaCapacity(_details.PlayerSeat);
        }
    }

    private static bool TimedPeriod
    {
        get
        {
            return GameSettings.Instance.GetValue("additional", "period_length_enabled").AsBool();
        }
    }

    internal int? CursorHue
    {
        get
        {
            if (!CampusSchedule.IsFreeTime(_period) || _map.Visible)
            {
                return null;
            }

            double remaining = TimedPeriod
                ? 1 - _timeInPeriod / (PeriodSecondsPerMinute * GameSettings.Instance.GetValue("additional", "period_minutes").AsDouble())
                : PeriodCapacity > 0 ? (double)PeriodStamina / PeriodCapacity : 0;

            // 4E6F90/4E70A0 convert remaining capacity/time into integer HSV degrees, blue to red.
            return (int)(MaximumCursorHue * Math.Clamp(remaining, 0, 1));
        }
    }

    private void ResetPeriodClock()
    {
        _timeInPeriod = 0;
        _periodIdleElapsed = 0;
        PeriodStamina = PeriodCapacity;
        GameSession.Instance.Modules?.SetTimingPeriodElapsed(_period, _timeInPeriod);
    }

    // DEVIATION: AAU can save during period changes; AAReborn accepts quicksave after the new period is committed. Reason: keep the saved period and settled progress together.
    internal bool CanQuicksave => RoomAvailable && !_goingHome && !_encounterTerminalActive && !_terminalRequestPending &&
        (_periodTransition is null || _events.Phase != CampusEventPhase.FadingOut);

    internal ClassSaveResume ReadSaveResume()
    {
        return new(_period, _periodTransition is not null && _events.Phase == CampusEventPhase.Result);
    }

    private void StartPeriod(CampusPeriod period)
    {
        bool changed = _period != period;
        _period = period;
        ResetPeriodClock();
        if (changed)
        {
            GameSession.Instance.Modules?.ChangeTimingPeriod(_details, period);
            PeriodStarted?.Invoke(period);
        }
    }

    private bool TickPeriodClock(double delta)
    {
        if (!CampusSchedule.IsFreeTime(_period))
        {
            return false;
        }

        ApplyModulePeriodTimer();
        double deadline = PeriodSecondsPerMinute * GameSettings.Instance.GetValue("additional", "period_minutes").AsDouble();
        if (TimedPeriod)
        {
            _timeInPeriod += delta;
            GameSession.Instance.Modules?.SetTimingPeriodElapsed(_period, _timeInPeriod);

            return _timeInPeriod >= deadline;
        }

        if (_autonomy?.ReadAiActivity(_details.PlayerSeat).IsEncounterActive == true)
        {
            return false;
        }

        // 448AC0 applies a three-percent capacity cost once per minute in the campus controller.
        _periodIdleElapsed += delta;
        if (_periodIdleElapsed >= PeriodSecondsPerMinute)
        {
            int previousStamina = PeriodStamina;
            int idleCost = (int)(PeriodCapacity * PeriodIdleStaminaFraction);
            int remainingStamina = previousStamina - idleCost;
            PeriodStamina = Math.Clamp(remainingStamina, -1, MaximumPeriodStamina);
            _periodIdleElapsed = 0;
        }

        // 4F1340 expires an untimed period only after stamina becomes negative.
        return PeriodStamina < 0 || _timeInPeriod > 0 && _timeInPeriod >= deadline;
    }

    private void ApplyModulePeriodTimer()
    {
        if (GameSession.Instance.Modules?.ConsumePeriodTimer(_period) is { } seconds)
            _timeInPeriod = seconds;
    }

    private void ApplyConversationCost(CampusSocialOutcome? outcome)
    {
        if (TimedPeriod || outcome is not { Response: (int)CampusResponse.Accepted } acceptedOutcome || acceptedOutcome.InitiatorSeat != _details.PlayerSeat)
        {
            return;
        }

        _commandCosts ??= ReadCommandCosts();
        if (CampusSchedule.CommandCost(acceptedOutcome.Action, _commandCosts) is { } cost)
            GameSession.Instance.Social.SpendPeriodStamina(_details.PlayerSeat, cost);
    }

    private static int[] ReadCommandCosts()
    {
        var costTableBytes = Assets.Instance.ReadMember("jg2p00_00_00", "jg2_00_00_05.lst");

        return costTableBytes is null ? [] : OriginalTableFormat.ReadCommandCosts(costTableBytes);
    }
}
