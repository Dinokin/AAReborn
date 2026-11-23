using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private bool _specialAttackPending;
    internal Func<CampusSpecialAttackRequest, bool>? PlayerSpecialAttackRequested
    {
        get; set;
    }

    internal event Action<CampusSpecialAttackRequest, CampusSpecialRemoval[]>? NpcSpecialAttackCompleted;

    private bool BeginSpecialAttack(Routine routine, int targetSeat)
    {
        var plan = routine.Plan;
        if (_specialAttackPending || EncounterTerminalAllowed?.Invoke() == false ||
            !_social.CanResolveSpecialAttack(plan.Action, routine.Seat, targetSeat))
        {
            return false;
        }

        var request = new CampusSpecialAttackRequest((CampusAction)plan.Action, routine.Seat, targetSeat)
        {
            RecipientActivity = ReadAiActivity(targetSeat)
        };
        if (IsManualPlayer(targetSeat))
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
        var removals = _social.CompleteSpecialAttack(request);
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
