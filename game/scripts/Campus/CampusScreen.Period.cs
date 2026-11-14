using System.Globalization;
using System.Text;
using Godot;

public partial class CampusScreen
{
    private int[]? _commandCosts;
    private int _periodStamina;
    private double _periodIdleElapsed;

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
                ? 1 - _timeInPeriod / (60 * GameSettings.Instance.GetValue("additional", "period_minutes").AsDouble())
                : PeriodCapacity > 0 ? (double)_periodStamina / PeriodCapacity : 0;

            // 4E6F90/4E70A0 convert remaining capacity/time into integer HSV degrees, blue to red.
            return (int)(240 * Math.Clamp(remaining, 0, 1));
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

            return _timeInPeriod >= 60 * GameSettings.Instance.GetValue("additional", "period_minutes").AsDouble();
        }

        // 448AC0 applies a three-percent capacity cost once per minute in the campus controller.
        _periodIdleElapsed += delta;
        if (_periodIdleElapsed >= 60)
        {
            _periodStamina = Math.Clamp(_periodStamina - (int)(PeriodCapacity * 0.03f), -1, 999);
            _periodIdleElapsed = 0;
        }

        // 4F1340 expires an untimed period only after stamina becomes negative.
        return _periodStamina < 0;
    }

    private void ApplyConversationCost(CampusSocialOutcome? outcome)
    {
        if (TimedPeriod || outcome is not { Response: 1 } result || result.InitiatorSeat != _details.PlayerSeat)
        {
            return;
        }

        _commandCosts ??= ReadCommandCosts();
        int row = result.Action switch
        {
            >= 0 and <= 31 or >= 50 and <= 62 => result.Action,
            >= 32 and <= 49 => result.Action - 1,
            102 => 49,
            116 or 117 => result.Action - 48,
            _ => -1,
        };
        if ((uint)row < _commandCosts.Length)
        {
            _periodStamina = Math.Clamp(_periodStamina - _commandCosts[row], -1, 999);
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
