internal sealed partial class CampusAutonomy
{
    private const int NativeEncounterInterruptionAction113 = 113;
    private CampusThreeCharacterEncounter? _threeCharacterEncounter;

    private bool IsThreeCharacterParticipant(int seat)
    {
        return _threeCharacterEncounter is { } encounter &&
            (seat == encounter.InitiatorSeat || seat == encounter.RecipientSeat || seat == encounter.ThirdSeat);
    }

    internal void BeginThreeCharacterEncounter(CampusThreeCharacterEncounter encounter)
    {
        foreach (int seat in new[]
        {
            encounter.InitiatorSeat,
            encounter.RecipientSeat,
            encounter.ThirdSeat
        })
        {
            var activity = ReadAiActivity(seat);
            _encounterRoleFlags[seat] = new(activity.Flag2D, activity.Flag2E);
            _encounterContinuations.Remove(seat);
            _encounterReactionActors.Remove(seat);
            _encounterParticipants.Add(seat);
            int partner = seat == encounter.RecipientSeat ? encounter.InitiatorSeat : encounter.RecipientSeat;
            _actors.SetMotion(
                seat,
                false,
                action: NativeThreeCharacterAction115,
                partner: partner);
        }

        _threeCharacterEncounter = encounter;
    }

    internal void EndThreeCharacterEncounter(bool assignIdle = true)
    {
        if (_threeCharacterEncounter is not { } encounter)
        {
            return;
        }

        _threeCharacterEncounter = null;
        foreach (int seat in new[]
        {
            encounter.InitiatorSeat,
            encounter.RecipientSeat,
            encounter.ThirdSeat
        })
        {
            _encounterParticipants.Remove(seat);
            _encounterRoleFlags.Remove(seat);
            _encounterReactionActors.Remove(seat);
            _actors.SetMotion(seat, false);
            if (assignIdle && !IsManualPlayer(seat))
            {
                _ready[seat] = _clock + IdleDelay(seat, suppressTurn: true);
            }
        }
    }

    internal CampusEncounterRequest? BeginPlayerEncounterInterruption(int selected, int other)
    {
        var routine = ActiveConversation(selected);
        if (routine is null || !_npcEncounters.TryGetValue(routine, out var encounter))
        {
            return null;
        }

        var request = encounter.Session.Request;
        foreach (int seat in new[]
        {
            selected,
            other
        })
        {
            var activity = ReadAiActivity(seat);
            _encounterRoleFlags[seat] = new(activity.Flag2D, activity.Flag2E);
        }

        CancelNpcEncounter(routine);
        _routines.Remove(routine.Seat);
        int player = _class.PlayerSeat;
        _social.CompletePublicMeetingContact(
            player,
            selected,
            request.Room,
            Draw);
        _social.RecordEncounterInterruptionContacts(player, selected, other);
        foreach (int seat in new[]
        {
            selected,
            other
        })
        {
            int partner = seat == selected ? _class.PlayerSeat : selected;
            _actors.SetMotion(
                seat,
                false,
                action: NativeEncounterInterruptionAction113,
                partner: partner);
        }

        return request;
    }

    internal void CancelPlayerEncounterInterruption(CampusEncounterRequest request)
    {
        foreach (int seat in new[]
        {
            request.InitiatorSeat,
            request.RecipientSeat
        })
        {
            _encounterRoleFlags.Remove(seat);
            _encounterReactionActors.Remove(seat);
            _encounterContinuations.Remove(seat);
            _encounterParticipants.Remove(seat);
            _manualAiActivities.Remove(seat);
            _actors.SetMotion(seat, false);
            _ready[seat] = _clock + IdleDelay(seat, suppressTurn: true);
        }
    }

    internal void CompletePlayerEncounterInterruption(CampusEncounterInterruptionResult result)
    {
        var task = result.Interruption;
        if (task.Action == (int)CampusAction.JoinThreeCharacterEncounter)
        {
            EndThreeCharacterEncounter();

            return;
        }

        if (task.Action == (int)CampusAction.ContestEncounter && result.WinnerSeat is { } winner)
        {
            int loser = winner == task.ObserverSeat ? task.TargetSeat : task.ObserverSeat;
            _encounterContinuations[loser] = new(winner, task.OtherSeat);
        }
        foreach (int seat in new[]
        {
            task.ObserverSeat,
            task.TargetSeat,
            task.OtherSeat
        })
        {
            if (task.Action != (int)CampusAction.ContestEncounter)
            {
                _encounterRoleFlags.Remove(seat);
            }

            _encounterReactionActors.Remove(seat);
            _actors.SetMotion(seat, false);
            if (!IsManualPlayer(seat))
            {
                _ready[seat] = _clock + IdleDelay(seat, suppressTurn: true);
            }
        }
    }
}
