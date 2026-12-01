using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private enum OrdinaryTargetAvailability
    {
        Unavailable,
        Ordinary,
        PursuitOnly
    }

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

    private OrdinaryTargetAvailability ClassifyOrdinaryTarget(int seat, HashSet<int> busy, bool allowPursuit = false)
    {
        if (_social.ActorAt(seat)?.IsNpcInteractionLocked == true)
            return OrdinaryTargetAvailability.Unavailable;

        if (!busy.Contains(seat))
            return OrdinaryTargetAvailability.Ordinary;
        if (!_routines.ContainsKey(seat))
            return OrdinaryTargetAvailability.Unavailable;

        var activity = ReadAiActivity(seat);
        bool ordinary = activity.CanBeContacted == true;
        if (!ordinary && (!allowPursuit || !CanReceiveOrdinaryContact(seat, activity)))
            return OrdinaryTargetAvailability.Unavailable;

        foreach (var routine in _routines.Values)
            if (ReservesTarget(routine))
                return OrdinaryTargetAvailability.Unavailable;

        return ordinary ? OrdinaryTargetAvailability.Ordinary : OrdinaryTargetAvailability.PursuitOnly;

        bool ReservesTarget(Routine routine)
        {
            return routine.Seat != seat && !routine.FollowingPlayer && !routine.ObservingFight && !IsOrdinaryLink(routine) &&
                (routine.Plan.TargetSeat == seat || routine.Plan.Action is >= FirstNativeInterruptionAction and <= LastNativeInterruptionAction && routine.Plan.AboutSeat == seat);
        }
    }

    private bool CanReceiveOrdinaryContact(int seat, CampusAiActivity activity)
    {
        // 5745E0 admits active task 3 with physical mover 2 after its pending request clears.
        return activity.CanBeContacted == true || activity is
        {
            AiState: (int)CampusAiState.ContactPursuit,
            CanBeContacted: null,
            RoomId: >= 0 and < PublicActivityRoomLimit,
            PreserveActivity: false,
            InteractionLocked: false,
            IsEncounterActive: false,
            HasGroupEncounterPairContext: false,
            IsLunchWithdrawn: false,
            ActionId: not (PromisedDateAction or >= FirstNativeInterruptionAction and <= LastNativeInterruptionAction)
        } && _routines.GetValueOrDefault(seat) is
        {
            PublicPursuitInitialized: true,
            Stage: RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Approach
        };
    }

    //572A40 takes over the recipient at contact;570E60 then enters talk7.
    //Neither transition passes through idle0 or draws a new idle deadline.
    private bool TryDetachContactTarget(int seat)
    {
        if (_social.ActorAt(seat)?.IsNpcInteractionLocked == true)
            return false;

        if (!_routines.ContainsKey(seat))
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
