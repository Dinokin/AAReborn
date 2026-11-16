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
    private int _periodStamina;
    private double _periodIdleElapsed;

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
            return ClassSaves.Instance.Social.StaminaCapacity(_details.PlayerSeat);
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
                : PeriodCapacity > 0 ? (double)_periodStamina / PeriodCapacity : 0;

            // 4E6F90/4E70A0 convert remaining capacity/time into integer HSV degrees, blue to red.
            return (int)(MaximumCursorHue * Math.Clamp(remaining, 0, 1));
        }
    }

    private void ResetPeriodClock()
    {
        _timeInPeriod = 0;
        _periodIdleElapsed = 0;
        _periodStamina = PeriodCapacity;
    }

    private bool TickPeriodClock(double delta)
    {
        if (!CampusSchedule.IsFreeTime(_period))
        {
            return false;
        }

        if (TimedPeriod)
        {
            _timeInPeriod += delta;

            return _timeInPeriod >= PeriodSecondsPerMinute * GameSettings.Instance.GetValue("additional", "period_minutes").AsDouble();
        }

        if (_autonomy?.ReadAiActivity(_details.PlayerSeat).F79 == true)
        {
            return false;
        }

        // 448AC0 applies a three-percent capacity cost once per minute in the campus controller.
        _periodIdleElapsed += delta;
        if (_periodIdleElapsed >= PeriodSecondsPerMinute)
        {
            int previousStamina = _periodStamina;
            int idleCost = (int)(PeriodCapacity * PeriodIdleStaminaFraction);
            int remainingStamina = previousStamina - idleCost;
            _periodStamina = Math.Clamp(remainingStamina, -1, MaximumPeriodStamina);
            _periodIdleElapsed = 0;
        }

        // 4F1340 expires an untimed period only after stamina becomes negative.
        return _periodStamina < 0;
    }

    private void ApplyConversationCost(CampusSocialOutcome? outcome)
    {
        if (TimedPeriod || outcome is not { Response: (int)CampusResponse.Accepted } result || result.InitiatorSeat != _details.PlayerSeat)
        {
            return;
        }

        _commandCosts ??= ReadCommandCosts();
        int row = result.Action switch
        {
            >= (int)CampusAction.Encourage and <= (int)CampusAction.StudyAtHome or >= (int)CampusAction.GoAway and <= (int)CampusAction.GatherAround => result.Action,
            >= FirstShiftedCostAction and <= (int)CampusAction.FollowMe => result.Action - 1,
            SpecialDoorEncounterAction => SpecialDoorCommandCostRow,
            FirstGroupCostAction or SecondGroupCostAction => result.Action - GroupCommandCostOffset,
            _ => -1,
        };
        if ((uint)row < _commandCosts.Length)
        {
            int previousStamina = _periodStamina;
            int remainingStamina = previousStamina - _commandCosts[row];
            _periodStamina = Math.Clamp(remainingStamina, -1, MaximumPeriodStamina);
        }
    }

    private static int[] ReadCommandCosts()
    {
        var data = Assets.Instance.ReadMember("jg2p00_00_00", "jg2_00_00_05.lst");
        if (data is null)
        {
            return [];
        }

        return Encoding.ASCII.GetString(data)
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(
                value => int.Parse(value, CultureInfo.InvariantCulture))
            .ToArray();
    }
}
