internal sealed partial class CampusAutonomy
{
    internal event Action<int, int>? ClubMembershipChanged;

    private bool BeginPublicRomance(Routine routine)
    {
        if (routine.Plan.Action is not (>= (int)CampusAction.RecruitToClub and <= (int)CampusAction.BreakUp) || routine.Plan.TargetSeat is not { } targetSeat ||
            !_actors.TryGetLocation(routine.Seat, out var actor) || !TryTargetLocation(targetSeat, out var partner) ||
            HasConversationPartner(routine.Seat) || HasConversationPartner(targetSeat))
        {
            return false;
        }

        if (!HasReachedContactTarget(routine, actor, partner))
        {
            return PrepareLeg(routine);
        }

        if (IsManualPlayer(targetSeat))
        {
            //The existing manual41 stream remains screen-owned. Other incoming
            //romance operations require their separate native continuation audit.
            if (routine.Plan.Action != (int)CampusAction.Confess || PlayerPrompt?.Invoke(routine.Seat, routine.Plan) != true)
            {
                return false;
            }

            routine.Stage = RoutineStage.PlayerPrompt;
            _actors.SetMotion(
                routine.Seat,
                false,
                actionId: routine.Plan.Action,
                partner: targetSeat);

            return true;
        }
        if (!_social.CanResolveNpcRomance(
            routine.Plan.Action,
            routine.Seat,
            targetSeat,
            _class,
            actor.Room) ||
            !TryDetachContactTarget(targetSeat))
        {
            return false;
        }

        _social.CompletePublicMeetingContact(
            routine.Seat,
            targetSeat,
            actor.Room,
            Draw);
        var outcome = _social.ResolveNpcRomance(
            routine.Plan.Action,
            routine.Seat,
            targetSeat,
            _class,
            actor.Room,
            Draw,
            provisionalOutcome =>
            {
                foreach (var line in _lowTalk.Select(provisionalOutcome, _class, _social))
                {
                    routine.Speech.Enqueue(line);
                }
            });
        if (outcome is null)
        {
            return false;
        }

        if (outcome is { Action: (int)CampusAction.RecruitToClub, Response: (int)CampusResponse.Accepted })
        {
            //43CB4E copies the initiator's card club byte to the recipient.
            //World schedules and the planner share this authoritative roster.
            int club = _class.Roster[routine.Seat].Club;
            _class.Roster[targetSeat] = _class.Roster[targetSeat] with
            {
                Club = club
            };
            ClubMembershipChanged?.Invoke(targetSeat, club);
        }
        routine.Accepted = outcome.Response == (int)CampusResponse.Accepted;
        routine.RefusalGesture = outcome.Response == (int)CampusResponse.Refused && CampusMotion.HasRefusal(routine.Plan.Action);
        routine.Stage = RoutineStage.Acting;
        global::CampusPopulation initiatorPopulation = _actors;
        int initiatorSeat = routine.Seat;
        int initiatorRoom = actor.Room;
        global::Godot.Transform3D initiatorFacingPose = Face(actor.Pose, partner.Pose.Origin);
        initiatorPopulation.Move(initiatorSeat, initiatorRoom, initiatorFacingPose);
        global::CampusPopulation recipientPopulation = _actors;
        int recipientSeat = targetSeat;
        int recipientRoom = partner.Room;
        global::Godot.Transform3D recipientFacingPose = Face(partner.Pose, actor.Pose.Origin);
        recipientPopulation.Move(recipientSeat, recipientRoom, recipientFacingPose);
        _actors.SetMotion(
            routine.Seat,
            false,
            actionId: routine.Plan.Action,
            partner: targetSeat);
        _actors.SetMotion(
            targetSeat,
            false,
            actionId: routine.Plan.Action,
            partner: routine.Seat);
        PlayNextLine(routine);

        return true;
    }
}
