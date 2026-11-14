internal sealed partial class CampusAutonomy
{
    internal void ForgetRemovedClassmate(int seat)
    {
        foreach (var gathering in _gatherings.Where(
            task => task.Includes(seat)).ToArray())
        {
            foreach (var routine in _routines.Values.Where(
                item => item.Gathering == gathering).ToArray())
            {
                Finish(routine);
            }

            _gatherings.Remove(gathering);
        }
        foreach (var routine in _routines.Values.Where(
            item => item.Seat == seat ||
            item.Plan.TargetSeat == seat || item.Plan.AboutSeat == seat).ToArray())
        {
            Finish(routine);
        }

        _ready.Remove(seat);
        _publicContactIdle.Remove(seat);
        _visitedClassroom.Remove(seat);
        _encounterObservationTime.Remove(seat);
        _encounterIgnoredBy.Remove(seat);
        _encounterParticipants.Remove(seat);
    }
}
