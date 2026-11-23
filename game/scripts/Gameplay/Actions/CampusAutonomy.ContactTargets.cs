using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private bool HasReachedContactTarget(
        Routine routine,
        CampusActorLocation actor,
        CampusActorLocation target,
        float tolerance = PublicReactionSpacingTolerance)
    {
        if (actor.Room != target.Room)
        {
            return false;
        }

        bool reached = routine.ContactTarget is { } seat && routine.Plan.TargetSeat == seat;

        return reached || FlatDistance(actor.Pose.Origin, target.Pose.Origin) <= ConversationSpacing + tolerance;
    }

    private bool IsAvailableOrdinaryTarget(int seat, HashSet<int> busy)
    {
        if (_social.ActorAt(seat)?.IsNpcInteractionLocked == true)
            return false;

        if (!busy.Contains(seat))
        {
            return true;
        }
        // A solo physical1 wander may be approached while it keeps walking.
        // Its own routine is not a paired reservation; other owners still are.
        if (!_routines.ContainsKey(seat) || ReadAiActivity(seat).CanBeContacted != true)
        {
            return false;
        }

        return !_routines.Values.Any(
            routine => routine.Seat != seat &&
            !routine.FollowingPlayer && !routine.ObservingFight && !IsOrdinaryLink(routine) &&
            (routine.Plan.TargetSeat == seat ||
                routine.Plan.Action is >= FirstNativeInterruptionAction and <= LastNativeInterruptionAction && routine.Plan.AboutSeat == seat));
    }

    //572A40 takes over the recipient at contact;570E60 then enters talk7.
    //Neither transition passes through idle0 or draws a new idle deadline.
    private bool TryDetachContactTarget(int seat)
    {
        if (_social.ActorAt(seat)?.IsNpcInteractionLocked == true)
            return false;

        if (!_routines.TryGetValue(seat, out var routine))
        {
            return true;
        }

        if (ReadAiActivity(seat).CanBeContacted != true)
        {
            return false;
        }

        _routines.Remove(seat);
        _world.SetMotion(seat, new(false));

        return true;
    }
}
