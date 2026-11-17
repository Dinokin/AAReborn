internal sealed partial class CampusAutonomy
{
    private const int PromisedDateAction103 = (int)CampusAction.PromisedDate;
    private sealed class PromisedDateActivity(int companion)
    {
        internal readonly int Companion = companion;
        internal int Outcome = NoActivitySeat;
        internal bool Returning;
    }
    private PromisedDateActivity? _promisedDateActivity;

    internal bool IsPromisedDateContact(int initiator, int target)
    {
        return _class.Weekday == DayOfWeek.Sunday && _period == CampusPeriod.BeforeClass &&
            _social.HasDatePromise(initiator, target) &&
            TryTargetLocation(initiator, out var actor) && TryTargetLocation(target, out var recipient) &&
            actor.Room == recipient.Room && actor.Room is >= 0 and < PublicActivityRoomLimit &&
            ReadAiActivity(target).CanBeContacted == true && !_manualInteractionSeats.Contains(target) &&
            !_encounterParticipants.Contains(target);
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

    internal void SetPromisedDateOutcome(int outcome)
    {
        _promisedDateActivity!.Outcome = outcome;
    }

    internal void ResumePromisedDateReturn(int companion, int outcome)
    {
        int player = _class.PlayerSeat;
        _promisedDateActivity = new(companion)
        {
            Outcome = outcome,
            Returning = true
        };
        var plan = new NpcPlan(PromisedDateAction103, player, (int)CampusRoom.Station);
        var routine = new Routine(companion, plan, false)
        {
            Stage = Stage.PlayerPrompt
        };
        _routines[companion] = routine;
        _actors.SetMotion(
            companion,
            false,
            action: PromisedDateAction103,
            partner: player);
        SetManualConversationContext(
            player,
            companion,
            PromisedDateAction103,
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
        if (!UsesPublicContactPursuit(routine) || routine.Plan.TargetSeat is not { } target || !IsPromisedDateContact(routine.Seat, target) ||
            !_actors.TryGetLocation(routine.Seat, out var actor) || !TryTargetLocation(target, out var recipient) ||
            !HasReachedContactTarget(routine, actor, recipient))
        {
            return;
        }

        routine.Plan = routine.Plan with
        {
            Action = PromisedDateAction103,
            AboutSeat = null
        };
    }
}
