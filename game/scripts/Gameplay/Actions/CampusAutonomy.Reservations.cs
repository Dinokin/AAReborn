namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private readonly HashSet<int> _manualInteractionSeats = [];

    internal void SetManualInteractionSeats(IEnumerable<int> seats)
    {
        _manualInteractionSeats.Clear();
        _manualInteractionSeats.UnionWith(seats.Where(_class.Roster.ContainsKey));
    }

    private bool IsManualInteractionReserved(int seat)
    {
        return _manualInteractionSeats.Contains(seat);
    }

    private bool IsApproachingManualIntervention(Routine routine)
    {
        return routine.Plan.Action is >= FirstNativeInterruptionAction and <= LastNativeInterruptionAction &&
            routine.Stage != RoutineStage.PlayerPrompt && routine.Plan.TargetSeat is { } selected && routine.Plan.AboutSeat is { } aboutSeat &&
            (IsManualPlayer(selected) || IsManualPlayer(aboutSeat));
    }

    private bool IsManualRoutineHeld(Routine routine)
    {
        bool followsReservedPlayer = routine.FollowingPlayer && _doorFollower == routine.Seat ||
            routine.FollowsActivityLeader && routine.Plan.TargetSeat == _class.PlayerSeat;

        return _manualInteractionSeats.Contains(routine.Seat) ||
        !IsApproachingManualIntervention(routine) && !IsOrdinaryLink(routine) &&
        (!routine.ObservingFight && !followsReservedPlayer && routine.Plan.TargetSeat is { } targetSeat && _manualInteractionSeats.Contains(targetSeat) ||
         routine.Plan.Action is >= FirstNativeInterruptionAction and <= LastNativeInterruptionAction && routine.Plan.AboutSeat is { } aboutSeat && _manualInteractionSeats.Contains(aboutSeat));
    }
}
