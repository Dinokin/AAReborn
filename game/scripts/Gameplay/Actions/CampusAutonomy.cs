using System.Runtime.CompilerServices;
using AAReborn.Audio;
using AAReborn.Characters;
using AAReborn.Gameplay.Actions.Activities;
using AAReborn.Gameplay.Actions.Conversations;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Gameplay.Modules;
using Godot;

namespace AAReborn.Gameplay.Actions;

internal sealed record CampusAutonomyCallbacks(Func<CampusActorLocation> PlayerLocation, Func<int, bool> PlayerArrived, Func<int, CampusGesture, double> GestureDuration, Func<int>? Draw = null)
{
    internal required Func<string, string, byte[]?> ReadMember { get; init; }
    internal Func<ClassData, int, int, RosterMember?>? ChangeClub { get; init; }
    internal CampusMusicTiming? Ambience { get; init; }
    internal Func<CampusSpeechCue, CampusVoicePlayback?>? PrepareSpeech { get; init; }
    internal Func<int, int, CharacterVoiceClip, CampusVoicePlayback?>? PlayPublicVoice { get; init; }
    internal Func<int, string?, CharacterVoiceClip?, int?, CampusVoicePlayback>? PrepareGroupLine { get; init; }
    internal Func<int?>? ReadManualPlayerBodySlot { get; init; }
    internal CampusAutonomyCheckpoint? Checkpoint { get; init; }
}

internal sealed partial class CampusAutonomy
{
    private const int NoActivitySeat = -1;
    private const double CampusMillisecondsPerSecond = 1000.0;
    private const int NoRoutineRoom = -1;
    private readonly CampusAutonomyCallbacks _callbacks;
    private readonly ClassData _class;
    private readonly Func<int> _draw;
    private readonly List<Gathering> _gatherings = [];
    private readonly Dictionary<int, Routine> _routines = [];
    private readonly CampusSocialState _social;
    private readonly CampusWorld _world;
    private float _movementScale = 1;
    private CampusPeriod _period;

    internal CampusAutonomy(ClassData details, CampusWorld world, CampusSocialState social, CampusAutonomyCallbacks callbacks)
    {
        _lowTalk = new CampusLowTalk(callbacks.ReadMember);
        _class = details;
        _world = world;
        _callbacks = callbacks;
        _draw = callbacks.Draw ?? CampusRandom.Draw;
        _social = social;
        _conversations = new CampusConversationActions(social);
        _social.ActiveAutonomy = this;
        _social.AiActivitySource = ReadAiActivity;
        NpcPlanner.PlanningCheckpoint? planning = callbacks.Checkpoint?.Planning;
        _planner = new NpcPlanner(_draw, new OriginalPlannerTables(callbacks.ReadMember, planning?.ValidatedTables), world.SchoolDay, () => PublicSlapPrompt is not null);

        if (planning is not null)
            planning.ValidatedTables = null;

        if (callbacks.Checkpoint is { } checkpoint)
        {
            RestoreCheckpoint(checkpoint);
        }
        else
        {
            Reset();
            InitializeLunchWithdrawal(world.SchoolDay.Period);
        }

        if (callbacks.Ambience is { } ambience)
            _social.AttachAmbience(ambience);
    }

    internal double Clock { get; private set; }
    internal event Action<IReadOnlyList<CampusEncounterRequest>>? EncountersReady;

    internal void Reset(bool retainAutomaticDate = false)
    {
        ClearPlanning();
        Gathering? returningDate = retainAutomaticDate ? _gatherings.Find(static gathering => gathering is { ActionId: (int)CampusAction.PromisedDate, PresentingResult: true }) : null;
        _specialAttackPending = false;
        _manualAiActivities.Clear();
        _manualGreetingRoutines.Clear();
        _promisedDateActivity = null;
        _idleGreetingPoses.Clear();
        ReleaseEncounterState(false);
        _encounterRoleFlags.Clear();
        _encounterContinuations.Clear();
        ResetEncounterGroupApproaches();
        _encounterReactionActors.Clear();
        ReleaseDoorFollower();
        _specialDoorPartners.Clear();

        foreach (Gathering gathering in _gatherings)
            RestoreTemporaryVisitParticipants(gathering);

        foreach (Routine routine in _routines.Values.ToArray())
        {
            if (returningDate is not null && routine.Gathering == returningDate)
                continue;

            CancelNpcEncounter(routine);
            RestoreNpcTouch(routine);
            _routines.Remove(routine.Seat);
        }

        _commandDeferrals.Clear();
        _contactsChanged = true;
        _publicContacts.Clear();
        _publicContactIdle.Clear();
        _publicContactFrameMilliseconds = 0;
        _gatherings.RemoveAll(gathering => gathering != returningDate);
        _npcOutings.Clear();
        _npcGathers.Clear();
        _planner.ResetRetries();
        ResetPublicReactions();
        _ready.Clear();
        _idleSecondaryMilliseconds.Clear();

        foreach (int actorSeat in _world.Locations.Keys)
        {
            if (returningDate?.Includes(actorSeat) == true)
                continue;

            _world.SetMotion(actorSeat, new CampusActorMotion(false));
            _ready[actorSeat] = Clock + IdleDelay(actorSeat);
        }

        _social.BeginPeriod();
    }

    private bool ExecutePlan(NpcPlan plan, PlanExecution execution, bool retryRoute = true)
    {
        (NpcCandidate actor, CampusPeriod period, List<NpcCandidate> candidates, HashSet<int> busy) = execution;
        int actorSeat = actor.Seat;
        int actorRoom = actor.Room;

        if (plan.TargetSeat == actorSeat)
            return false;

        if (plan.Action == (int)CampusAction.GroupEncounter)
        {
            BeginEncounterGroup(actorSeat, actorRoom, busy);

            return false;
        }

        if (CampusGroupRules.Supports(plan.Action))
        {
            int player = _class.PlayerSeat;
            bool canAskPlayer = CanInvitePlayerToGroup(plan.Action, actorRoom);
            CampusGroupTask? task = CampusGroupRules.Begin(new CampusGroupProposal(plan.Action, actor, period, plan.AboutSeat), candidates, GroupContext, canAskPlayer);

            if (task != null)
            {
                if (IsManualPlayer(player) && task.Participants.Contains(player) && OpenIncomingGroup is { } open)
                {
                    _social.RecordIncomingFriendIntroduction(task);
                    open(task);

                    return true;
                }

                var gathering = new Gathering(task);
                StartGathering(gathering);
                busy.UnionWith(gathering.Seats);
            }
            else
            {
                _ready[actorSeat] = Clock + IdleDelay(actorSeat);
            }

            return false;
        }

        if (StartPlanRoutine(actorSeat, actorRoom, plan, retryRoute) is not { } routine)
            return false;

        busy.Add(actorSeat);

        if (!IsOrdinaryLink(routine) && plan.TargetSeat is { } targetSeat)
            busy.Add(targetSeat);

        return false;
    }

    private Routine? StartPlanRoutine(int actorSeat, int actorRoom, NpcPlan plan, bool retryRoute = true)
    {
        var routine = new Routine(actorSeat, plan, ShouldRun(actorSeat, actorRoom, plan));

        if (!PrepareLeg(routine))
        {
            if (!retryRoute)
                return null;

            // 573E20 leaves the pending transition intact when its route is unavailable.
            // Retry that transition on the next update rather than drawing another action.
            routine.Stage = RoutineStage.PendingRoute;

            _world.SetMotion(actorSeat, new CampusActorMotion(false)
            {
                Action = plan.Action
            });
        }

        _routines[actorSeat] = routine;

        return routine;
    }

    private static bool IsPairedControllerRoutine(Routine routine) => routine is { Stage: RoutineStage.Acting, Plan.TargetSeat: not null, Gathering: null } and { FollowingPlayer: false, ObservingFight: false } && !IsOrdinaryLink(routine);

    private void UpdatePairedRoutines()
    {
        for (int index = _publicVoices.Count - 1; index >= 0; index--)
        {
            if (_publicVoices[index].Remaining(Clock).HasValue)
                _publicVoices.RemoveAt(index);
        }

        //Public dialogue and physical pair controllers finish before perception.
        //The snapshot also leaves a newly started pair until the next frame.
        RoutineSnapshot snapshot = default;
        Span<Routine> routines = snapshot;
        var count = 0;

        foreach (Routine routine in _routines.Values)
            routines[count++] = routine;

        foreach (Routine routine in routines[..count])
        {
            if (IsPairedControllerRoutine(routine) && !IsManualRoutineHeld(routine))
                UpdateRoutine(routine, 0);
        }
    }

    private void UpdateRoutine(Routine routine, float delta)
    {
        // An earlier shuffled handler can replace a conversation in this frame's snapshot.
        if (_routines.GetValueOrDefault(routine.Seat) != routine)
            return;

        if (FinishModuleCancellation(routine))
            return;

        if (routine.SummonsEndsMovement || routine.Stage == RoutineStage.PendingIdle)
        {
            EndMovement(routine);

            return;
        }

        if (!IsRoomReactionCurrent(routine))
        {
            Finish(routine);

            return;
        }

        if (UpdateOrdinaryLink(routine))
            return;

        if (UpdateNpcEncounter(routine))
            return;

        if (UpdatePublicContactPursuit(routine))
            return;

        if (UpdateFallRecovery(routine))
            return;

        if (UpdatePublicSlap(routine))
            return;

        if (UpdatePublicConversationReaction(routine))
            return;

        if (UpdatePublicFight(routine))
            return;

        if (UpdatePublicFightObservation(routine))
            return;

        if (UpdatePublicAffection(routine))
            return;

        if (routine.Stage == RoutineStage.PendingRoute)
        {
            if (routine.Plan.TargetSeat is { } targetSeat && !TryTargetLocation(targetSeat, out _))
                EndMovement(routine);
            else
                PrepareLeg(routine);

            return;
        }

        if (routine.Stage is RoutineStage.Gathering or RoutineStage.PlayerPrompt)
            return;

        if (routine.TracksLeader && UpdateFollower(routine))
            return;

        if (routine.Stage == RoutineStage.Acting)
        {
            if (Clock >= routine.Until)
            {
                if (routine.Speech.Count > 0 || routine.RefusalGesture)
                {
                    PlayNextLine(routine);

                    return;
                }

                EndModuleConversation(routine);

                if (FinishModuleCancellation(routine))
                    return;

                bool continuing = routine.Accepted && (StartNpcFollowAgreement(routine) || StartPairedActivity(routine));

                if (routine is { Accepted: true, Plan: { Action: (int)CampusAction.LewdPromise or (int)CampusAction.LewdReward, TargetSeat: { } promisePartner } })
                    _social.CompleteNpcPromiseConversation(routine.Plan.Action, routine.Seat, promisePartner, _class.CycleDay, _period);

                if (continuing)
                    return;

                if (FinishNpcEncounterConversation(routine))
                    return;

                if (CompletePublicReaction(routine))
                    return;

                if (routine.Plan.Action is >= (int)CampusAction.TrainIntelligence and <= (int)CampusAction.TrainClubAbility)
                    _social.CompleteTraining(routine.Seat, routine.Plan.Action, _draw);

                Finish(routine);
            }

            return;
        }

        if (_world.Location(routine.Seat) is not { } location)
        {
            EndMovement(routine);

            return;
        }

        // 559330 checks contact with the moving target on every update.
        // A queued approach endpoint can already be behind the other actor.
        if (routine is { Stage: RoutineStage.Approach, TracksLeader: false, ObservingFight: false, Plan.TargetSeat: { } approached } && TryTargetLocation(approached, out CampusActorLocation currentTarget) && HasReachedContactTarget(routine, location, currentTarget))
        {
            routine.Points.Clear();

            if (!BeginContactOrActivity(routine))
                EndMovement(routine);

            return;
        }

        if (!routine.MotionAdvanced)
            AdvanceMotion(routine, delta);

        if (_routines.GetValueOrDefault(routine.Seat) != routine)
            return;

        routine.MotionAdvanced = false;
        bool localTimedOut = routine.Stage is RoutineStage.Local or RoutineStage.Departing && routine.LocalDeadline > 0 && Clock >= routine.LocalDeadline;

        if (routine.MotionPending && !localTimedOut)
            return;

        if (localTimedOut)
            routine.Points.Clear();

        switch (routine.Stage)
        {
            case RoutineStage.Departing:
                CompleteDeparture(routine, location.Pose);

                return;
            case RoutineStage.Door:
                if (ContinueDoorMovement(routine, location))
                    return;

                break;
            case RoutineStage.RoomEntry:
                if (PrepareLeg(routine))
                    return;

                break;
            case RoutineStage.Approach:
                if (ContinueApproachMovement(routine))
                    return;

                goto case RoutineStage.Local;
            case RoutineStage.Local:
                if (UsesActivityRoomPlacement(routine.Gathering) || routine.Gathering is { ActionId: (int)CampusAction.FollowMe })
                {
                    WaitAtDestination(routine);

                    return;
                }

                if (!routine.TravelOnly && BeginActivity(routine))
                    return;

                break;
            case RoutineStage.Acting:
            case RoutineStage.Gathering:
            case RoutineStage.PlayerPrompt:
            case RoutineStage.Following:
            case RoutineStage.PendingRoute:
            case RoutineStage.PendingIdle:
            case RoutineStage.ContactWaiting:
            case RoutineStage.LinkedFacing:
                break;
        }

        EndMovement(routine);
    }

    private void CompleteSoloActivity(Routine routine, int action, int room)
    {
        if (action == (int)CampusAction.ChangeClothes)
            _world.SchoolDay.Prepare(routine.Seat, room);

        // 56E980 resolves solo training when local movement completes (or
        // times out), then requests idle0. There is no extra room dwell.
        bool inMatchingTrainingRoom = action switch
        {
            (int)CampusAction.TrainIntelligence => room == (int)CampusRoom.Library,
            (int)CampusAction.TrainStrength => room == (int)CampusRoom.AthleticField,
            (int)CampusAction.TrainClubAbility => room == CampusSchedule.ClubRoomId(routine.Seat, _class),
            _ => false
        };

        if (inMatchingTrainingRoom)
            _social.CompleteTraining(routine.Seat, action, _draw);

        Finish(routine);
    }

    private bool BeginActivity(Routine routine)
    {
        bool started = StartPlannedActivity(routine);

        if (started && routine is { Stage: RoutineStage.Acting, Plan.TargetSeat: { } recipient } && _social.Modules?.HasListeners(AauEventId.ConversationEnded) == true)
        {
            int? third = routine.Plan.Action is >= (int)CampusAction.ContestConversation and <= (int)CampusAction.JoinThreeCharacterEncounter ? routine.Plan.AboutSeat : null;
            routine.ActiveModuleConversation = new ActiveTalk(recipient, routine.Plan.Action, third);
        }

        return started;
    }

    private bool StartPlannedActivity(Routine routine)
    {
        if (!IsRoomReactionCurrent(routine))
            return false;

        if (IsEncounterGroupApproach(routine))
            return BeginEncounterGroupPairContact(routine);

        switch (routine.Plan.Action)
        {
            case (int)CampusAction.NeverMind when routine.Plan.TargetSeat is { } target && IsManualPlayer(target):
                return BeginOrdinaryActivity(routine);
            case (int)CampusAction.NeverMind:
                return BeginPublicNeverMindConversation(routine);
            case (int)CampusAction.Fight:
                return BeginPublicFight(routine);
            case >= (int)CampusAction.RecruitToClub and <= (int)CampusAction.BreakUp:
                return BeginPublicRomance(routine);
            case >= (int)CampusAction.Caress and <= (int)CampusAction.Kiss:
            case (int)CampusAction.RequestKiss:
            case (int)CampusAction.RequestHug:
                return BeginPublicAffection(routine);
            case (int)CampusAction.PromisedDate:
            case var forced when CampusSocialState.IsForcedConversation(forced):
                return BeginPublicAutomaticAlias(routine);
            case >= (int)CampusAction.ContestConversation and <= (int)CampusAction.FightIntervention:
                return BeginPublicConversationReaction(routine);
            case (int)CampusAction.Insult:
            case (int)CampusAction.AskToIgnore:
            case (int)CampusAction.AskToWear:
            case (int)CampusAction.GoAway:
            case (int)CampusAction.PublicSlap:
                return BeginPublicReaction(routine);
            case (int)CampusAction.ContestEncounter:
            case (int)CampusAction.EncounterObserved:
            case (int)CampusAction.JoinThreeCharacterEncounter:
                return BeginEncounterInterruption(routine);
            default:
                return BeginOrdinaryActivity(routine);
        }
    }

    private bool TryTargetLocation(int targetSeat, out CampusActorLocation location)
    {
        if (!IsManualPlayer(targetSeat) || ManualPlayerFollowingActivity)
            return _world.Locations.TryGetValue(targetSeat, out location);

        location = _callbacks.PlayerLocation();

        return true;
    }

    private void Finish(Routine routine)
    {
        FinishRoutine(routine, false);
    }

    private void FinishRoutine(Routine routine, bool ordinaryManualClose)
    {
        if (_routines.GetValueOrDefault(routine.Seat) != routine)
            return;

        EndModuleConversation(routine);
        CancelEncounterGroupApproach(routine);
        ClearIdleGreetingPose(routine.Seat);
        CancelNpcEncounter(routine);
        ForgetPublicAffection(routine);
        _publicFightObservations.Remove(routine);

        if (EndManualIntervention(routine, true))
            return;

        if (TryCancelPublicContact(routine))
            return;

        if (TryCancelPendingFight(routine))
            return;

        if (TryCancelPublicConversationReaction(routine))
            return;

        if (routine.Plan.Action != (int)CampusAction.ContestEncounter)
            _encounterRoleFlags.Remove(routine.Seat);

        _encounterReactionActors.Remove(routine.Seat);

        if (routine.Plan.Action != (int)CampusAction.ContestEncounter && routine.Plan.TargetSeat is { } formerPartner && !routine.ObservingFight && !IsOrdinaryLink(routine))
            _encounterRoleFlags.Remove(formerPartner);

        bool suppressIdleTurn = ordinaryManualClose || routine.FollowingPlayer || (routine.Plan.TargetSeat.HasValue && routine.Stage is RoutineStage.Acting or RoutineStage.PlayerPrompt);
        RestoreNpcTouch(routine);
        _routines.Remove(routine.Seat);

        if (_social.ActorAt(routine.Seat) is { } actor)
        {
            actor.NpcStatusOverride = null;
            actor.NpcInteractionLock = 0;
        }

        if (_class.Roster.ContainsKey(routine.Seat))
        {
            _world.SetMotion(routine.Seat, new CampusActorMotion(false));
            _ready[routine.Seat] = Clock + IdleDelay(routine.Seat, suppressTurn: suppressIdleTurn);
        }

        if (routine is { FollowingPlayer: false, ObservingFight: false, Stage: RoutineStage.Acting or RoutineStage.PlayerPrompt, Plan.TargetSeat: { } partnerSeat })
            if (!IsManualPlayer(partnerSeat) && _class.Roster.ContainsKey(partnerSeat))
            {
                _world.SetMotion(partnerSeat, new CampusActorMotion(false));
                _ready[partnerSeat] = Clock + IdleDelay(partnerSeat, suppressTurn: suppressIdleTurn);
            }
    }

    internal void DetachCampusSources()
    {
        ClearPlanning();
        FinalizePendingEncounters();

        if (_social.ActiveAutonomy == this)
        {
            _social.ActiveAutonomy = null;
            _social.AiActivitySource = null;
            _world.DetachSchoolDay(_social);
        }

        if (_callbacks.Ambience is { } ambience)
            _social.DetachAmbience(ambience);
    }

    [InlineArray(GameSession.SeatCount)]
    private struct RoutineSnapshot
    {
        private Routine _first;
    }

    internal enum RoutineStage
    {
        Door = 0,
        RoomEntry = 1,
        Approach = 2,
        Local = 3,
        Acting = 4,
        Gathering = 5,
        PlayerPrompt = 6,
        Following = 7,
        Departing = 8,
        PendingRoute = 9,
        ContactWaiting = 10,
        LinkedFacing = 11,
        PendingIdle = 12
    }

    private sealed class Routine(int actorSeat, NpcPlan plan, bool running)
    {
        internal readonly Queue<Vector3> Points = [];
        internal readonly int Seat = actorSeat;
        internal readonly Queue<CampusSpeechLine> Speech = [];
        internal bool Accepted;
        internal ActiveTalk? ActiveModuleConversation;
        internal float AnimationRate = 1;
        internal int ApproachFollowMilliseconds;
        internal int ApproachWaitMilliseconds;
        internal bool AutomaticPartingDeparture;
        internal int? ContactTarget;
        internal CampusSocialOutcome? EncounterOutcome;
        internal string? ExitFrame;
        internal double FollowElapsed;
        internal bool FollowingPlayer;
        internal Gathering? Gathering;
        internal LookOnlyTurn? GroupProposalTurn;
        internal int LastFollowerRoom;
        internal double LocalDeadline;
        internal Guid? ModuleCancellation;
        internal int MotionActionId = plan.Action;
        internal bool MotionAdvanced;
        internal bool MotionPending;
        internal int NextRoom;
        internal bool ObservingFight;
        internal OrdinaryLinkState? OrdinaryLink;
        internal PendingRoutineVoice? PendingVoice;
        internal NpcPlan Plan = plan;
        internal double PublicPursuitElapsedMilliseconds;
        internal bool PublicPursuitInitialized;
        internal int PublicPursuitLimitMilliseconds;
        internal bool PublicReactionEscape;
        internal bool RefusalGesture;
        internal bool RoomReaction;
        internal bool Running = running;
        internal RoutineStage Stage;
        internal bool SummonsEndsMovement;
        internal (int OriginalRoom, Transform3D Initiator, Transform3D Recipient)? TouchPoses;
        internal bool TravelOnly;
        internal double Until;
        internal int VoiceVariant;
        internal Vector3 PathGoal { get; private set; }

        internal bool FollowsActivityLeader => Plan.TargetSeat.HasValue && (Gathering is { Group: null } || UsesGroupRoomPlacement(Gathering) || (Gathering is { } gathering && CampusGroupRules.IsOuting(gathering.ActionId)) || TravelOnly);

        internal bool TracksLeader => FollowingPlayer || FollowsActivityLeader;

        internal void EnqueueWaypoint(Vector3 point)
        {
            PathGoal = point;
            Points.Enqueue(point);
        }
    }

    private sealed record PlanExecution(NpcCandidate Actor, CampusPeriod Period, List<NpcCandidate> Candidates, HashSet<int> ReservedSeats);
}