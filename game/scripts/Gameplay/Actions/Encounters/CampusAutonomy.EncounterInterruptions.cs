using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Encounters;
using Godot;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private CampusEncounterInterruption? _activeEncounterInterruption;

    internal int? EncounterInterruptionObserverSeat => _activeEncounterInterruption?.ObserverSeat;

    internal event Action<CampusEncounterInterruption>? EncounterInterruptionRequested;

    private bool BeginEncounterInterruption(Routine routine)
    {
        if (routine.Plan.Action is not ((int)CampusAction.ContestEncounter or (int)CampusAction.EncounterObserved or (int)CampusAction.JoinThreeCharacterEncounter))
            return false;

        if (routine.Plan.TargetSeat is not { } targetSeat || routine.Plan.AboutSeat is not { } otherParticipantSeat || !TryTargetLocation(targetSeat, out CampusActorLocation partner) || _world.Location(routine.Seat) is not { } actor)
            return false;

        if (_observedEncounter is not { } request || !((targetSeat == request.InitiatorSeat && otherParticipantSeat == request.RecipientSeat) || (targetSeat == request.RecipientSeat && otherParticipantSeat == request.InitiatorSeat)))
            return BeginPublicConversationReaction(routine);

        if (_activeEncounterInterruption is not null)
            return false;

        if (!HasReachedContactTarget(routine, actor, partner))
            return PrepareLeg(routine);

        routine.Stage = RoutineStage.PlayerPrompt;

        foreach (int participantSeat in new[]
        {
            routine.Seat,
            targetSeat,
            otherParticipantSeat
        })
        {
            CampusAiActivity activity = ReadAiActivity(participantSeat);
            _encounterRoleFlags[participantSeat] = new EncounterRoleFlags(activity.ForcedEncounterAggressor, activity.ForcedEncounterRecipient);
            _encounterReactionActors.Remove(participantSeat);
        }

        int intervenorSeat = routine.Seat;
        int intervenorRoom = actor.Room;
        Transform3D intervenorFacingPose = Face(actor.Pose, partner.Pose.Origin);
        _world.Move(intervenorSeat, intervenorRoom, intervenorFacingPose);

        _world.SetMotion(routine.Seat, new CampusActorMotion(false)
        {
            Action = routine.Plan.Action,
            Partner = targetSeat
        });

        _activeEncounterInterruption = new CampusEncounterInterruption(routine.Seat, routine.Plan.Action, targetSeat, otherParticipantSeat);
        EncounterInterruptionRequested?.Invoke(_activeEncounterInterruption);

        return true;
    }

    internal void CompleteEncounterInterruption()
    {
        if (DetachEncounterInterruption() is not { } interruption)
            return;

        _world.SetMotion(interruption.ObserverSeat, new CampusActorMotion(false));

        if (!IsManualPlayer(interruption.ObserverSeat))
            _ready[interruption.ObserverSeat] = Clock + IdleDelay(interruption.ObserverSeat, suppressTurn: true);
    }

    private CampusEncounterInterruption? DetachEncounterInterruption()
    {
        if (_activeEncounterInterruption is not { } interruption)
            return null;

        _activeEncounterInterruption = null;

        if (interruption.ActionId != (int)CampusAction.ContestEncounter)
            foreach (int participantSeat in new[]
            {
                interruption.ObserverSeat,
                interruption.TargetSeat,
                interruption.OtherSeat
            })
                _encounterRoleFlags.Remove(participantSeat);

        if (_routines.TryGetValue(interruption.ObserverSeat, out Routine? routine) && routine.Stage == RoutineStage.PlayerPrompt && routine.Plan.Action == interruption.ActionId && routine.Plan.TargetSeat == interruption.TargetSeat && routine.Plan.AboutSeat == interruption.OtherSeat)
        {
            _routines.Remove(interruption.ObserverSeat);
            routine.Speech.Clear();
        }

        _encounterReactionActors.Remove(interruption.ObserverSeat);

        return interruption;
    }

    internal CampusEncounterRequest? BeginPlayerEncounterInterruption(int selected, int otherSeat)
    {
        Routine? routine = ActiveConversation(selected);

        if (routine is null || !_npcEncounters.TryGetValue(routine, out NpcEncounterState? encounter))
            return null;

        CampusEncounterRequest request = encounter.Session.Request;

        foreach (int originalParticipantSeat in new[]
        {
            selected,
            otherSeat
        })
        {
            CampusAiActivity activity = ReadAiActivity(originalParticipantSeat);
            _encounterRoleFlags[originalParticipantSeat] = new EncounterRoleFlags(activity.ForcedEncounterAggressor, activity.ForcedEncounterRecipient);
        }

        CancelNpcEncounter(routine);
        _routines.Remove(routine.Seat);
        int player = _class.PlayerSeat;
        _social.CompletePublicMeetingContact(player, selected, request.EncounterRoom, _draw);
        _social.RecordEncounterInterruptionContacts(player, selected, otherSeat);

        foreach (int originalParticipantSeat in new[]
        {
            selected,
            otherSeat
        })
        {
            int partner = originalParticipantSeat == selected ? _class.PlayerSeat : selected;

            _world.SetMotion(originalParticipantSeat, new CampusActorMotion(false)
            {
                Action = (int)CampusAction.EndInterruptedEncounter,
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
            _world.SetMotion(originalParticipantSeat, new CampusActorMotion(false));
            _ready[originalParticipantSeat] = Clock + IdleDelay(originalParticipantSeat, suppressTurn: true);
        }
    }

    internal void CompletePlayerEncounterInterruption(CampusEncounterInterruptionResult interruptionResult)
    {
        CampusEncounterInterruption task = interruptionResult.Interruption;

        if (task.ActionId == (int)CampusAction.JoinThreeCharacterEncounter)
        {
            EndThreeCharacterEncounter();

            return;
        }

        if (task.ActionId == (int)CampusAction.ContestEncounter && interruptionResult.WinnerSeat is { } winner)
            RegisterEncounterContinuation(task.ObserverSeat, task.TargetSeat, task.OtherSeat, winner);

        foreach (int participantSeat in new[]
        {
            task.ObserverSeat,
            task.TargetSeat,
            task.OtherSeat
        })
        {
            if (task.ActionId != (int)CampusAction.ContestEncounter)
                _encounterRoleFlags.Remove(participantSeat);

            _encounterReactionActors.Remove(participantSeat);
            _world.SetMotion(participantSeat, new CampusActorMotion(false));

            if (!IsManualPlayer(participantSeat))
                _ready[participantSeat] = Clock + IdleDelay(participantSeat, suppressTurn: true);
        }
    }
}