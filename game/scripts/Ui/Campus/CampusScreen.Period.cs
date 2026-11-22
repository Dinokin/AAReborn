using System.Globalization;
using System.Text;
using Godot;

public partial class CampusScreen
{
    private const int PeriodSecondsPerMinute = 60;
    private const float PeriodIdleStaminaFraction = 0.03f;
    private const int MaximumPeriodStamina = 999;
    private const int MaximumCursorHue = 240;
    private const int FirstShiftedCostAction = 32;
    private const int SpecialDoorCommandCostRow = 49;
    private const int FirstGroupCostAction = 116;
    private const int SecondGroupCostAction = (int)CampusAction.GroupEncounter;
    private const int GroupCommandCostOffset = 48;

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
        int costRow = acceptedOutcome.Action switch
        {
            >= (int)CampusAction.Encourage and <= (int)CampusAction.StudyAtHome or >= (int)CampusAction.GoAway and <= (int)CampusAction.GatherAround => acceptedOutcome.Action,
            >= FirstShiftedCostAction and <= (int)CampusAction.FollowMe => acceptedOutcome.Action - 1,
            SpecialDoorEncounterAction => SpecialDoorCommandCostRow,
            FirstGroupCostAction or SecondGroupCostAction => acceptedOutcome.Action - GroupCommandCostOffset,
            _ => -1,
        };
        if ((uint)costRow < _commandCosts.Length)
        {
            int previousStamina = PeriodStamina;
            int remainingStamina = previousStamina - _commandCosts[costRow];
            PeriodStamina = Math.Clamp(remainingStamina, -1, MaximumPeriodStamina);
        }
    }

    private static int[] ReadCommandCosts()
    {
        var costTableBytes = Assets.Instance.ReadMember("jg2p00_00_00", "jg2_00_00_05.lst");
        if (costTableBytes is null)
        {
            return [];
        }

        return Encoding.ASCII.GetString(costTableBytes)
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(
                costText => int.Parse(costText, CultureInfo.InvariantCulture))
            .ToArray();
    }
}
