using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int PlayerEncounterInterruptionMotionAction = 113;
    private CampusThreeCharacterEncounter? _threeCharacterEncounter;

    private bool IsThreeCharacterParticipant(int participantSeat)
    {
        return _threeCharacterEncounter is { } encounter &&
            (participantSeat == encounter.InitiatorSeat || participantSeat == encounter.RecipientSeat || participantSeat == encounter.ThirdSeat);
    }

    internal void BeginThreeCharacterEncounter(CampusThreeCharacterEncounter encounter)
    {
        foreach (int participantSeat in new[]
        {
            encounter.InitiatorSeat,
            encounter.RecipientSeat,
            encounter.ThirdSeat
        })
        {
            var activity = ReadAiActivity(participantSeat);
            _encounterRoleFlags[participantSeat] = new(activity.ForcedEncounterAggressor, activity.ForcedEncounterRecipient);
            _encounterContinuations.Remove(participantSeat);
            _encounterReactionActors.Remove(participantSeat);
            _encounterParticipants.Add(participantSeat);
            int partner = participantSeat == encounter.RecipientSeat ? encounter.InitiatorSeat : encounter.RecipientSeat;
            _world.SetMotion(participantSeat, new(false)
            {
                Action = ThreeCharacterEncounterAction,
                Partner = partner
            });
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
        foreach (int participantSeat in new[]
        {
            encounter.InitiatorSeat,
            encounter.RecipientSeat,
            encounter.ThirdSeat
        })
        {
            _encounterParticipants.Remove(participantSeat);
            _encounterRoleFlags.Remove(participantSeat);
            _encounterReactionActors.Remove(participantSeat);
            _world.SetMotion(participantSeat, new(false));
            if (assignIdle && !IsManualPlayer(participantSeat))
            {
                _ready[participantSeat] = _clock + IdleDelay(participantSeat, suppressTurn: true);
            }
        }
    }

    internal CampusEncounterRequest? BeginPlayerEncounterInterruption(int selected, int otherSeat)
    {
        var routine = ActiveConversation(selected);
        if (routine is null || !_npcEncounters.TryGetValue(routine, out var encounter))
        {
            return null;
        }

        var request = encounter.Session.Request;
        foreach (int originalParticipantSeat in new[]
        {
            selected,
            otherSeat
        })
        {
            var activity = ReadAiActivity(originalParticipantSeat);
            _encounterRoleFlags[originalParticipantSeat] = new(activity.ForcedEncounterAggressor, activity.ForcedEncounterRecipient);
        }

        CancelNpcEncounter(routine);
        _routines.Remove(routine.Seat);
        int player = _class.PlayerSeat;
        _social.CompletePublicMeetingContact(
            player,
            selected,
            request.EncounterRoom,
            _draw);
        _social.RecordEncounterInterruptionContacts(player, selected, otherSeat);
        foreach (int originalParticipantSeat in new[]
        {
            selected,
            otherSeat
        })
        {
            int partner = originalParticipantSeat == selected ? _class.PlayerSeat : selected;
            _world.SetMotion(originalParticipantSeat, new(false)
            {
                Action = PlayerEncounterInterruptionMotionAction,
                Partner = partner
            });
        }

        return request;
    }

    internal void CancelPlayerEncounterInterruption(CampusEncounterRequest request)
    {
        foreach (int originalParticipantSeat in new[]
        {
            request.InitiatorSeat,
            request.RecipientSeat
        })
        {
            _encounterRoleFlags.Remove(originalParticipantSeat);
            _encounterReactionActors.Remove(originalParticipantSeat);
            _encounterContinuations.Remove(originalParticipantSeat);
            _encounterParticipants.Remove(originalParticipantSeat);
            _manualAiActivities.Remove(originalParticipantSeat);
            _world.SetMotion(originalParticipantSeat, new(false));
            _ready[originalParticipantSeat] = _clock + IdleDelay(originalParticipantSeat, suppressTurn: true);
        }
    }

    internal void CompletePlayerEncounterInterruption(CampusEncounterInterruptionResult interruptionResult)
    {
        var task = interruptionResult.Interruption;
        if (task.ActionId == (int)CampusAction.JoinThreeCharacterEncounter)
        {
            EndThreeCharacterEncounter();

            return;
        }

        if (task.ActionId == (int)CampusAction.ContestEncounter && interruptionResult.WinnerSeat is { } winner)
        {
            int loser = winner == task.ObserverSeat ? task.TargetSeat : task.ObserverSeat;
            _encounterContinuations[loser] = new(winner, task.OtherSeat);
        }
        foreach (int participantSeat in new[]
        {
            task.ObserverSeat,
            task.TargetSeat,
            task.OtherSeat
        })
        {
            if (task.ActionId != (int)CampusAction.ContestEncounter)
            {
                _encounterRoleFlags.Remove(participantSeat);
            }

            _encounterReactionActors.Remove(participantSeat);
            _world.SetMotion(participantSeat, new(false));
            if (!IsManualPlayer(participantSeat))
            {
                _ready[participantSeat] = _clock + IdleDelay(participantSeat, suppressTurn: true);
            }
        }
    }
}
