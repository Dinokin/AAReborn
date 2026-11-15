internal sealed partial class CampusAutonomy
{
    internal event Action<int, int>? ClubMembershipChanged;

    private bool BeginPublicRomance(Routine routine)
    {
        if (routine.Plan.Action is not (>= (int)CampusAction.RecruitToClub and <= (int)CampusAction.BreakUp) || routine.Plan.TargetSeat is not { } target ||
            !_actors.TryGetLocation(routine.Seat, out var actor) || !TryTargetLocation(target, out var partner) ||
            HasConversationPartner(routine.Seat) || HasConversationPartner(target))
        {
            return false;
        }

        if (actor.Room != partner.Room || FlatDistance(actor.Pose.Origin, partner.Pose.Origin) > ConversationSpacing + PublicReactionSpacingTolerance)
        {
            return PrepareLeg(routine);
        }

        if (IsManualPlayer(target))
        {
            //The existing manual41 stream remains screen-owned. Other incoming
            //romance operations require their separate native continuation audit.
            if (routine.Plan.Action != (int)CampusAction.Confess || PlayerPrompt?.Invoke(routine.Seat, routine.Plan) != true)
            {
                return false;
            }

            routine.Stage = Stage.PlayerPrompt;
            _actors.SetMotion(
                routine.Seat,
                false,
                action: routine.Plan.Action,
                partner: target);

            return true;
        }
        if (!_social.CanResolveNpcRomance(
            routine.Plan.Action,
            routine.Seat,
            target,
            _class,
            actor.Room) ||
            !TryDetachContactTarget(target))
        {
            return false;
        }

        _social.CompletePublicMeetingContact(
            routine.Seat,
            target,
            actor.Room,
            Draw);
        var outcome = _social.ResolveNpcRomance(
            routine.Plan.Action,
            routine.Seat,
            target,
            _class,
            actor.Room,
            Draw,
            result =>
            {
                foreach (var line in _lowTalk.Select(result, _class, _social))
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
            _class.Roster[target] = _class.Roster[target] with
            {
                Club = club
            };
            ClubMembershipChanged?.Invoke(target, club);
        }
        routine.Accepted = outcome.Response == (int)CampusResponse.Accepted;
        routine.RefusalGesture = outcome.Response == (int)CampusResponse.Refused && CampusMotion.HasRefusal(routine.Plan.Action);
        routine.Stage = Stage.Acting;
        global::CampusPopulation receiverActors = _actors;
        int computedSeat = routine.Seat;
        int computedRoom = actor.Room;
        global::Godot.Transform3D computedPose = Face(actor.Pose, partner.Pose.Origin);
        receiverActors.Move(computedSeat, computedRoom, computedPose);
        global::CampusPopulation receiverActors2 = _actors;
        int computedSeat2 = target;
        int computedRoom2 = partner.Room;
        global::Godot.Transform3D computedPose2 = Face(partner.Pose, actor.Pose.Origin);
        receiverActors2.Move(computedSeat2, computedRoom2, computedPose2);
        _actors.SetMotion(
            routine.Seat,
            false,
            action: routine.Plan.Action,
            partner: target);
        _actors.SetMotion(
            target,
            false,
            action: routine.Plan.Action,
            partner: routine.Seat);
        PlayNextLine(routine);

        return true;
    }
}
