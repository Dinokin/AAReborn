using Godot;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    internal sealed record PublicFightObservation
    {
        internal double LastClock;
        internal readonly bool ReactsToEncounter;
        internal int MovementLimitMs;
        internal double MovementElapsedMs;
        internal double WaitingElapsedMs;
        internal bool Initialized;
        internal bool MovementExpired;
        internal bool ReactInitially;
        internal bool PoseActive;

        internal PublicFightObservation(double clock, bool reactsToEncounter)
        {
            LastClock = clock;
            ReactsToEncounter = reactsToEncounter;
        }
    }
    private readonly Dictionary<Routine, PublicFightObservation> _publicFightObservations = [];

    private bool BeginPublicFightObservation(
        int observer,
        int observerRoom,
        NpcReactionChoice choice,
        HashSet<int> busy)
    {
        if (!TryTargetLocation(choice.TargetSeat, out _))
        {
            return false;
        }

        var observationPlan = new NpcPlan((int)CampusAction.None, choice.TargetSeat, observerRoom);
        var routine = new Routine(observer, observationPlan, running: true)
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
            routine.Stage = RoutineStage.PendingRoute;
        }

        if (_publicFightObservations[routine].ReactInitially)
        {
            _publicFightObservations[routine].PoseActive = true;
            SetPublicFightObservationMotion(observer, choice.TargetSeat, playsSoloPose: true);
        }

        _routines[observer] = routine;
        busy.Add(observer);

        return true;
    }

    private CampusObservationMode EncounterObservationMode(int observerSeat)
    {
        if (_routines.TryGetValue(observerSeat, out var routine) && _publicFightObservations.TryGetValue(routine, out var observation))
        {
            return observation.ReactsToEncounter ? CampusObservationMode.Reactive : CampusObservationMode.Passive;
        }

        return CampusObservationMode.None;
    }

    //56FF40:5754F0 locomotion precedes557D40/5549F0's two mover draws,
    //then the15..20s and20..30s activity timers. QueueLeg calls this AFTER
    //its locomotion-rate setup, including a cross-room path refresh.
    private void InitializePublicFightObservationMotion(Routine routine)
    {
        var observationController = _publicFightObservations[routine];
        if (observationController.Initialized)
        {
            return;
        }

        observationController.MovementLimitMs = MovementMinimumLimitMilliseconds + _draw() % MovementLimitChoices;
        _ = _draw(); //literalfloat00736354 is0:10 + rand*unit*0, still draws.
        observationController.ReactInitially = observationController.ReactsToEncounter && routine.Plan.TargetSeat is { } observedSeat &&
            ReadAiActivity(observedSeat).IsEncounterActive && CanStartEncounterObservationMotion(routine, observedSeat);
        routine.ApproachFollowMilliseconds = ApproachFollowMinimumMilliseconds + _draw() % ApproachFollowDelayChoices;
        routine.ApproachWaitMilliseconds = ApproachWaitMinimumMilliseconds + _draw() % ApproachWaitDelayChoices;
        observationController.Initialized = true;
    }

    private bool CanStartEncounterObservationMotion(Routine routine, int observedSeat)
    {
        const float immediateDistance = 5.5f;
        if (_world.Location(routine.Seat) is not { } actor || !TryTargetLocation(observedSeat, out var partner) ||
            actor.Room != partner.Room)
        {
            return false;
        }

        float distance = actor.Pose.Origin.DistanceTo(partner.Pose.Origin);
        if (distance < immediateDistance)
        {
            return true;
        }
        if (distance > CampusPlayerTravel.ConversationDistance)
        {
            return false;
        }

        var observerPosition = actor.Pose.Origin;
        var finish = observerPosition + actor.Pose.Basis.Z.Normalized() * CampusPlayerTravel.ConversationDistance;

        return _world.Routes.CrossesWall(partner.Room, observerPosition, finish);
    }

    private bool UpdatePublicFightObservation(Routine routine)
    {
        if (!_publicFightObservations.TryGetValue(routine, out var observationController))
        {
            return false;
        }

        if (routine.Plan.TargetSeat is not { } observedSeat || !TryTargetLocation(observedSeat, out var partner) ||
            _world.Location(routine.Seat) is not { } actor)
        {
            Finish(routine);

            return true;
        }
        double rawFrameMilliseconds = (_clock - observationController.LastClock) * ReactionMillisecondsPerSecond;
        double deltaMs = Math.Max(0, rawFrameMilliseconds);
        observationController.LastClock = _clock;
        //554FA0 increments the physical mover clock for a target outside43/44,
        //including stationary frames, then clears its moving flag at the limit.
        if (partner.Room is not (AutomaticMaleHomeRoom or AutomaticFemaleHomeRoom))
        {
            observationController.MovementElapsedMs += deltaMs;
        }

        if (observationController.MovementElapsedMs >= observationController.MovementLimitMs)
        {
            observationController.MovementExpired = true;
        }

        var activity = ReadAiActivity(observedSeat);
        bool wasPosing = observationController.PoseActive;
        if (!activity.IsEncounterActive)
            observationController.PoseActive = false;

        bool moving = !observationController.MovementExpired && (actor.Room != partner.Room ||
            FlatDistance(actor.Pose.Origin, partner.Pose.Origin) > ConversationSpacing + PublicReactionSpacingTolerance);
        if (!moving)
        {
            routine.Points.Clear();
            routine.MotionPending = false;
            routine.Stage = RoutineStage.Approach;
            if (!activity.IsEncounterActive)
                _ = AnimationRate(routine);
        }

        if (activity.AiState is (int)CampusAiState.TargetTracking or (int)CampusAiState.Executing && activity.PartnerSeat == routine.Seat)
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
                routine.Stage = RoutineStage.PendingRoute;
                SetPublicFightObservationMotion(routine.Seat, observedSeat, playsSoloPose: false);

                return true;
            }

            // A moving observer takes the 5709C0 path. An in-room chase can keep a clip until its movement is reinitialized.
            if (wasPosing && (actor.Room != partner.Room || !activity.IsEncounterActive))
                SetMovementMotion(routine, moving: true);

            return false;
        }
        // 5707A0 sets the pose flag even when passive 5706E0 then restores standing.
        observationController.PoseActive = activity.IsEncounterActive;
        observationController.WaitingElapsedMs += deltaMs;
        bool react = activity.IsEncounterActive && observationController.ReactsToEncounter;
        bool passiveObservationActive = (activity.ActionId == (int)CampusAction.Fight || activity.IsEncounterActive) && !observationController.ReactsToEncounter;
        float rate = 1;
        if (react)
        {
            const float minimumRate = .7f;
            const int rateRangeBits = 0x3f000001;
            float range = BitConverter.Int32BitsToSingle(rateRangeBits);
            rate = CampusRandom.ToUnit(_draw()) * range + minimumRate;
        }
        SetPublicFightObservationMotion(routine.Seat, observedSeat, react, rate);

        if (!react && !passiveObservationActive ||
            observationController.WaitingElapsedMs >= routine.ApproachWaitMilliseconds)
        {
            Finish(routine);

            return true;
        }

        return true;
    }

    private void SetPublicFightObservationMotion(int observerSeat, int targetSeat, bool playsSoloPose, float rate = 1f)
    {
        _world.SetMotion(observerSeat, new(false)
        {
            Partner = targetSeat,
            Gesture = playsSoloPose ? CampusGesture.SoloEncounter : null,
            Rate = rate,
            EyeExpression = playsSoloPose ? CampusEyeExpression.Closed : CampusEyeExpression.Neutral,
        });
    }
}
