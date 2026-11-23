using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    internal void PrepareModulePlayerSwitch(int seat)
    {
        CancelPlayerActivity();
        if (!AutoPlayerActive)
            InterruptForPlayer(seat);
    }

    private readonly HashSet<Routine> _changedByModules = [];

    private sealed partial class Routine
    {
        internal bool CancelledByModule;
    }

    internal void CancelModuleNpcAction(int seat)
    {
        if (!_routines.TryGetValue(seat, out var routine))
            return;

        routine.CancelledByModule = true;
        _changedByModules.Add(routine);
    }

    internal void ChangeModuleDestination(int seat, int room)
    {
        if (!_routines.TryGetValue(seat, out var routine))
            return;

        routine.Plan = routine.Plan with
        {
            ModuleDestination = room
        };
        if (routine.Plan.TargetSeat.HasValue || routine.Gathering is not null || routine.Stage is RoutineStage.Acting or RoutineStage.PlayerPrompt)
            return;

        routine.Plan = routine.Plan with
        {
            Room = room
        };
        _changedByModules.Add(routine);
    }

    internal void ChangeModuleTopicRoom(int seat, int room)
    {
        if (_routines.TryGetValue(seat, out var routine) && routine.Plan.Action == (int)CampusAction.MeetLater)
            routine.Plan = routine.Plan with
            {
                OrderRoom = room
            };
    }

    internal int? ModuleDestination(int seat)
    {
        return _routines.TryGetValue(seat, out var routine) && !routine.CancelledByModule ? routine.Plan.ModuleDestination ?? routine.Plan.Room : null;
    }

    internal int ModuleNpcStatus(int seat)
    {
        if (_routines.GetValueOrDefault(seat)?.CancelledByModule == true)
            return (int)CampusAiState.Idle;

        var activity = ReadAiActivity(seat);

        return activity.AiState == (int)CampusAiState.Unknown && _class.Roster.ContainsKey(seat) ? (int)CampusAiState.Idle : activity.AiState;
    }

    internal int ModuleNpcTarget(int seat)
    {
        if (_routines.GetValueOrDefault(seat)?.CancelledByModule == true)
            return NoActivitySeat;

        int? target = ReadAiActivity(seat).ControllerTargetSeat;

        return target is { } targetSeat && _class.Roster.ContainsKey(targetSeat) ? targetSeat : NoActivitySeat;
    }

    internal int ModuleLocationTarget(int seat)
    {
        return _routines.TryGetValue(seat, out var routine) && !routine.CancelledByModule && routine.Plan.TargetSeat is null ? routine.Plan.Room : NoRoutineRoom;
    }

    internal int? ModuleTopicRoom(int seat)
    {
        return _routines.GetValueOrDefault(seat)?.Plan.OrderRoom;
    }

    private void ApplyAauRoutineChanges()
    {
        if (_changedByModules.Count == 0)
            return;

        var pending = _changedByModules.ToArray();
        _changedByModules.Clear();
        foreach (var routine in pending)
        {
            if (_routines.GetValueOrDefault(routine.Seat) != routine)
                continue;
            if (routine.CancelledByModule)
                Finish(routine);
            else
            {
                routine.Points.Clear();
                routine.Stage = RoutineStage.PendingRoute;
                _world.SetMotion(routine.Seat, new(false) { Action = routine.Plan.Action });
            }
        }
    }
}
