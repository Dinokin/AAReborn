using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private readonly Dictionary<Routine, (int Selected, int OtherSeat)> _manualInterventions = [];

    internal Func<int, NpcPlan, bool>? ManualInterventionPrompt { get; set; }
    internal event Action<int>? ManualInterventionCancelled;

    private bool IsManualInterventionPair(int actionId, int observer, int selected, int otherSeat)
    {
        if (actionId is not (>= (int)CampusAction.ContestConversation and <= (int)CampusAction.FightIntervention) || IsManualPlayer(observer) || !(IsManualPlayer(selected) || IsManualPlayer(otherSeat)) || ManualInterventionPrompt is null || !_social.CanBeginManualIntervention(actionId, observer, selected, otherSeat))
            return false;

        CampusAiActivity selectedActivity = ReadAiActivity(selected);
        CampusAiActivity otherActivity = ReadAiActivity(otherSeat);

        return selectedActivity.AiState == (int)CampusAiState.Executing &&
            otherActivity.AiState == (int)CampusAiState.Executing &&
            selectedActivity.PartnerSeat == otherSeat &&
            otherActivity.PartnerSeat == selected &&
            selectedActivity.ActionId == otherActivity.ActionId &&
            !selectedActivity.PreserveActivity &&
            !otherActivity.PreserveActivity &&
            !selectedActivity.InteractionLocked &&
            !otherActivity.InteractionLocked &&
            (actionId != (int)CampusAction.FightIntervention || selectedActivity.ActionId == (int)CampusAction.Fight);
    }

    private bool BeginManualInterventionPrompt(Routine routine, int selected, int otherSeat)
    {
        if (!IsManualInterventionPair(routine.Plan.Action, routine.Seat, selected, otherSeat))
            return false;

        _manualInterventions[routine] = (selected, otherSeat);

        if (ManualInterventionPrompt?.Invoke(routine.Seat, routine.Plan) != true)
        {
            _manualInterventions.Remove(routine);

            return false;
        }

        routine.Stage = RoutineStage.PlayerPrompt;

        _world.SetMotion(routine.Seat, new CampusActorMotion(false)
        {
            Action = routine.Plan.Action,
            Partner = selected
        });

        return true;
    }

    internal void CompleteManualInterventionPrompt(int observer)
    {
        if (_routines.TryGetValue(observer, out Routine? routine))
            EndManualIntervention(routine, false);
    }

    private bool EndManualIntervention(Routine routine, bool cancelled)
    {
        if (!_manualInterventions.Remove(routine, out (int Selected, int OtherSeat) roles))
            return false;

        if (_routines.GetValueOrDefault(routine.Seat) == routine)
            _routines.Remove(routine.Seat);

        if (cancelled)
            ManualInterventionCancelled?.Invoke(routine.Seat);

        foreach (int participantSeat in new[]
        {
            routine.Seat,
            roles.Selected,
            roles.OtherSeat
        })
        {
            _world.SetMotion(participantSeat, new CampusActorMotion(false));

            if (_class.Roster.ContainsKey(participantSeat))
                _ready[participantSeat] = Clock + IdleDelay(participantSeat, suppressTurn: true);
        }

        return true;
    }

    private void ResetManualInterventions()
    {
        int[] observers = _manualInterventions.Keys.Select(routine => routine.Seat).ToArray();
        _manualInterventions.Clear();

        foreach (int observer in observers)
            ManualInterventionCancelled?.Invoke(observer);
    }

    internal void SetManualInterventionContext(CampusManualIntervention task)
    {
        _manualAiActivities.Clear();
        _manualAiActivities[task.Observer] = new CampusAiActivity((int)CampusAiState.Executing, task.ActionId, task.Selected, task.Selected, CanBeContacted: false);
        _manualAiActivities[task.Selected] = new CampusAiActivity((int)CampusAiState.Executing, task.ActionId, task.Observer, task.Observer, CanBeContacted: false);
        _manualAiActivities[task.OtherSeat] = new CampusAiActivity((int)CampusAiState.Executing, task.ActionId, task.Selected, task.Selected, CanBeContacted: false);
    }
}