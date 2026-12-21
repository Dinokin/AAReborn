using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using Godot;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const double SlapGestureDelaySeconds = 2;
    private const double SlapRecoveryDelaySeconds = 5;
    private readonly Dictionary<int, (Routine Routine, double Until)> _publicSlapRecovery = [];

    private readonly Dictionary<Routine, PublicSlap> _publicSlaps = [];

    private bool IsPublicSlapRecovering(int actorSeat) => _publicSlapRecovery.TryGetValue(actorSeat, out (Routine Routine, double Until) recovery) && _routines.GetValueOrDefault(actorSeat) == recovery.Routine && Clock < recovery.Until;

    private bool BeginPublicSlap(Routine routine)
    {
        if (routine.Plan.TargetSeat is not { } victimSeat || _world.Location(routine.Seat) is not { } actor || !TryTargetLocation(victimSeat, out CampusActorLocation partner) || HasConversationPartner(routine.Seat) || HasConversationPartner(victimSeat))
            return false;

        if (!HasReachedContactTarget(routine, actor, partner))
            return PrepareLeg(routine);

        if (IsManualPlayer(victimSeat))
            return BeginManualSlapPrompt(routine, victimSeat);

        if (!_social.CanResolvePublicSlap(routine.Seat, victimSeat) || !TryDetachContactTarget(victimSeat))
            return false;

        _social.CompletePublicMeetingContact(routine.Seat, victimSeat, actor.Room, _draw);

        if (_social.ResolvePublicSlap(routine.Seat, victimSeat, _draw) is not { } outcome)
            return false;

        int initiatorFacingSeat = routine.Seat;
        int initiatorRoom = actor.Room;
        Transform3D initiatorFacingPose = Face(actor.Pose, partner.Pose.Origin);
        _world.Move(initiatorFacingSeat, initiatorRoom, initiatorFacingPose);
        int victimRoom = partner.Room;
        Transform3D victimFacingPose = Face(partner.Pose, actor.Pose.Origin);
        _world.Move(victimSeat, victimRoom, victimFacingPose);
        routine.Stage = RoutineStage.Acting;
        _publicSlaps[routine] = new PublicSlap(Clock, outcome);

        _world.SetMotion(routine.Seat, new CampusActorMotion(false)
        {
            Action = (int)CampusAction.PublicSlap,
            Partner = victimSeat
        });

        _world.SetMotion(victimSeat, new CampusActorMotion(false)
        {
            Action = (int)CampusAction.PublicSlap,
            Partner = routine.Seat
        });

        return true;
    }

    // Run before the ordinary Acting handler. 43F590 processes at most ONE
    // timed step per update, even if one frame crosses both2s and5s thresholds.
    private bool UpdatePublicSlap(Routine routine)
    {
        if (_publicSlapRecovery.TryGetValue(routine.Seat, out (Routine Routine, double Until) recovery) && recovery.Routine == routine)
        {
            if (Clock >= recovery.Until)
            {
                // 577910 clears byte1F at the end of this idle without drawing
                // a second replacement delay. The actor can plan this frame.
                _publicSlapRecovery.Remove(routine.Seat);
                EndModuleConversation(routine);
                _routines.Remove(routine.Seat);
                _world.SetMotion(routine.Seat, new CampusActorMotion(false));
            }

            return true;
        }

        if (!_publicSlaps.TryGetValue(routine, out PublicSlap? slap))
            return false;

        int victimSeat = slap.Outcome.RecipientSeat;

        if (_world.Location(routine.Seat) is null || _world.Location(victimSeat) is not { } victim)
        {
            _publicSlaps.Remove(routine);
            Finish(routine);

            return true;
        }

        double elapsed = Clock - slap.Started;

        if (!slap.GestureStarted)
        {
            if (elapsed < SlapGestureDelaySeconds)
                return true;

            // 43F4B0/43F590 selector10 maps through56CDD0 to44/46/48.
            CampusGesture slapGesture = FightReceive(_social.FightStyle(routine.Seat));

            _world.SetMotion(routine.Seat, new CampusActorMotion(false)
            {
                Action = (int)CampusAction.PublicSlap,
                Partner = victimSeat,
                Gesture = slapGesture
            });

            foreach (CampusSpeechLine line in _lowTalk.Select(slap.Outcome, _class, _social))
                routine.Speech.Enqueue(line);

            PlayNextLine(routine);
            slap.GestureStarted = true;

            return true;
        }

        if (elapsed < SlapRecoveryDelaySeconds)
        {
            if (Clock >= routine.Until && routine.Speech.Count != 0)
                PlayNextLine(routine);

            return true;
        }

        // Selectors9/7 map to active fight stance43/45/47 and fall49.
        int slapperSeat = routine.Seat;
        CampusGesture? standingGesture = FightStance(_social.FightStyle(routine.Seat));

        _world.SetMotion(slapperSeat, new CampusActorMotion(false)
        {
            Action = (int)CampusAction.PublicSlap,
            Partner = victimSeat,
            Gesture = standingGesture
        });

        _world.SetMotion(victimSeat, new CampusActorMotion(false)
        {
            Action = (int)CampusAction.PublicSlap,
            Partner = routine.Seat,
            Gesture = CampusGesture.FightFall
        });

        _publicSlaps.Remove(routine);
        _routines.Remove(routine.Seat);
        _world.SetMotion(routine.Seat, new CampusActorMotion(false));
        // 5775D0: normal actor idle and byte1F victim idle. Each has a
        // secondary timer draw; do not call generic Finish before replacing it.
        _ready[routine.Seat] = Clock + IdleDelay(routine.Seat, suppressTurn: true);
        double until = Clock + IdleDelay(victimSeat, true);
        _ready[victimSeat] = until;
        var fallenRecoveryPlan = new NpcPlan((int)CampusAction.PublicSlap, null, victim.Room);

        var fallen = new Routine(victimSeat, fallenRecoveryPlan, false)
        {
            Stage = RoutineStage.Acting,
            Until = until
        };

        _routines[victimSeat] = fallen;
        _publicSlapRecovery[victimSeat] = (fallen, until);

        return true;
    }

    private sealed class PublicSlap(double started, CampusSocialOutcome outcome)
    {
        internal readonly CampusSocialOutcome Outcome = outcome;
        internal readonly double Started = started;
        internal bool GestureStarted;
    }
}