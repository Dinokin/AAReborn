internal sealed partial class CampusAutonomy
{
    private readonly HashSet<int> _manualInteractionSeats = [];

    internal void SetManualInteractionSeats(IEnumerable<int> seats)
    {
        _manualInteractionSeats.Clear();
        global::System.Collections.Generic.HashSet<int> receiverManualInteractionSeats = _manualInteractionSeats;
        global::System.Collections.Generic.IEnumerable<int> computedOther = seats.Where(
            _class.Roster.ContainsKey);
        receiverManualInteractionSeats.UnionWith(computedOther);
    }

    private bool IsManualInteractionReserved(int seat)
    {
        return _manualInteractionSeats.Contains(seat);
    }

    private bool IsApproachingManualIntervention(Routine routine)
    {
        return routine.Plan.Action is >= (int)CampusAction.ConversationIntervention and <= LastNativeInterruptionAction &&
            routine.Stage != Stage.PlayerPrompt && routine.Plan.TargetSeat is { } selected && routine.Plan.AboutSeat is { } other &&
            (IsManualPlayer(selected) || IsManualPlayer(other));
    }

    private bool IsManualRoutineHeld(Routine routine)
    {
        bool doorFollower = routine.FollowingPlayer && _doorFollower == routine.Seat;

        return _manualInteractionSeats.Contains(routine.Seat) ||
        !IsApproachingManualIntervention(routine) && !IsOrdinaryLink(routine) &&
        (!routine.ObservingFight && !doorFollower && routine.Plan.TargetSeat is { } target && _manualInteractionSeats.Contains(target) ||
         routine.Plan.Action is >= FirstNativeInterruptionAction and <= LastNativeInterruptionAction && routine.Plan.AboutSeat is { } other && _manualInteractionSeats.Contains(other));
    }
}
