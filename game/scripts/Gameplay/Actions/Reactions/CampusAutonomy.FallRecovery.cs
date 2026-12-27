using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private readonly Dictionary<int, FallRecovery> _fallRecovery = [];

    internal bool IsPlayerRecoveringFromFall => IsRecoveringFromFall(_class.PlayerSeat);

    private bool IsRecoveringFromFall(int actorSeat) => _fallRecovery.TryGetValue(actorSeat, out FallRecovery recovery) && _routines.GetValueOrDefault(actorSeat) == recovery.Routine && Clock < recovery.Until;

    private void RegisterFallRecovery(int seat, int action, int room, double until)
    {
        var recovery = new Routine(seat, new NpcPlan(action, null, room), false)
        {
            Stage = RoutineStage.Acting,
            Until = until
        };

        _routines[seat] = recovery;
        _fallRecovery[seat] = new FallRecovery(recovery, until);
    }

    private bool UpdateFallRecovery(Routine routine)
    {
        if (_fallRecovery.TryGetValue(routine.Seat, out FallRecovery recovery) && recovery.Routine == routine)
        {
            if (Clock >= recovery.Until)
            {
                // 577910 clears byte1F at the end of this idle without drawing
                // a second replacement delay. The actor can plan this frame.
                _fallRecovery.Remove(routine.Seat);
                EndModuleConversation(routine);
                _routines.Remove(routine.Seat);
                _world.SetMotion(routine.Seat, new CampusActorMotion(false));
            }

            return true;
        }

        return false;
    }

    internal void BeginManualFallRecovery(CampusAction action)
    {
        int player = _class.PlayerSeat;
        double until = Clock + IdleDelay(player, true);
        _ready[player] = until;
        RegisterFallRecovery(player, (int)action, _callbacks.PlayerLocation().Room, until);

        _world.SetMotion(player, new CampusActorMotion(false)
        {
            Gesture = CampusGesture.FightFall
        });
    }

    private readonly record struct FallRecovery(Routine Routine, double Until);
}