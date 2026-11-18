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
        return routine.Plan.Action is >= (int)CampusAction.ConversationIntervention and <= LastNativeInterruptionAction &&
            routine.Stage != RoutineStage.PlayerPrompt && routine.Plan.TargetSeat is { } selected && routine.Plan.AboutSeat is { } aboutSeat &&
            (IsManualPlayer(selected) || IsManualPlayer(aboutSeat));
    }

    private bool IsManualRoutineHeld(Routine routine)
    {
        bool doorFollower = routine.FollowingPlayer && _doorFollower == routine.Seat;

        return _manualInteractionSeats.Contains(routine.Seat) ||
        !IsApproachingManualIntervention(routine) && !IsOrdinaryLink(routine) &&
        (!routine.ObservingFight && !doorFollower && routine.Plan.TargetSeat is { } targetSeat && _manualInteractionSeats.Contains(targetSeat) ||
         routine.Plan.Action is >= FirstNativeInterruptionAction and <= LastNativeInterruptionAction && routine.Plan.AboutSeat is { } aboutSeat && _manualInteractionSeats.Contains(aboutSeat));
    }
}
