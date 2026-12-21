using AAReborn.Formats.AA2U;
using AAReborn.Formats.Reborn;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Modules;

internal sealed partial class AauModuleSession
{
    private const int MillisecondsPerSecond = 1000;
    internal const int UnknownRoom = -1;
    private const int UnknownPeriod = -1;
    private readonly LinkedList<DelayedWorldEvent> _delayedWorldEvents = [];
    private CampusWorld? _moduleWorld;
    private double _worldMilliseconds;

    internal void AttachWorld(CampusWorld world)
    {
        DetachWorld();
        _moduleWorld = world;
        world.RoomChanged += OnWorldRoomChanged;
    }

    internal void DetachWorld()
    {
        if (_moduleWorld is not { } world)
            return;

        world.RoomChanged -= OnWorldRoomChanged;
        _moduleWorld = null;
    }

    private void CloseWorld()
    {
        DetachWorld();
        _delayedWorldEvents.Clear();
    }

    private void OnWorldRoomChanged(int seat)
    {
        if (HasListeners(AauEventId.RoomChanged) && _game.ModuleMemberAt(seat) is not null)
            Dispatch(new AauTriggerEvent(AauEventId.RoomChanged, seat));
    }

    internal void AdvanceWorldTime(double delta)
    {
        // DEVIATION: original delays follow the process tick; now they follow the class playtime clock. Reason: respect gameplay pause and class lifetime.
        _worldMilliseconds += delta * MillisecondsPerSecond;
        DispatchDelays(false);
    }

    internal void ChangeWorldPeriod(int previous, int current)
    {
        DispatchDelays(true);
        _compatibility.CheckInvestigationsForPeriod();
        _compatibility.RestoreRosterReturns(current, this);

        if (HasListeners(AauEventId.PeriodEnded))
            Dispatch(new AauTriggerEvent(AauEventId.PeriodEnded, _game.ModulePlayerSeat, new PeriodChange(previous, current)));
    }

    internal void RecordInvestigationRemoval(CampusSpecialRemoval removal, Guid departingId)
    {
        _compatibility.RecordInvestigationRemoval(removal, departingId);
    }

    internal void DispatchCardExpelled(int seat)
    {
        int previousReturnCount = _compatibility.LegacyReturnCount();
        ModuleMember? departing = _members.GetValueOrDefault(seat);
        Dispatch(new AauTriggerEvent(AauEventId.CardExpelled, seat));

        if (!IsClosed && departing is not null && _members.GetValueOrDefault(seat) == departing)
            _compatibility.CaptureRosterReturn(seat, departing, previousReturnCount);
    }

    private uint WorldTick() => unchecked((uint)(ulong)_worldMilliseconds);

    private AauDelayedEventSave[] CaptureWorldDelays(ClassData details)
    {
        var delayedEvents = new List<AauDelayedEventSave>();

        foreach (DelayedWorldEvent scheduled in _delayedWorldEvents)
        {
            if (details.Roster.GetValueOrDefault(scheduled.Seat)?.CharacterId != scheduled.CharacterId)
                continue;

            delayedEvents.Add(new AauDelayedEventSave(scheduled.Seat, scheduled.CharacterId, scheduled.Deadline, scheduled.Context.Label)
            {
                Period = scheduled.Context.Period,
                Required = scheduled.Context.Required
            });
        }

        return delayedEvents.ToArray();
    }

    private void RestoreWorld(AauModuleWorldSave world)
    {
        _worldMilliseconds = world.ElapsedMilliseconds;
        AutoPlayer = world.AutoPlayer;
        GustEnabled = world.Gust;
        _encounterAiRequested = world.EncounterAiRequested;
        _encounterExitLocked = world.EncounterExitLocked;
        _condomOverride = world.ProtectionOverride;
        _condomValue = world.ProtectionValue;
        _playerEncounterTarget = world.PlayerEncounterTarget;

        foreach (AauDelayedEventSave delayed in world.DelayedEvents)
            _delayedWorldEvents.AddLast(new DelayedWorldEvent(delayed.Seat, delayed.CharacterId, delayed.Deadline, new DelayContext(delayed.Label, delayed.Period, delayed.Required)));

        _game.RestoreModuleRosterChanges(world.RosterChanges);
    }

    private AauModuleWorldSave CaptureWorld(ClassData details) => new(_worldMilliseconds, AutoPlayer, CaptureWorldDelays(details), _game.CaptureModuleRosterChanges())
    {
        Members = CaptureWorldMembers(details),
        Gust = GustEnabled,
        EncounterAiRequested = _encounterAiRequested,
        EncounterExitLocked = _encounterExitLocked,
        ProtectionOverride = _condomOverride,
        ProtectionValue = _condomValue,
        PlayerEncounterTarget = _playerEncounterTarget
    };

    private void QueueDelay(Invocation invocation, AauValue[] operands, bool required)
    {
        int seat = invocation.Owner;

        if (_game.ModuleMemberAt(seat)?.CharacterId != invocation.OwnerId)
            return;

        uint deadline = unchecked(WorldTick() + (uint)operands[0].Integer);
        var scheduled = new DelayedWorldEvent(seat, invocation.OwnerId, deadline, new DelayContext(operands[1].String, _game.ModuleCurrentPeriod, required));

        for (LinkedListNode<DelayedWorldEvent>? pending = _delayedWorldEvents.First; pending is not null; pending = pending.Next)
        {
            if (pending.Value.Deadline >= deadline)
            {
                _delayedWorldEvents.AddBefore(pending, scheduled);

                return;
            }
        }

        _delayedWorldEvents.AddLast(scheduled);
    }

    private void DispatchDelays(bool requiredOnly)
    {
        LinkedListNode<DelayedWorldEvent>? next = _delayedWorldEvents.First;
        uint now = WorldTick();

        if (next is null || (!requiredOnly && next.Value.Deadline >= now))
            return;

        bool topLevel = _eventBudget is null;
        _eventBudget ??= new AauExecutionBudget();

        try
        {
            while (next is { } pending)
            {
                DelayedWorldEvent scheduled = pending.Value;

                if (!requiredOnly && scheduled.Deadline >= now)
                    return;

                // DEVIATION: original's scan can stall at an optional timer; now it skips optional timers. Reason: optional work can spill to the next period.
                if (requiredOnly && !scheduled.Context.Required)
                {
                    next = pending.Next;

                    continue;
                }

                try
                {
                    if (_game.ModuleMemberAt(scheduled.Seat)?.CharacterId == scheduled.CharacterId)
                        Dispatch(new AauTriggerEvent(AauEventId.DelayedExecution, scheduled.Seat, scheduled.Context));
                }
                finally
                {
                    next = pending.Next;
                    pending.List?.Remove(pending);
                }
            }
        }
        catch (AauExecutionLimitException) when (topLevel)
        {
        }
        finally
        {
            if (topLevel)
            {
                _eventBudget = null;
                _limitAttributed = false;
            }
        }
    }

    private int CurrentRoom(int seat)
    {
        if (_moduleWorld is not { } world || _game.ModuleMemberAt(seat) is null)
            return UnknownRoom;

        return seat == _game.ModulePlayerSeat ? world.PlayerLocation.Room : world.Location(seat)?.Room ?? UnknownRoom;
    }

    private int PlayerRoomTarget(AauEventId eventId)
    {
        if (eventId is not (AauEventId.NpcResponse or AauEventId.NpcAfterResponse))
            return UnknownRoom;

        return _moduleWorld?.PlayerTravel.DestinationRoom ?? UnknownRoom;
    }

    private int LocationTarget(int seat) => seat == _game.ModulePlayerSeat && _moduleWorld?.PlayerTravel.DestinationRoom is { } destination ? destination : _game.Social.ActiveAutonomy?.ModuleDestination(seat) ?? UnknownRoom;

    static partial void AddWorldOperations(Operations operations)
    {
        operations.Action(AauActionOpcode.SetPeriodTimer, static (invocation, operands) => invocation.Session._game.ModuleCampusClock?.SetElapsedSeconds(operands[0].Integer));
        operations.Action(AauActionOpcode.EmitDelayedOptionalEvent, static (invocation, operands) => invocation.Session.QueueDelay(invocation, operands, false));
        operations.Action(AauActionOpcode.EmitDelayedRequiredEvent, static (invocation, operands) => invocation.Session.QueueDelay(invocation, operands, true));
        operations.Expression(AauIntegerOpcode.GetDaysPassed, static (invocation, _) => new AauValue(invocation.Session._game.ModuleCycleDay - 1));
        operations.Expression(AauIntegerOpcode.GetCurrentDay, static (invocation, _) => new AauValue((int)invocation.Session._game.Weekday));
        operations.Expression(AauIntegerOpcode.GetCurrentPeriod, static (invocation, _) => new AauValue(invocation.Session._game.ModuleCurrentPeriod));
        operations.Expression(AauIntegerOpcode.GetStartingPeriod, static (invocation, _) => new AauValue((invocation.Signal.Context as PeriodChange)?.Current ?? 0));
        operations.Expression(AauIntegerOpcode.GetEndingPeriod, static (invocation, _) => new AauValue((invocation.Signal.Context as PeriodChange)?.Previous ?? 0));
        operations.Expression(AauIntegerOpcode.GetPeriodTimer, static (invocation, _) => new AauValue(invocation.Session._game.ModuleCampusClock?.ElapsedSeconds ?? 0));
        operations.Expression(AauIntegerOpcode.GetNpcCurrentRoom, static (invocation, operands) => new AauValue(invocation.Session.CurrentRoom(operands[0].Integer)));
        operations.Expression(AauIntegerOpcode.GetMLocationTarget, static (invocation, operands) => new AauValue(invocation.Session.LocationTarget(operands[0].Integer)));
        operations.Expression(AauIntegerOpcode.GetEventPreviousRoom, static (_, _) => new AauValue(UnknownRoom));
        operations.Expression(AauIntegerOpcode.GetPCRoomTarget, static (invocation, _) => new AauValue(invocation.Session.PlayerRoomTarget(invocation.Signal.Id)));
        operations.Expression(AauBooleanOpcode.IsPrivateRoom, static (_, operands) => new AauValue(operands[0].Integer is >= (int)CampusRoom.MaleHome and <= (int)CampusRoom.AthleticFieldPrivateRoom));
        operations.Expression(AauIntegerOpcode.GetDelayedEventPeriod, static (invocation, _) => new AauValue((invocation.Signal.Context as DelayContext)?.Period ?? UnknownPeriod));
        operations.Expression(AauBooleanOpcode.GetDelayedEventRequired, static (invocation, _) => new AauValue((invocation.Signal.Context as DelayContext)?.Required ?? false));
        operations.Expression(AauStringOpcode.GetDelayedEventLabel, static (invocation, _) => new AauValue((invocation.Signal.Context as DelayContext)?.Label ?? ""));
    }

    private sealed record PeriodChange(int Previous, int Current) : AauEventContext;
    private sealed record DelayContext(string Label, int Period, bool Required) : AauEventContext;
    private sealed record DelayedWorldEvent(int Seat, Guid CharacterId, uint Deadline, DelayContext Context);
}