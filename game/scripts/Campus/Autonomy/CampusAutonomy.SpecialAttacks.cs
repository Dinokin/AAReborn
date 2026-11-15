internal sealed partial class CampusAutonomy
{
    private bool _specialAttackPending;
    internal Func<CampusSpecialAttackRequest, bool>? PlayerSpecialAttackRequested
    {
        get; set;
    }

    internal event Action<CampusSpecialAttackRequest, CampusSpecialRemoval[]>? NpcSpecialAttackCompleted;

    private bool BeginSpecialAttack(Routine routine, int target)
    {
        var plan = routine.Plan;
        if (_specialAttackPending || EncounterTerminalAllowed?.Invoke() == false ||
            !_social.CanResolveSpecialAttack(plan.Action, routine.Seat, target))
        {
            return false;
        }

        var action = (CampusAction)plan.Action;
        var request = new CampusSpecialAttackRequest(action, routine.Seat, target);
        if (IsManualPlayer(target))
        {
            if (PlayerSpecialAttackRequested?.Invoke(request) != true)
            {
                return false;
            }

            _specialAttackPending = true;
            Finish(routine);

            return true;
        }

        if (NpcSpecialAttackCompleted is null && SpecialNoticeRemovalRequested is null)
        {
            return false;
        }

        _specialAttackPending = true;
        var removals = _social.CompleteSpecialAttack(plan.Action, routine.Seat, target);
        Finish(routine);
        if (NpcSpecialAttackCompleted is { } completed)
        {
            completed.Invoke(request, removals);
        }
        else
        {
            foreach (var removal in removals)
            {
                SpecialNoticeRemovalRequested!.Invoke(removal);
            }
        }

        return true;
    }
}
