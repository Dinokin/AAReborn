using AAReborn.Content.Original;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private PromisedDateActivity? _promisedDateActivity;

    internal bool IsPromisedDateContact(int initiator, int targetSeat) => _class.Weekday == DayOfWeek.Sunday &&
        _period == CampusPeriod.BeforeClass &&
        _social.HasDatePromise(initiator, targetSeat) &&
        TryTargetLocation(initiator, out CampusActorLocation actor) &&
        TryTargetLocation(targetSeat, out CampusActorLocation recipient) &&
        actor.Room == recipient.Room &&
        actor.Room is >= 0 and < CampusRoomId.PublicRoomCount &&
        ReadAiActivity(targetSeat).CanBeContacted == true &&
        !_manualInteractionSeats.Contains(targetSeat) &&
        !_encounterParticipants.Contains(targetSeat);

    internal void BeginManualPromisedDateContact(int companion)
    {
        ProduceGreetingStartled(companion);
        ClearIdleGreetingPose(companion);
        ClearIdleGreetingPose(_class.PlayerSeat);
    }

    internal void BeginPromisedDateDeparture(int companion)
    {
        _promisedDateActivity = new PromisedDateActivity(companion);
    }

    internal void SetPromisedDateOutcome(int activityOutcomeTier)
    {
        _promisedDateActivity!.ActivityOutcomeTier = activityOutcomeTier;
    }

    internal void ResumePromisedDateReturn(int companion, int activityOutcomeTier)
    {
        int player = _class.PlayerSeat;

        _promisedDateActivity = new PromisedDateActivity(companion)
        {
            ActivityOutcomeTier = activityOutcomeTier,
            Returning = true
        };

        var returnConversationPlan = new NpcPlan((int)CampusAction.PromisedDate, player, (int)CampusRoom.Station);

        var routine = new Routine(companion, returnConversationPlan, false)
        {
            Stage = RoutineStage.PlayerPrompt
        };

        _routines[companion] = routine;

        _world.SetMotion(companion, new CampusActorMotion(false)
        {
            Action = (int)CampusAction.PromisedDate,
            Partner = player
        });

        SetManualConversationContext(player, companion, (int)CampusAction.PromisedDate, null);
    }

    internal void CompletePromisedDateReturn(int companion)
    {
        _promisedDateActivity = null;
        ClearManualAiContext();
        Routine routine = _routines[companion];
        FinishRoutine(routine, true);
    }

    private void ConvertPromisedDateContact(Routine routine)
    {
        if (!UsesPublicContactPursuit(routine) || routine.Plan.TargetSeat is not { } targetSeat || !IsPromisedDateContact(routine.Seat, targetSeat) || _world.Location(routine.Seat) is not { } actor || !TryTargetLocation(targetSeat, out CampusActorLocation recipient) || !HasReachedContactTarget(routine, actor, recipient))
            return;

        routine.Plan = routine.Plan with
        {
            Action = (int)CampusAction.PromisedDate,
            AboutSeat = null
        };
    }

    internal sealed record PromisedDateActivity(int Companion)
    {
        internal int ActivityOutcomeTier = NoActivitySeat;
        internal bool Returning;
    }
}