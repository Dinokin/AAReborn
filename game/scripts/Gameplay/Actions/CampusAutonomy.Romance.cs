using AAReborn.Characters;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    internal event Action<int, RosterMember>? ClubMembershipChanged;

    private bool BeginPublicRomance(Routine routine)
    {
        if (routine.Plan.Action is not (>= (int)CampusAction.RecruitToClub and <= (int)CampusAction.BreakUp) || routine.Plan.TargetSeat is not { } targetSeat ||
            _world.Location(routine.Seat) is not { } actor || !TryTargetLocation(targetSeat, out var partner) ||
            HasConversationPartner(routine.Seat) || HasConversationPartner(targetSeat))
        {
            return false;
        }

        if (!HasReachedContactTarget(routine, actor, partner))
        {
            return PrepareLeg(routine);
        }

        if (!_social.CanResolveNpcRomance(routine.Plan.Action, routine.Seat, targetSeat, _class, actor.Room))
            return false;

        if (IsManualPlayer(targetSeat))
        {
            if (PlayerPrompt?.Invoke(routine.Seat, routine.Plan) != true)
            {
                return false;
            }

            routine.Stage = RoutineStage.PlayerPrompt;
            _world.SetMotion(routine.Seat, new(false)
            {
                Action = routine.Plan.Action,
                Partner = targetSeat
            });

            return true;
        }
        if (!TryDetachContactTarget(targetSeat))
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
            var member = _callbacks.ChangeClub is { } change
                ? change(_class, targetSeat, club)
                : GameSession.ChangeLocalCampusClub(_class, targetSeat, club);
            if (member is not null)
                ClubMembershipChanged?.Invoke(targetSeat, member);
        }
        BeginAauConversation(routine, outcome.Action, targetSeat);
        routine.Accepted = outcome.Response == (int)CampusResponse.Accepted;
        routine.RefusalGesture = outcome.Response == (int)CampusResponse.Refused && CampusMotion.HasRefusal(routine.Plan.Action);
        routine.Stage = RoutineStage.Acting;
        int initiatorSeat = routine.Seat;
        int initiatorRoom = actor.Room;
        global::Godot.Transform3D initiatorFacingPose = Face(actor.Pose, partner.Pose.Origin);
        _world.Move(initiatorSeat, initiatorRoom, initiatorFacingPose);
        int recipientSeat = targetSeat;
        int recipientRoom = partner.Room;
        global::Godot.Transform3D recipientFacingPose = Face(partner.Pose, actor.Pose.Origin);
        _world.Move(recipientSeat, recipientRoom, recipientFacingPose);
        _world.SetMotion(routine.Seat, new(false)
        {
            Action = routine.Plan.Action,
            Partner = targetSeat
        });
        _world.SetMotion(targetSeat, new(false)
        {
            Action = routine.Plan.Action,
            Partner = routine.Seat
        });
        PlayNextLine(routine);

        return true;
    }
}
