internal sealed partial class CampusAutonomy
{
    internal event Action<int, int>? ClubMembershipChanged;

    private bool BeginPublicRomance(Routine routine)
    {
        if (routine.Plan.Action is not (>= 39 and <= 43) || routine.Plan.TargetSeat is not { } target ||
            !_actors.TryGetLocation(routine.Seat, out var actor) || !TryTargetLocation(target, out var partner) ||
            HasConversationPartner(routine.Seat) || HasConversationPartner(target))
        {
            return false;
        }

        if (actor.Room != partner.Room || FlatDistance(actor.Pose.Origin, partner.Pose.Origin) > ConversationSpacing + .01f)
        {
            return PrepareLeg(routine);
        }

        if (IsManualPlayer(target))
        {
            //The existing manual41 stream remains screen-owned. Other incoming
            //romance operations require their separate native continuation audit.
            if (routine.Plan.Action != 41 || PlayerPrompt?.Invoke(routine.Seat, routine.Plan) != true)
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

        if (outcome is { Action: 39, Response: 1 })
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
        routine.Accepted = outcome.Response == 1;
        routine.Stage = Stage.Acting;
        _actors.Move(routine.Seat, actor.Room, Face(actor.Pose, partner.Pose.Origin));
        _actors.Move(target, partner.Room, Face(partner.Pose, actor.Pose.Origin));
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
