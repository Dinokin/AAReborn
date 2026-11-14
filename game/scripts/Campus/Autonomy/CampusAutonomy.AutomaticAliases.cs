using Godot;

internal sealed partial class CampusAutonomy
{
    private const int AutomaticKissMotionAction = 46;
    private const int AutomaticFirstHomeRoom = 43;
    private const float AutomaticContactTolerance = .01f;
    private const float AutomaticPoseMidpoint = .5f;

    private bool BeginPublicAutomaticAlias(Routine routine)
    {
        if (routine.Plan.Action is not (84 or 85 or 86 or 91) || routine.Plan.TargetSeat is not { } target)
        {
            return false;
        }

        if (IsManualPlayer(target) || !_actors.TryGetLocation(routine.Seat, out var actor) ||
            !TryTargetLocation(target, out var partner))
        {
            return false;
        }

        if (HasConversationPartner(routine.Seat) || HasConversationPartner(target))
        {
            return false;
        }

        float distance = FlatDistance(actor.Pose.Origin, partner.Pose.Origin);
        float maximumDistance = ConversationSpacing + AutomaticContactTolerance;
        if (actor.Room != partner.Room || distance > maximumDistance)
        {
            return PrepareLeg(routine);
        }

        if (!_social.CanResolveAutomaticAlias(routine.Plan.Action, routine.Seat, target) ||
            !TryDetachContactTarget(target))
        {
            return false;
        }

        _social.CompletePublicMeetingContact(
            routine.Seat,
            target,
            actor.Room,
            Draw);

        routine.Stage = Stage.Acting;
        routine.Accepted = true;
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

        var result = _social.ResolveAutomaticAlias(
            routine.Plan.Action,
            routine.Seat,
            target,
            Draw,
            StartController);

        return result is not null;

        void StartController(CampusSocialOutcome outcome)
        {
            foreach (var line in _lowTalk.Select(outcome, _class, _social))
            {
                routine.Speech.Enqueue(line);
            }

            _publicAffections[routine] = new(outcome, _clock)
            {
                GestureProcessed = true,
            };
            AdvancePublicAffectionVoice(routine);

            (CampusGesture Initiator, CampusGesture Recipient) gestures;
            Basis facing;
            if (routine.Plan.Action == 91)
            {
                //43E600 reverses selector12 only for91.
                gestures = (CampusGesture.RefusalSecond, CampusGesture.RefusalFirst);
                facing = actor.Pose.Basis;
            }
            else
            {
                int senderHeight = CampusMotion.HeightCategory(_class.Roster[routine.Seat]);
                int recipientHeight = CampusMotion.HeightCategory(_class.Roster[target]);
                int heightDifference = senderHeight - recipientHeight;
                int recipientGender = _class.Roster[target].Gender;
                gestures = CampusMotion.Affection(AutomaticKissMotionAction, heightDifference, recipientGender);
                facing = partner.Pose.Basis;
            }

            //56DAD0 copies the second model's basis and averages the positions.
            routine.TouchPoses = (actor.Room, actor.Pose, partner.Pose);
            var midpoint = actor.Pose.Origin.Lerp(partner.Pose.Origin, AutomaticPoseMidpoint);
            var pose = new Transform3D(facing, midpoint);
            _actors.Move(routine.Seat, actor.Room, pose);
            _actors.Move(target, partner.Room, pose);
            _actors.SetMotion(
                routine.Seat,
                false,
                action: routine.Plan.Action,
                partner: target,
                gesture: gestures.Initiator);
            _actors.SetMotion(
                target,
                false,
                action: routine.Plan.Action,
                partner: routine.Seat,
                gesture: gestures.Recipient);
        }
    }

    private void CompletePublicAffection(Routine routine)
    {
        ForgetPublicAffection(routine);

        if (routine.Plan.Action != 85 || routine.Plan.TargetSeat is not { } recipient)
        {
            Finish(routine);

            return;
        }

        //438D10 restores both matrices and retains85's sender role for439510.
        //The sender requests walking task2 directly, consuming no idle RNG.
        RestoreNpcTouch(routine);
        _routines.Remove(routine.Seat);
        _social.RecordAutomaticParting(routine.Seat, recipient);

        int destination = AutomaticFirstHomeRoom + _class.Roster[routine.Seat].Gender;
        var plan = new NpcPlan(-1, null, destination);
        var departure = new Routine(routine.Seat, plan, running: false)
        {
            AutomaticPartingDeparture = true,
        };
        _routines[routine.Seat] = departure;

        _actors.SetMotion(recipient, false);
        _ready[recipient] = _clock + IdleDelay(recipient, suppressTurn: true);

        if (!PrepareLeg(departure))
        {
            departure.Stage = Stage.PendingRoute;
            _actors.SetMotion(departure.Seat, false);
        }
    }
}
