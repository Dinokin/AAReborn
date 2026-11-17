using Godot;

internal sealed partial class CampusAutonomy
{
    private const int NoEncounterObservationMode = -1;
    private const int ReactiveEncounterObservationMode = 1;
    private const int PassiveEncounterObservationMode = 0;

    private sealed class PublicFightObservation(double clock, bool reactsToEncounter)
    {
        internal double LastClock = clock;
        internal readonly bool ReactsToEncounter = reactsToEncounter;
        internal int MovementLimitMs;
        internal double MovementElapsedMs;
        internal double WaitingElapsedMs;
        internal bool Initialized;
        internal bool MovementExpired;
        internal bool ReactInitially;
        internal bool PoseActive;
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

        var plan = new NpcPlan((int)CampusAction.None, choice.TargetSeat, room);
        var routine = new Routine(observer, plan, running: true)
        {
            ObservingFight = true
        };
        bool reactsToEncounter = choice.Token == (int)NpcReactionToken.ObserveAlternate;
        _publicFightObservations[routine] = new(_clock, reactsToEncounter);
        if (!PrepareLeg(routine))
        {
            //56FF40 retains activity4 even when its dynamic mover cannot
            //produce a current path. Keep the accepted observation intent.
            routine.AnimationRate = AnimationRate(routine);
            InitializePublicFightObservationMotion(routine);
            routine.Stage = Stage.PendingRoute;
        }

        if (_publicFightObservations[routine].ReactInitially)
        {
            _publicFightObservations[routine].PoseActive = true;
            _actors.SetMotion(
                observer,
                false,
                partner: choice.TargetSeat,
                gesture: CampusGesture.EncounterObservation);
        }

        _routines[observer] = routine;
        busy.Add(observer);

        return true;
    }

    private int EncounterObservationMode(int seat)
    {
        if (_routines.TryGetValue(seat, out var routine) && _publicFightObservations.TryGetValue(routine, out var observation))
        {
            return observation.ReactsToEncounter ? ReactiveEncounterObservationMode : PassiveEncounterObservationMode;
        }

        return NoEncounterObservationMode;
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

        state.MovementLimitMs = MovementMinimumLimitMilliseconds + Draw() % MovementLimitChoices;
        _ = Draw(); //literalfloat00736354 is0:10 + rand*unit*0, still draws.
        state.ReactInitially = state.ReactsToEncounter && routine.Plan.TargetSeat is { } target &&
            ReadAiActivity(target).F79 && CanStartEncounterObservationMotion(routine, target);
        routine.ApproachFollowMilliseconds = ApproachFollowMinimumMilliseconds + Draw() % ApproachFollowDelayChoices;
        routine.ApproachWaitMilliseconds = ApproachWaitMinimumMilliseconds + Draw() % ApproachWaitDelayChoices;
        state.Initialized = true;
    }

    private bool CanStartEncounterObservationMotion(Routine routine, int target)
    {
        const float immediateDistance = 5.5f;
        if (!_actors.TryGetLocation(routine.Seat, out var actor) || !TryTargetLocation(target, out var partner) ||
            actor.Room != partner.Room)
        {
            return false;
        }

        float distance = actor.Pose.Origin.DistanceTo(partner.Pose.Origin);
        if (distance < immediateDistance)
        {
            return true;
        }
        if (distance > CampusMotion.ConversationDistance)
        {
            return false;
        }

        var start = actor.Pose.Origin;
        var finish = start + actor.Pose.Basis.Z.Normalized() * CampusMotion.ConversationDistance;

        return _rooms.CrossesWall(partner.Room, start, finish);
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
        double computedVal2 = (_clock - state.LastClock) * ReactionMillisecondsPerSecond;
        double deltaMs = Math.Max(0, computedVal2);
        state.LastClock = _clock;
        //554FA0 increments the physical mover clock for a target outside43/44,
        //including stationary frames, then clears its moving flag at the limit.
        if (partner.Room is not (AutomaticFirstHomeRoom or AutomaticSecondHomeRoom))
        {
            state.MovementElapsedMs += deltaMs;
        }

        if (state.MovementElapsedMs >= state.MovementLimitMs)
        {
            state.MovementExpired = true;
        }

        var activity = ReadAiActivity(target);
        if (!activity.F79)
        {
            state.PoseActive = false;
        }
        bool moving = !state.MovementExpired && (actor.Room != partner.Room ||
            FlatDistance(actor.Pose.Origin, partner.Pose.Origin) > ConversationSpacing + PublicReactionSpacingTolerance);
        if (!moving)
        {
            routine.Points.Clear();
            routine.MotionPending = false;
            routine.Stage = Stage.Approach;
            if (!activity.F79)
            {
                _ = AnimationRate(routine);
            }

            CampusGesture? gesture = activity.F79 && state.ReactsToEncounter ? CampusGesture.EncounterObservation : null;
            _actors.SetMotion(
                routine.Seat,
                false,
                partner: target,
                gesture: gesture);
        }

        if (activity.State is (int)CampusAiState.NativeTask4 or (int)CampusAiState.Executing && activity.PartnerSeat == routine.Seat)
        {
            Finish(routine);

            return true;
        }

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
        state.WaitingElapsedMs += deltaMs;
        bool react = activity.F79 && state.ReactsToEncounter;
        bool watch = (activity.Action == (int)CampusAction.Fight || activity.F79) && !state.ReactsToEncounter;
        if (react)
        {
            state.PoseActive = true;
            const float minimumRate = .7f;
            const int rateRangeBits = 0x3f000001;
            const int randomUnitBits = 0x38000100;
            float range = BitConverter.Int32BitsToSingle(rateRangeBits);
            float unit = BitConverter.Int32BitsToSingle(randomUnitBits);
            float rate = Draw() * unit * range + minimumRate;
            _actors.SetMotion(
                routine.Seat,
                false,
                partner: target,
                gesture: CampusGesture.EncounterObservation,
                animationRate: rate);
        }
        else if (watch)
        {
            _actors.SetMotion(routine.Seat, false, partner: target);
        }

        if (!react && !watch ||
            state.WaitingElapsedMs >= routine.ApproachWaitMilliseconds)
        {
            Finish(routine);

            return true;
        }

        return true;
    }
}
