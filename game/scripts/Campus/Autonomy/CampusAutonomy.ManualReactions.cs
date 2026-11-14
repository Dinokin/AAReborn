internal sealed partial class CampusAutonomy
{
    internal Func<int, NpcPlan, bool>? PublicSlapPrompt
    {
        get; set;
    }
    internal bool IsPlayerSlapRecovering
    {
        get
        {
            return IsPublicSlapRecovering(_class.PlayerSeat);
        }
    }

    private bool BeginManualSlapPrompt(Routine routine, int target)
    {
        if (PublicSlapPrompt is null || !_social.CanBeginManualPublicSlap(routine.Seat, target) ||
            !PublicSlapPrompt(routine.Seat, routine.Plan))
        {
            return false;
        }

        routine.Stage = Stage.PlayerPrompt;
        _actors.SetMotion(
            routine.Seat,
            false,
            action: (int)CampusAction.PublicSlap,
            partner: target);

        return true;
    }

    internal void CompleteManualSlapPrompt(int initiator)
    {
        if (!_routines.TryGetValue(initiator, out var routine) || routine.Plan.Action != (int)CampusAction.PublicSlap ||
            routine.Stage != Stage.PlayerPrompt || routine.Plan.TargetSeat != _class.PlayerSeat)
        {
            return;
        }
        //439510/5775D0: no extra ordinary response/tally; actor idle then
        //fallen recipient idle, each with its secondary timer.
        Finish(routine);
        int player = _class.PlayerSeat;
        double until = _clock + IdleDelay(player, fallen: true);
        _ready[player] = until;
        int computedSeat = player;
        int computedRoom6 = _playerLocation().Room;
        global::NpcPlan computedPlan = new NpcPlan((int)CampusAction.PublicSlap, null, computedRoom6);
        var fallen = new Routine(computedSeat, computedPlan, running: false)
        {
            Stage = Stage.Acting,
            Until = until
        };
        _routines[player] = fallen;
        _publicSlapRecovery[player] = (fallen, until);
    }
}
