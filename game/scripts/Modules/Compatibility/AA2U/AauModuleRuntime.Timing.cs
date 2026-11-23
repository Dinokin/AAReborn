using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;

namespace AAReborn.Modules.Compatibility.AA2U;

internal sealed record AauPeriodBoundary(int Ending, int Starting);
internal sealed record AauDelayedExecution(string Label, int Period, bool Required);

internal sealed partial record AauTriggerEvent
{
    internal AauPeriodBoundary? PeriodBoundary
    {
        get; init;
    }
    internal AauDelayedExecution? DelayedExecution
    {
        get; init;
    }
}

internal sealed partial class AauModuleRuntime
{
    private enum OutsideCampusPeriod
    {
        Morning = 0,
        Sleep = 10
    }

    private enum TimingAction
    {
        EmitOptional = 139,
        EmitRequired = 140
    }

    private enum TimingIntegerExpression
    {
        StartingPeriod = 17,
        EndingPeriod = 18,
        DaysPassed = 47,
        CurrentDay = 48,
        CurrentPeriod = 49,
        Room = 97,
        PreviousRoom = 99,
        PeriodTimer = 120,
        DelayedPeriod = 151
    }

    private const int DelayedRequired = 51;
    private const int DelayedLabel = 23;
    private const int UnplacedRoom = -1;
    private const int MaximumDelayedEventsPerPass = 256;
    private static readonly long TimingOrigin = Environment.TickCount64;

    private sealed record DelayedTrigger(uint Deadline, AauTriggerEvent TriggerEvent);

    // DEVIATION: original stores delays in process-wide state; now the active class owns its queue. Reason: preserve seat references within the class that scheduled them.
    private readonly LinkedList<DelayedTrigger> _delayedTriggers = [];
    private uint _timingMilliseconds;
    private int _timingPeriod = (int)CampusPeriod.Home;
    private int _timingCycleDay = 1;
    private DayOfWeek _timingWeekday;
    private int _timingPeriodSeconds;
    private const int PeriodMillisecondsPerSecond = 1000;
    private int? _scriptPeriodMilliseconds;

    internal void InitializeTiming(ClassData details, CampusPeriod period)
    {
        SetTimingPeriod(details, (int)period);
        _timingMilliseconds = ReadTimingClock();
    }

    internal void TickTiming()
    {
        TickTiming(ReadTimingClock());
    }

    internal void TickTiming(uint milliseconds)
    {
        _timingMilliseconds = milliseconds;
        DispatchDelayedTriggers(requiredOnly: false);
    }

    internal void BeginTimingSleep(ClassData details)
    {
        ChangeTimingPeriod(details, (int)OutsideCampusPeriod.Sleep);
    }

    internal void BeginTimingMorning(ClassData details)
    {
        // Native day rollover writes period 0 outside the call intercepted by the period-end hook.
        SetTimingPeriod(details, (int)OutsideCampusPeriod.Morning);
    }

    internal void ChangeTimingPeriod(ClassData details, CampusPeriod period)
    {
        ChangeTimingPeriod(details, (int)period);
    }

    internal void SetTimingPeriodElapsed(CampusPeriod period, double seconds)
    {
        if (_timingPeriod == (int)period && _scriptPeriodMilliseconds is null)
            _timingPeriodSeconds = (int)seconds;
    }

    internal void SetModulePeriodTimer(int seconds)
    {
        int milliseconds = unchecked(seconds * PeriodMillisecondsPerSecond);
        _scriptPeriodMilliseconds = milliseconds;
        _timingPeriodSeconds = milliseconds / PeriodMillisecondsPerSecond;
    }

    internal double? ConsumePeriodTimer(CampusPeriod period)
    {
        if (_timingPeriod != (int)period || _scriptPeriodMilliseconds is not { } milliseconds)
            return null;

        _scriptPeriodMilliseconds = null;

        return milliseconds / (double)PeriodMillisecondsPerSecond;
    }

    internal void EnterTimingRoom(int seat, int room)
    {
        if (SetTimingRoom(seat, room) && room != UnplacedRoom)
            Dispatch(new(AauEventId.CardChangedRoom, seat));
    }

    internal bool SetTimingRoom(int seat, int room)
    {
        if (!_cards.TryGetValue(seat, out var card) || card.TimingRoom == room)
            return false;

        card.TimingRoom = room;

        return true;
    }

    private void ChangeTimingPeriod(ClassData details, int period)
    {
        if (_timingPeriod == period)
            return;

        int endingPeriod = _timingPeriod;
        SetTimingPeriod(details, period);
        DispatchDelayedTriggers(requiredOnly: true);
        int playerSeat = _cards.ContainsKey(details.PlayerSeat) ? details.PlayerSeat : -1;
        _lua?.Emit("period", new(period), new(endingPeriod));
        Dispatch(new(AauEventId.PeriodEnded, playerSeat)
        {
            PeriodBoundary = new(endingPeriod, period)
        });
    }

    private void SetTimingPeriod(ClassData details, int period)
    {
        _timingPeriod = period;
        _timingCycleDay = details.CycleDay;
        _timingWeekday = details.Weekday;
        _timingPeriodSeconds = 0;
        _scriptPeriodMilliseconds = null;
    }

    private static uint ReadTimingClock()
    {
        return unchecked((uint)(Environment.TickCount64 - TimingOrigin));
    }

    private void ScheduleDelayedTrigger(int seat, int delay, string label, bool required)
    {
        uint deadline = unchecked(_timingMilliseconds + (uint)delay);
        var triggerEvent = new AauTriggerEvent(AauEventId.DelayedExecution, seat) { DelayedExecution = new(label, _timingPeriod, required) };
        var entry = new DelayedTrigger(deadline, triggerEvent);
        var next = _delayedTriggers.First;
        // AAU prepends entries before its stable sort, so equal deadlines put the latest request first.
        while (next is not null && next.Value.Deadline < deadline)
            next = next.Next;

        if (next is null)
            _delayedTriggers.AddLast(entry);
        else
            _delayedTriggers.AddBefore(next, entry);
    }

    private void DispatchDelayedTriggers(bool requiredOnly)
    {
        int dispatched = 0;
        var pending = _delayedTriggers.First;
        while (pending is not null && (requiredOnly || pending.Value.Deadline < _timingMilliseconds))
        {
            // DEVIATION: original stalls its period transition at the first optional entry; now advances past it. Reason: optional delays carry over and the transition can complete.
            if (requiredOnly && !pending.Value.TriggerEvent.DelayedExecution!.Required)
            {
                pending = pending.Next;
                continue;
            }

            Dispatch(pending.Value.TriggerEvent);
            var next = pending.Next;
            _delayedTriggers.Remove(pending);
            pending = next;
            // DEVIATION: original has no dispatch cap; now leaves remaining entries queued after the limit. Reason: required delays can reschedule themselves during the period transition.
            if (++dispatched == MaximumDelayedEventsPerPass)
                break;
        }
    }

    private static bool SupportsTimingAction(int id)
    {
        return (TimingAction)id is TimingAction.EmitOptional or TimingAction.EmitRequired;
    }

    private static bool SupportsTimingExpression(AauValueType type, int id)
    {
        return type switch
        {
            AauValueType.Integer => (TimingIntegerExpression)id is TimingIntegerExpression.StartingPeriod or TimingIntegerExpression.EndingPeriod
                or TimingIntegerExpression.DaysPassed or TimingIntegerExpression.CurrentDay or TimingIntegerExpression.CurrentPeriod
                or TimingIntegerExpression.Room or TimingIntegerExpression.PreviousRoom or TimingIntegerExpression.PeriodTimer or TimingIntegerExpression.DelayedPeriod,
            AauValueType.Boolean => id == DelayedRequired,
            AauValueType.String => id == DelayedLabel,
            _ => false
        };
    }

    private sealed partial class CardState
    {
        internal int TimingRoom { get; set; } = UnplacedRoom;
    }

    private sealed partial class AauInvocation
    {
        private void ExecuteTimingAction(int id, AauValue[] arguments)
        {
            bool required = (TimingAction)id switch
            {
                TimingAction.EmitOptional => false,
                TimingAction.EmitRequired => true,
                _ => throw new InvalidDataException($"AA2U timing action {id} was not bound.")
            };
            runtime.ScheduleDelayedTrigger(card.Seat, arguments[0].Integer, arguments[1].String, required);
        }

        private AauValue EvaluateTimingExpression(AauValueType type, int id, AauValue[] arguments)
        {
            return type switch
            {
                AauValueType.Integer => TimingInteger((TimingIntegerExpression)id, arguments),
                AauValueType.Boolean when id == DelayedRequired => new(triggerEvent.DelayedExecution?.Required ?? false),
                AauValueType.String when id == DelayedLabel => new(triggerEvent.DelayedExecution?.Label ?? ""),
                _ => throw new InvalidDataException($"AA2U timing expression {type}/{id} was not bound.")
            };
        }

        private AauValue TimingInteger(TimingIntegerExpression id, AauValue[] arguments)
        {
            return id switch
            {
                TimingIntegerExpression.StartingPeriod => new(triggerEvent.PeriodBoundary?.Starting ?? 0),
                TimingIntegerExpression.EndingPeriod => new(triggerEvent.PeriodBoundary?.Ending ?? 0),
                TimingIntegerExpression.DaysPassed => new(runtime._timingCycleDay - 1),
                TimingIntegerExpression.CurrentDay => new((int)runtime._timingWeekday),
                TimingIntegerExpression.CurrentPeriod => new(runtime._timingPeriod),
                TimingIntegerExpression.Room => new(runtime._cards.GetValueOrDefault(arguments[0].Integer)?.TimingRoom ?? UnplacedRoom),
                TimingIntegerExpression.PreviousRoom => new(UnplacedRoom),
                TimingIntegerExpression.PeriodTimer => new(runtime._timingPeriodSeconds),
                TimingIntegerExpression.DelayedPeriod => new(triggerEvent.DelayedExecution?.Period ?? -1),
                _ => throw new InvalidDataException($"AA2U timing integer expression {(int)id} was not bound.")
            };
        }
    }
}
