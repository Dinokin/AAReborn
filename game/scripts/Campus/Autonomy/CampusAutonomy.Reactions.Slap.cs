internal sealed partial class CampusAutonomy
{
    private const double SlapGestureDelaySeconds = 2;
    private const double SlapRecoveryDelaySeconds = 5;
    private const int SlapFightStyleStride = 2;
    private sealed class PublicSlap(double started, CampusSocialOutcome outcome)
    {
        internal readonly double Started = started;
        internal readonly CampusSocialOutcome Outcome = outcome;
        internal bool GestureStarted;
    }

    private readonly Dictionary<Routine, PublicSlap> _publicSlaps = [];
    private readonly Dictionary<int, (Routine Routine, double Until)> _publicSlapRecovery = [];

    private bool IsPublicSlapRecovering(int seat)
    {
        return _publicSlapRecovery.TryGetValue(seat, out var recovery) &&
        _routines.GetValueOrDefault(seat) == recovery.Routine && _clock < recovery.Until;
    }

    private bool BeginPublicSlap(Routine routine)
    {
        if (routine.Plan.TargetSeat is not { } target ||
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
            return BeginManualSlapPrompt(routine, target);
        }

        if (!_social.CanResolvePublicSlap(routine.Seat, target) || !TryDetachContactTarget(target))
        {
            return false;
        }

        _social.CompletePublicMeetingContact(
            routine.Seat,
            target,
            actor.Room,
            Draw);
        if (_social.ResolvePublicSlap(
            routine.Seat,
            target,
            Draw) is not { } outcome)
        {
            return false;
        }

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
        routine.Stage = Stage.Acting;
        _publicSlaps[routine] = new(_clock, outcome);
        _actors.SetMotion(
            routine.Seat,
            false,
            action: (int)CampusAction.PublicSlap,
            partner: target);
        _actors.SetMotion(
            target,
            false,
            action: (int)CampusAction.PublicSlap,
            partner: routine.Seat);

        return true;
    }

    // Run before the ordinary Acting handler. 43F590 processes at most ONE
    // timed step per update, even if one frame crosses both2s and5s thresholds.
    private bool UpdatePublicSlap(Routine routine)
    {
        if (_publicSlapRecovery.TryGetValue(routine.Seat, out var recovery) && recovery.Routine == routine)
        {
            if (_clock >= recovery.Until)
            {
                // 577910 clears byte1F at the end of this idle without drawing
                // a second replacement delay. The actor can plan this frame.
                _publicSlapRecovery.Remove(routine.Seat);
                _routines.Remove(routine.Seat);
                _actors.SetMotion(routine.Seat, false);
            }

            return true;
        }
        if (!_publicSlaps.TryGetValue(routine, out var slap))
        {
            return false;
        }

        int target = slap.Outcome.RecipientSeat;
        if (!_actors.TryGetLocation(routine.Seat, out _) || !_actors.TryGetLocation(target, out var victim))
        {
            _publicSlaps.Remove(routine);
            Finish(routine);

            return true;
        }
        double elapsed = _clock - slap.Started;
        if (!slap.GestureStarted)
        {
            if (elapsed < SlapGestureDelaySeconds)
            {
                return true;
            }
            // 43F4B0/43F590 selector10 maps through56CDD0 to44/46/48.
            var stance = (CampusGesture)((int)CampusGesture.FightReceive0 + SlapFightStyleStride * _social.FightStyle(routine.Seat));
            _actors.SetMotion(
                routine.Seat,
                false,
                action: (int)CampusAction.PublicSlap,
                partner: target,
                gesture: stance);
            foreach (var line in _lowTalk.Select(slap.Outcome, _class, _social))
            {
                routine.Speech.Enqueue(line);
            }

            PlayNextLine(routine);
            slap.GestureStarted = true;

            return true;
        }
        if (elapsed < SlapRecoveryDelaySeconds)
        {
            if (_clock >= routine.Until && routine.Speech.Count != 0)
            {
                PlayNextLine(routine);
            }

            return true;
        }
        // Selectors9/7 map to active fight stance43/45/47 and fall49.
        global::CampusPopulation receiverActors3 = _actors;
        int computedSeat3 = routine.Seat;
        int computedPartner = target;
        global::CampusGesture? computedGesture = (CampusGesture)((int)CampusGesture.FightStance0 + SlapFightStyleStride * _social.FightStyle(routine.Seat));
        receiverActors3.SetMotion(
            computedSeat3,
            false,
            action: (int)CampusAction.PublicSlap,
            partner: computedPartner,
            gesture: computedGesture);
        _actors.SetMotion(
            target,
            false,
            action: (int)CampusAction.PublicSlap,
            partner: routine.Seat,
            gesture: CampusGesture.FightFall);
        _publicSlaps.Remove(routine);
        _routines.Remove(routine.Seat);
        _actors.SetMotion(routine.Seat, false);
        // 5775D0: normal actor idle and byte1F victim idle. Each has a
        // secondary timer draw; do not call generic Finish before replacing it.
        _ready[routine.Seat] = _clock + IdleDelay(routine.Seat, suppressTurn: true);
        double until = _clock + IdleDelay(target, fallen: true);
        _ready[target] = until;
        var fallenPlan = new NpcPlan((int)CampusAction.PublicSlap, null, victim.Room);
        var fallen = new Routine(target, fallenPlan, running: false)
        {
            Stage = Stage.Acting,
            Until = until,
        };
        _routines[target] = fallen;
        _publicSlapRecovery[target] = (fallen, until);

        return true;
    }
}
