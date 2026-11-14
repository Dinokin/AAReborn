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
        return routine.Plan.Action is 64 or 65 &&
            routine.Stage != Stage.PlayerPrompt && routine.Plan.TargetSeat is { } selected && routine.Plan.AboutSeat is { } other &&
            (IsManualPlayer(selected) || IsManualPlayer(other));
    }

    private bool IsManualRoutineHeld(Routine routine)
    {
        return _manualInteractionSeats.Contains(routine.Seat) ||
        !IsApproachingManualIntervention(routine) && !IsOrdinaryLink(routine) &&
        (!routine.ObservingFight && routine.Plan.TargetSeat is { } target && _manualInteractionSeats.Contains(target) ||
         routine.Plan.Action is 63 or 64 or 65 && routine.Plan.AboutSeat is { } other && _manualInteractionSeats.Contains(other));
    }
}
