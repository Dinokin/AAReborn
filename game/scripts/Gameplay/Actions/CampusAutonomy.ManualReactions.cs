using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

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

    private bool BeginManualSlapPrompt(Routine routine, int targetSeat)
    {
        if (PublicSlapPrompt is null || !_social.CanBeginManualPublicSlap(routine.Seat, targetSeat) ||
            !PublicSlapPrompt(routine.Seat, routine.Plan))
        {
            return false;
        }

        routine.Stage = RoutineStage.PlayerPrompt;
        _world.SetMotion(routine.Seat, new(false)
        {
            Action = (int)CampusAction.PublicSlap,
            Partner = targetSeat,
            Gesture = FightReceive(_social.FightStyle(routine.Seat))
        });

        return true;
    }

    internal void CompleteManualSlapPrompt(int initiator)
    {
        if (!_routines.TryGetValue(initiator, out var routine) || routine.Plan.Action != (int)CampusAction.PublicSlap ||
            routine.Stage != RoutineStage.PlayerPrompt || routine.Plan.TargetSeat != _class.PlayerSeat)
        {
            return;
        }
        //439510/5775D0: no extra ordinary response/tally; actor idle then
        //fallen recipient idle, each with its secondary timer.
        Finish(routine);
        BeginManualFallRecovery(CampusAction.PublicSlap);
    }

    internal void BeginManualFallRecovery(CampusAction action)
    {
        int player = _class.PlayerSeat;
        double until = _clock + IdleDelay(player, fallen: true);
        _ready[player] = until;
        var recoveryPlan = new NpcPlan((int)action, null, _callbacks.PlayerLocation().Room);
        var fallen = new Routine(player, recoveryPlan, running: false)
        {
            Stage = RoutineStage.Acting,
            Until = until
        };
        _routines[player] = fallen;
        _publicSlapRecovery[player] = (fallen, until);
        _world.SetMotion(player, new(false) { Gesture = CampusGesture.FightFall });
    }

    internal void CompleteManualFight(CampusSocialOutcome outcome, int winner)
    {
        foreach (int participantSeat in new[] { outcome.InitiatorSeat, outcome.RecipientSeat })
        {
            _routines.Remove(participantSeat);
            bool fallen = participantSeat != winner;
            double until = _clock + IdleDelay(participantSeat, fallen: fallen, suppressTurn: !fallen);
            _ready[participantSeat] = until;
            if (fallen)
            {
                TryTargetLocation(participantSeat, out var location);
                var fallenIdlePlan = new NpcPlan((int)CampusAction.None, null, location.Room);
                var idle = new Routine(participantSeat, fallenIdlePlan, running: false)
                {
                    Stage = RoutineStage.Acting,
                    Until = until
                };
                _routines[participantSeat] = idle;
                _publicSlapRecovery[participantSeat] = (idle, until);
                _world.SetMotion(participantSeat, new(false) { Gesture = CampusGesture.FightFall });
            }
            else
            {
                _world.SetMotion(participantSeat, new(false));
            }
        }
    }
}
