using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int PromisedDateAction = (int)CampusAction.PromisedDate;
    private sealed class PromisedDateActivity(int companion)
    {
        internal readonly int Companion = companion;
        internal int ActivityOutcomeTier = NoActivitySeat;
        internal bool Returning;
    }
    private PromisedDateActivity? _promisedDateActivity;

    internal bool IsPromisedDateContact(int initiator, int targetSeat)
    {
        return _class.Weekday == DayOfWeek.Sunday && _period == CampusPeriod.BeforeClass &&
            _social.HasDatePromise(initiator, targetSeat) &&
            TryTargetLocation(initiator, out var actor) && TryTargetLocation(targetSeat, out var recipient) &&
            actor.Room == recipient.Room && actor.Room is >= 0 and < PublicActivityRoomLimit &&
            ReadAiActivity(targetSeat).CanBeContacted == true && !_manualInteractionSeats.Contains(targetSeat) &&
            !_encounterParticipants.Contains(targetSeat);
    }

    internal void BeginManualPromisedDateContact(int companion)
    {
        ProduceGreetingStartled(companion);
        ClearIdleGreetingPose(companion);
        ClearIdleGreetingPose(_class.PlayerSeat);
    }

    internal void BeginPromisedDateDeparture(int companion)
    {
        _promisedDateActivity = new(companion);
    }

    internal void SetPromisedDateOutcome(int activityOutcomeTier)
    {
        _promisedDateActivity!.ActivityOutcomeTier = activityOutcomeTier;
    }

    internal void ResumePromisedDateReturn(int companion, int activityOutcomeTier)
    {
        int player = _class.PlayerSeat;
        _promisedDateActivity = new(companion)
        {
            ActivityOutcomeTier = activityOutcomeTier,
            Returning = true
        };
        var returnConversationPlan = new NpcPlan(PromisedDateAction, player, (int)CampusRoom.Station);
        var routine = new Routine(companion, returnConversationPlan, false)
        {
            Stage = RoutineStage.PlayerPrompt
        };
        _routines[companion] = routine;
        _world.SetMotion(companion, new(false)
        {
            Action = PromisedDateAction,
            Partner = player
        });
        SetManualConversationContext(
            player,
            companion,
            PromisedDateAction,
            null);
    }

    internal void CompletePromisedDateReturn(int companion)
    {
        _promisedDateActivity = null;
        ClearManualAiContext();
        var routine = _routines[companion];
        FinishRoutine(routine, ordinaryManualClose: true);
    }

    private void ConvertPromisedDateContact(Routine routine)
    {
        if (!UsesPublicContactPursuit(routine) || routine.Plan.TargetSeat is not { } targetSeat || !IsPromisedDateContact(routine.Seat, targetSeat) ||
            _world.Location(routine.Seat) is not { } actor || !TryTargetLocation(targetSeat, out var recipient) ||
            !HasReachedContactTarget(routine, actor, recipient))
        {
            return;
        }

        routine.Plan = routine.Plan with
        {
            Action = PromisedDateAction,
            AboutSeat = null
        };
    }
}
