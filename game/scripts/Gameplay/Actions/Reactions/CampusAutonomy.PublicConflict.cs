using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    // Shared generic conflict controller for ordinary commands and public reactions.
    private bool BeginPublicReaction(Routine routine)
    {
        if (routine.Plan.Action == (int)CampusAction.PublicSlap)
            return BeginPublicSlap(routine);

        if (routine.Plan.Action is not ((int)CampusAction.Insult or (int)CampusAction.AskToIgnore or (int)CampusAction.AskToWear or (int)CampusAction.GoAway) || routine.Plan.TargetSeat is not { } targetSeat || _world.Location(routine.Seat) is not { } actor || !TryTargetLocation(targetSeat, out CampusActorLocation partner) || HasConversationPartner(routine.Seat) || HasConversationPartner(targetSeat))
            return false;

        if (!HasReachedContactTarget(routine, actor, partner))
            return PrepareLeg(routine);

        if (IsManualPlayer(targetSeat))
        {
            if (PlayerPrompt?.Invoke(routine.Seat, routine.Plan) != true)
                return false;

            routine.Stage = RoutineStage.PlayerPrompt;

            _world.SetMotion(routine.Seat, new CampusActorMotion(false)
            {
                Action = routine.Plan.Action,
                Partner = targetSeat
            });

            return true;
        }

        if (!_social.CanResolveConflict(routine.Plan.Action, routine.Seat, targetSeat, routine.Plan.AboutSeat) || _social.HasAcceptedIgnoreRequest(targetSeat, routine.Seat) || !TryDetachContactTarget(targetSeat))
            return false;

        _social.CompletePublicMeetingContact(routine.Seat, targetSeat, actor.Room, _draw);
        int conflictAction = routine.Plan.Action;
        int initiatorSeat = routine.Seat;
        int conversationRoom = actor.Room;
        int cycleDay = _class.CycleDay;
        int roomOccupantCount = RoomOccupants(actor.Room);

        CampusSocialOutcome? outcome = _social.ResolvePublicConflict(conflictAction, initiatorSeat, targetSeat, _draw, conversationRoom, cycleDay, roomOccupantCount, resolvedOutcome => { QueuePublicSpeech(routine, resolvedOutcome); }, routine.Plan.AboutSeat);

        if (outcome is null)
            return false;

        routine.Accepted = outcome.Response == (int)CampusResponse.Accepted;
        routine.RefusalGesture = outcome.Response == (int)CampusResponse.Refused && HasRefusal(routine.Plan.Action);
        routine.Stage = RoutineStage.Acting;
        FacePublicPair(routine, targetSeat, actor, partner);
        PlayNextLine(routine);

        return true;
    }

    private bool CompletePublicReaction(Routine routine)
    {
        if (routine.Plan.Action != (int)CampusAction.GoAway || !routine.Accepted || routine.Plan.TargetSeat is not { } dismissedSeat || _world.Location(dismissedSeat) is not { } location)
            return false;

        int destination = _world.Routes.DismissalRoom(location.Room);
        Finish(routine);

        // Existing 50/GetOut travel uses the same MP_tousou destination path.
        if (destination >= 0 && destination != location.Room)
            StartTravel(dismissedSeat, (int)CampusAction.GoAway, destination);

        return true;
    }
}