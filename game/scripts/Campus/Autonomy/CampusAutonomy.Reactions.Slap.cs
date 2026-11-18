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

    private bool IsPublicSlapRecovering(int actorSeat)
    {
        return _publicSlapRecovery.TryGetValue(actorSeat, out var recovery) &&
        _routines.GetValueOrDefault(actorSeat) == recovery.Routine && _clock < recovery.Until;
    }

    private bool BeginPublicSlap(Routine routine)
    {
        if (routine.Plan.TargetSeat is not { } victimSeat ||
            !_actors.TryGetLocation(routine.Seat, out var actor) || !TryTargetLocation(victimSeat, out var partner) ||
            HasConversationPartner(routine.Seat) || HasConversationPartner(victimSeat))
        {
            return false;
        }

        if (!HasReachedContactTarget(routine, actor, partner))
        {
            return PrepareLeg(routine);
        }

        if (IsManualPlayer(victimSeat))
        {
            return BeginManualSlapPrompt(routine, victimSeat);
        }

        if (!_social.CanResolvePublicSlap(routine.Seat, victimSeat) || !TryDetachContactTarget(victimSeat))
        {
            return false;
        }

        _social.CompletePublicMeetingContact(
            routine.Seat,
            victimSeat,
            actor.Room,
            Draw);
        if (_social.ResolvePublicSlap(
            routine.Seat,
            victimSeat,
            Draw) is not { } outcome)
        {
            return false;
        }

        global::CampusPopulation initiatorPopulation = _actors;
        int initiatorFacingSeat = routine.Seat;
        int initiatorRoom = actor.Room;
        global::Godot.Transform3D initiatorFacingPose = Face(actor.Pose, partner.Pose.Origin);
        initiatorPopulation.Move(initiatorFacingSeat, initiatorRoom, initiatorFacingPose);
        global::CampusPopulation victimPopulation = _actors;
        int victimFacingSeat = victimSeat;
        int victimRoom = partner.Room;
        global::Godot.Transform3D victimFacingPose = Face(partner.Pose, actor.Pose.Origin);
        victimPopulation.Move(victimFacingSeat, victimRoom, victimFacingPose);
        routine.Stage = RoutineStage.Acting;
        _publicSlaps[routine] = new(_clock, outcome);
        _actors.SetMotion(
            routine.Seat,
            false,
            actionId: (int)CampusAction.PublicSlap,
            partner: victimSeat);
        _actors.SetMotion(
            victimSeat,
            false,
            actionId: (int)CampusAction.PublicSlap,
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

        int victimSeat = slap.Outcome.RecipientSeat;
        if (!_actors.TryGetLocation(routine.Seat, out _) || !_actors.TryGetLocation(victimSeat, out var victim))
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
            var slapGesture = (CampusGesture)((int)CampusGesture.FightReceive0 + SlapFightStyleStride * _social.FightStyle(routine.Seat));
            _actors.SetMotion(
                routine.Seat,
                false,
                actionId: (int)CampusAction.PublicSlap,
                partner: victimSeat,
                gesture: slapGesture);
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
        global::CampusPopulation population = _actors;
        int slapperSeat = routine.Seat;
        int victimPartnerSeat = victimSeat;
        global::CampusGesture? standingGesture = (CampusGesture)((int)CampusGesture.FightStance0 + SlapFightStyleStride * _social.FightStyle(routine.Seat));
        population.SetMotion(
            slapperSeat,
            false,
            actionId: (int)CampusAction.PublicSlap,
            partner: victimPartnerSeat,
            gesture: standingGesture);
        _actors.SetMotion(
            victimSeat,
            false,
            actionId: (int)CampusAction.PublicSlap,
            partner: routine.Seat,
            gesture: CampusGesture.FightFall);
        _publicSlaps.Remove(routine);
        _routines.Remove(routine.Seat);
        _actors.SetMotion(routine.Seat, false);
        // 5775D0: normal actor idle and byte1F victim idle. Each has a
        // secondary timer draw; do not call generic Finish before replacing it.
        _ready[routine.Seat] = _clock + IdleDelay(routine.Seat, suppressTurn: true);
        double until = _clock + IdleDelay(victimSeat, fallen: true);
        _ready[victimSeat] = until;
        var fallenRecoveryPlan = new NpcPlan((int)CampusAction.PublicSlap, null, victim.Room);
        var fallen = new Routine(victimSeat, fallenRecoveryPlan, running: false)
        {
            Stage = RoutineStage.Acting,
            Until = until,
        };
        _routines[victimSeat] = fallen;
        _publicSlapRecovery[victimSeat] = (fallen, until);

        return true;
    }
}
