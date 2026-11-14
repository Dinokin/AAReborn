using Godot;

internal sealed partial class CampusAutonomy
{
    private sealed class PublicFightObservation(double clock)
    {
        internal double LastClock = clock;
        internal int MovementLimitMs;
        internal double MovementElapsedMs;
        internal double WaitingElapsedMs;
        internal bool Initialized;
        internal bool MovementExpired;
    }
    private readonly Dictionary<Routine, PublicFightObservation> _publicFightObservations = [];

    private bool BeginPublicFightObservation(
        int observer,
        int room,
        NpcReactionChoice choice,
        HashSet<int> busy)
    {
        if (!TryTargetLocation(choice.TargetSeat, out _))
        {
            return false;
        }

        var routine = new Routine(observer, new NpcPlan(-1, choice.TargetSeat, room), running: true)
        {
            ObservingFight = true
        };
        _publicFightObservations[routine] = new(_clock);
        if (!PrepareLeg(routine))
        {
            //56FF40 retains activity4 even when its dynamic mover cannot
            //produce a current path. Keep the accepted observation intent.
            routine.AnimationRate = AnimationRate(routine);
            InitializePublicFightObservationMotion(routine);
            routine.Stage = Stage.PendingRoute;
        }
        _routines[observer] = routine;
        busy.Add(observer);

        return true;
    }

    //56FF40:5754F0 locomotion precedes557D40/5549F0's two mover draws,
    //then the15..20s and20..30s activity timers. QueueLeg calls this AFTER
    //its locomotion-rate setup, including a cross-room path refresh.
    private void InitializePublicFightObservationMotion(Routine routine)
    {
        var state = _publicFightObservations[routine];
        if (state.Initialized)
        {
            return;
        }

        state.MovementLimitMs = 30000 + Draw() % 20001;
        _ = Draw(); //literalfloat00736354 is0:10 + rand*unit*0, still draws.
        routine.ApproachFollowMilliseconds = 15000 + Draw() % 5001;
        routine.ApproachWaitMilliseconds = 20000 + Draw() % 10001;
        state.Initialized = true;
    }

    private bool UpdatePublicFightObservation(Routine routine)
    {
        if (!_publicFightObservations.TryGetValue(routine, out var state))
        {
            return false;
        }

        if (routine.Plan.TargetSeat is not { } target || !TryTargetLocation(target, out var partner) ||
            !_actors.TryGetLocation(routine.Seat, out var actor))
        {
            Finish(routine);

            return true;
        }
        double deltaMs = Math.Max(0, (_clock - state.LastClock) * 1000);
        state.LastClock = _clock;
        //554FA0 increments the physical mover clock for a target outside43/44,
        //including stationary frames, then clears its moving flag at the limit.
        if (partner.Room is not (43 or 44))
        {
            state.MovementElapsedMs += deltaMs;
        }

        if (state.MovementElapsedMs >= state.MovementLimitMs)
        {
            state.MovementExpired = true;
        }

        bool moving = !state.MovementExpired && (actor.Room != partner.Room ||
            FlatDistance(actor.Pose.Origin, partner.Pose.Origin) > ConversationSpacing + .01f);
        if (moving)
        {
            if (routine.Points.Count == 0 && !routine.MotionPending && !PrepareLeg(routine))
            {
                //554BC0 retains chasing4 when its path preparation fails.
                //Do not enter an old Door handler with stale NextRoom data.
                routine.Stage = Stage.PendingRoute;
                _actors.SetMotion(routine.Seat, false, partner: target);

                return true;
            }

            return false;
        }
        routine.Points.Clear();
        routine.MotionPending = false;
        routine.Stage = Stage.Approach;
        var activity = ReadAiActivity(target);
        //5707A0's standing branch calls56C6A0 before5706E0 resets the rate to1.
        //For action-1 this includes its otherwise overwritten CRT draw.
        _ = AnimationRate(routine);
        _actors.SetMotion(routine.Seat, false, partner: target);
        state.WaitingElapsedMs += deltaMs;
        if (activity.F79)
        {
            BlockPublicReaction(new(4, 8, target), "native F79 observation continuation outside nonsexual scope");
            Finish(routine);

            return true;
        }
        //570C50's represented reciprocal talk7 case cancels following. Its
        //physical-model4 counterpart is not inferred from generic task state.
        if (activity.State == 7 && activity.PartnerSeat == routine.Seat || activity.Action != 34 ||
            state.WaitingElapsedMs >= routine.ApproachWaitMilliseconds)
        {
            Finish(routine);

            return true;
        }

        return true;
    }
}
