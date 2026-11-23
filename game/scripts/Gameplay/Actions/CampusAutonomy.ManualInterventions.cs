using Godot;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    internal Func<int, NpcPlan, bool>? ManualInterventionPrompt
    {
        get; set;
    }
    internal event Action<int>? ManualInterventionCancelled;
    private readonly Dictionary<Routine, (int Selected, int OtherSeat)> _manualInterventions = [];

    private bool IsManualInterventionPair(
        int actionId,
        int observer,
        int selected,
        int otherSeat)
    {
        if (actionId is not (>= FirstNativeInterruptionAction and <= (int)CampusAction.FightIntervention) || IsManualPlayer(observer) ||
            !(IsManualPlayer(selected) || IsManualPlayer(otherSeat)) || ManualInterventionPrompt is null ||
            !_social.CanBeginManualIntervention(
                actionId,
                observer,
                selected,
                otherSeat))
        {
            return false;
        }

        var selectedActivity = ReadAiActivity(selected);
        var otherActivity = ReadAiActivity(otherSeat);

        return selectedActivity.AiState == (int)CampusAiState.Executing && otherActivity.AiState == (int)CampusAiState.Executing && selectedActivity.PartnerSeat == otherSeat && otherActivity.PartnerSeat == selected &&
            selectedActivity.ActionId == otherActivity.ActionId && !selectedActivity.PreserveActivity && !otherActivity.PreserveActivity && !selectedActivity.InteractionLocked && !otherActivity.InteractionLocked &&
            (actionId != (int)CampusAction.FightIntervention || selectedActivity.ActionId == (int)CampusAction.Fight);
    }

    private bool BeginManualInterventionPrompt(Routine routine, int selected, int otherSeat)
    {
        if (!IsManualInterventionPair(
            routine.Plan.Action,
            routine.Seat,
            selected,
            otherSeat))
        {
            return false;
        }

        _manualInterventions[routine] = (selected, otherSeat);
        if (ManualInterventionPrompt?.Invoke(routine.Seat, routine.Plan) != true)
        {
            _manualInterventions.Remove(routine);

            return false;
        }
        routine.Stage = RoutineStage.PlayerPrompt;
        _world.SetMotion(routine.Seat, new(false)
        {
            Action = routine.Plan.Action,
            Partner = selected
        });

        return true;
    }

    internal void RetireManualConversation(int partner)
    {
        _manualGreetingRoutines.Remove(partner, out var greeting);
        if (_routines.TryGetValue(partner, out var routine) &&
            (routine.Stage == RoutineStage.PlayerPrompt || greeting is { RetainDeparture: false } && greeting.Routine == routine))
        {
            RestoreNpcTouch(routine);
            ForgetPublicAffection(routine);
            _routines.Remove(partner);
        }
    }

    internal void CloseConversationInterruption(CampusEncounterRequest? encounter, CampusEncounterInterruptionResult? result, int partner, int? secondParticipant)
    {
        if (encounter is not null && result is null)
            CancelPlayerEncounterInterruption(encounter);

        if (secondParticipant is { } seat)
            CompleteInterruption(partner, seat);
    }

    internal void ReleaseConversationReservation(int partner, CampusSocialOutcome? outcome)
    {
        if (outcome is { Action: (int)CampusAction.Fight, Response: (int)CampusResponse.Accepted } && outcome.RecipientSeat == _class.PlayerSeat)
            RetireManualConversation(partner);
        else
            ReleasePlayerPrompt(partner);
    }

    internal void CompleteManualInterventionPrompt(int observer)
    {
        if (_routines.TryGetValue(observer, out var routine))
        {
            EndManualIntervention(routine, cancelled: false);
        }
    }

    private bool TryCancelManualIntervention(Routine routine)
    {
        return EndManualIntervention(routine, cancelled: true);
    }

    private bool EndManualIntervention(Routine routine, bool cancelled)
    {
        if (!_manualInterventions.Remove(routine, out var roles))
        {
            return false;
        }

        if (_routines.GetValueOrDefault(routine.Seat) == routine)
        {
            _routines.Remove(routine.Seat);
        }

        if (cancelled)
        {
            ManualInterventionCancelled?.Invoke(routine.Seat);
        }

        foreach (int participantSeat in new[]
        {
            routine.Seat,
            roles.Selected,
            roles.OtherSeat
        })
        {
            _world.SetMotion(participantSeat, new(false));
            if (_class.Roster.ContainsKey(participantSeat))
            {
                _ready[participantSeat] = _clock + IdleDelay(participantSeat, suppressTurn: true);
            }
        }

        return true;
    }

    private void ResetManualInterventions()
    {
        var observers = _manualInterventions.Keys.Select(
            routine => routine.Seat).ToArray();
        _manualInterventions.Clear();
        foreach (int observer in observers)
        {
            ManualInterventionCancelled?.Invoke(observer);
        }
    }

    internal void SetManualInterventionContext(CampusManualIntervention task)
    {
        _manualAiActivities.Clear();
        _manualAiActivities[task.Observer] = new(
            AiState: (int)CampusAiState.Executing,
            ActionId: task.ActionId,
            PartnerSeat: task.Selected,
            ControllerTargetSeat: task.Selected,
            CanBeContacted: false);
        _manualAiActivities[task.Selected] = new(
            AiState: (int)CampusAiState.Executing,
            ActionId: task.ActionId,
            PartnerSeat: task.Observer,
            ControllerTargetSeat: task.Observer,
            CanBeContacted: false);
        _manualAiActivities[task.OtherSeat] = new(
            AiState: (int)CampusAiState.Executing,
            ActionId: task.ActionId,
            PartnerSeat: task.Selected,
            ControllerTargetSeat: task.Selected,
            CanBeContacted: false);
    }
}
