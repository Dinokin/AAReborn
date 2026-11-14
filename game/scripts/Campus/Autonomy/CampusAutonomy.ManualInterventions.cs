using Godot;

internal sealed partial class CampusAutonomy
{
    internal Func<int, NpcPlan, bool>? ManualInterventionPrompt
    {
        get; set;
    }
    internal event Action<int>? ManualInterventionCancelled;
    private readonly Dictionary<Routine, (int Selected, int Other)> _manualInterventions = [];

    private bool IsManualInterventionPair(
        int action,
        int observer,
        int selected,
        int other)
    {
        if (action is not ((int)CampusAction.ConversationIntervention or (int)CampusAction.FightIntervention) || IsManualPlayer(observer) ||
            !(IsManualPlayer(selected) || IsManualPlayer(other)) || ManualInterventionPrompt is null ||
            !_social.CanBeginManualIntervention(
                action,
                observer,
                selected,
                other))
        {
            return false;
        }

        var first = ReadAiActivity(selected);
        var second = ReadAiActivity(other);

        return first.State == (int)CampusAiState.Executing && second.State == (int)CampusAiState.Executing && first.PartnerSeat == other && second.PartnerSeat == selected &&
            first.Action == second.Action && !first.Flag14 && !second.Flag14 && !first.Flag16 && !second.Flag16 &&
            (action != (int)CampusAction.FightIntervention || first.Action == (int)CampusAction.Fight);
    }

    private bool BeginManualInterventionPrompt(Routine routine, int selected, int other)
    {
        if (!IsManualInterventionPair(
            routine.Plan.Action,
            routine.Seat,
            selected,
            other))
        {
            return false;
        }

        _manualInterventions[routine] = (selected, other);
        if (ManualInterventionPrompt?.Invoke(routine.Seat, routine.Plan) != true)
        {
            _manualInterventions.Remove(routine);

            return false;
        }
        routine.Stage = Stage.PlayerPrompt;
        _actors.SetMotion(
            routine.Seat,
            false,
            action: routine.Plan.Action,
            partner: selected);

        return true;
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

        foreach (int seat in new[]
        {
            routine.Seat,
            roles.Selected,
            roles.Other
        })
        {
            _actors.SetMotion(seat, false);
            if (_class.Roster.ContainsKey(seat))
            {
                _ready[seat] = _clock + IdleDelay(seat, suppressTurn: true);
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
            State: (int)CampusAiState.Executing,
            Action: task.Action,
            PartnerSeat: task.Selected,
            ControllerTargetSeat: task.Selected,
            CanBeContacted: false);
        _manualAiActivities[task.Selected] = new(
            State: (int)CampusAiState.Executing,
            Action: task.Action,
            PartnerSeat: task.Observer,
            ControllerTargetSeat: task.Observer,
            CanBeContacted: false);
        _manualAiActivities[task.Other] = new(
            State: (int)CampusAiState.Executing,
            Action: task.Action,
            PartnerSeat: task.Selected,
            ControllerTargetSeat: task.Selected,
            CanBeContacted: false);
    }
}
