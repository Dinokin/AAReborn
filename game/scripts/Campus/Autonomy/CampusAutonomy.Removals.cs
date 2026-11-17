internal sealed partial class CampusAutonomy
{
    internal void ForgetRemovedClassmate(int seat)
    {
        foreach (var gathering in _gatherings.Where(
            task => task.Includes(seat)).ToArray())
        {
            if (gathering.Action == EncounterGroupAction && HasManualPlayer(gathering))
            {
                CancelPlayerActivity();

                continue;
            }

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
        _greetingStartled.Remove(seat);
        if (_promisedDateActivity?.Companion == seat || _class.PlayerSeat == seat)
        {
            _promisedDateActivity = null;
        }
        _manualGreetingRoutines.Remove(seat);
        _idleGreetingPoses.Remove(seat);
        _aggregatePerceivedSeats.Remove(seat);
        foreach (int observer in _aggregatePerceivedSeats.Keys.ToArray())
        {
            _aggregatePerceivedSeats[observer] = _aggregatePerceivedSeats[observer].Where(
                target => target != seat).ToArray();
        }
        _publicContactIdle.Remove(seat);
        _visitedClassroom.Remove(seat);
        _encounterObservationTime.Remove(seat);
        _encounterParticipantElapsed.Remove(seat);
        _encounterRoleFlags.Remove(seat);
        _encounterReactionActors.Remove(seat);
        foreach (int owner in _encounterContinuations.Where(
            entry => entry.Key == seat || entry.Value.WinnerSeat == seat || entry.Value.OtherSeat == seat)
            .Select(
                entry => entry.Key)
            .ToArray())
        {
            _encounterContinuations.Remove(owner);
        }

        _encounterParticipants.Remove(seat);
    }
}
