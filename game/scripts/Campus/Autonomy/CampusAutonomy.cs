using Godot;

internal sealed partial class CampusAutonomy
{
    private const float ConversationSpacing = CampusMotion.ConversationDistance;
    private const double ConversationEndDelay = 1;
    private const double CampusMillisecondsPerSecond = 1000.0;
    private const int ApproachFollowMinimumMilliseconds = 15000;
    private const int ApproachFollowDelayChoices = 5001;
    private const int ApproachWaitMinimumMilliseconds = 20000;
    private const int ApproachWaitDelayChoices = 10001;
    private const int MovementMinimumLimitMilliseconds = 30000;
    private const int MovementLimitChoices = 20001;
    private const float FollowContactDistance = 5.51f;
    private const float FollowPathClearance = 5.52f;
    private const float FollowMaximumMatchingDistance = 13;
    private const double LocalRouteMinimumSeconds = 25;
    private const int LocalRouteDelayChoices = 5001;
    private const int HomeStudyMinimumMilliseconds = 10000;
    private const int HomeStudyDelayChoices = 50001;
    private const int NoRoutineRoom = -1;
    private const int NativeFirstGroupAction = 53;
    private const int NativeLastGroupAction = 60;
    private const int NativeLastGroupTrainingAction = 55;
    private const int GroupHaveLunchAction = 56;
    private const int GroupTakeRestAction = 57;
    private const int NativeFriendIntroductionAction = 61;
    private const int FriendIntroductionAnnouncementRow = 47;
    private const double GroupBreakResultDelaySeconds = 2;
    private const int PrepareForPeriodAction = 105;
    private const int SoloIntelligenceTrainingAction = 108;
    private const int SoloStrengthTrainingAction = 109;
    private const int SoloClubTrainingAction = 110;
    private const int TogetherForeverAction = 81;
    private const int MurderAction = 82;
    private const float MinimumLocalRouteDistance = 25;
    private const float MovementFacingTolerance = .001f;
    private const int NearbyInviteRouteRoomCount = 2;
    private const int WanderRunRollChoices = 100;
    private const int TeacherWanderRunThresholdOffset = 30;
    private const int RunningEnergeticMood = 0;
    private const int RunningEmbarrassedMood = 1;
    private const int RunningJealousMood = 2;
    private const int RunningAngryMood = 3;
    private const int RunningSadMood = 4;
    private const int RunningRelaxedMood = 5;
    private const int RunningArousedMood = 6;
    private const int RunningSeriousMood = 7;
    private const int RunningNormalMood = 8;
    private const int EnergeticOrArousedRunThreshold = 60;
    private const int EmbarrassedRunThreshold = 20;
    private const int JealousRunThreshold = 40;
    private const int AngryRunThreshold = 80;
    private const int SeriousOrNormalRunThreshold = 40;
    private const float TeacherAnimationScale = 1.5f;
    private const int RainbowAnimationTrait = 38;
    private const float RainbowAnimationScale = 3;
    private const int LocomotionLoveAxis = 0;
    private const int LocomotionLikeAxis = 1;
    private const int LocomotionStrongRelationshipLevel = 0;
    private const float RelationshipAnimationBonus = .2f;
    private const float SpecialAttackAnimationRate = .7f;
    private const float DistantInviteAnimationRate = 1.8f;
    private const float NearbyInviteAnimationRate = 1.3f;
    private const float SingleRoomInviteAnimationRate = 1.4f;
    private const float ObservationAnimationRate = 1.5f;
    private const float EnergeticWanderAnimationRate = 1.3f;
    private const float EmbarrassedWanderAnimationRate = .7f;
    private const float JealousWanderAnimationRate = 1.2f;
    private const float AngryWanderAnimationRate = 1.5f;
    private const float SadWanderAnimationRate = .6f;
    private const float RelaxedWanderAnimationRate = .8f;
    private const float SeriousWanderAnimationRate = 1.1f;
    private const float NormalWanderAnimationRate = .9f;

    private enum RoutineStage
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
    }

    private sealed record Gathering(
        int ActionId,
        int Initiator,
        int DestinationRoom,
        IReadOnlyList<int> Invitees,
        CampusGroupTask? Group)
    {
        internal IEnumerable<int> Seats
        {
            get
            {
                return Invitees.Prepend(Initiator);
            }
        }

        internal bool Failed;
        internal bool WaitingForChoice;
        internal int? PlayerChoice;
        internal double GroupSpeechUntil;
        internal bool GroupReplyStarted;
        internal bool WaitingToGather;
        internal bool PlayerTravelExpired;
        internal double? GroupResultAt;
        internal bool WaitingForPlayerGroupProposal;
        internal double? PlayerGroupTravelDeadline;
        internal double StudyUntil;
        internal (int Seat, Transform3D Pose)[]? StudyStationPoses;
        internal EncounterGroupState? EncounterGroup;

        internal int Partner(int participantSeat)
        {
            return Group is not null ? NoActivitySeat :
            participantSeat == Initiator ? Invitees[0] : Initiator;
        }

        internal bool Includes(int participantSeat)
        {
            return participantSeat == Initiator || Invitees.Contains(participantSeat);
        }
    }

    private sealed class Routine(int actorSeat, NpcPlan plan, bool running)
    {
        internal readonly int Seat = actorSeat;
        internal NpcPlan Plan = plan;
        internal bool Running = running;
        internal OrdinaryLinkState? OrdinaryLink;
        internal float AnimationRate = 1;
        internal bool MotionAdvanced;
        internal bool MotionPending;
        internal int? ContactTarget;
        internal readonly Queue<Vector3> Points = [];
        internal int MotionActionId = plan.Action;
        internal RoutineStage Stage;
        internal int NextRoom;
        internal string? ExitFrame;
        internal double Until;
        internal double LocalDeadline;
        internal int ApproachFollowMilliseconds;
        internal int ApproachWaitMilliseconds;
        internal bool PublicPursuitInitialized;
        internal int PublicPursuitLimitMilliseconds;
        internal double PublicPursuitElapsedMilliseconds;
        internal bool ObservingFight;
        internal bool PublicReactionEscape;
        internal bool RoomReaction;
        internal Gathering? Gathering;
        internal readonly Queue<CampusSpeechLine> Speech = [];
        internal int VoiceVariant;
        internal bool Accepted;
        internal CampusSocialOutcome? EncounterOutcome;
        internal (int OriginalRoom, Transform3D Initiator, Transform3D Recipient)? TouchPoses;
        internal bool RefusalGesture;
        internal bool TravelOnly;
        internal bool AutomaticPartingDeparture;
        internal bool FollowingPlayer;
        internal int LastPlayerRoom = NoRoutineRoom;
        internal double LastFollowUpdate;
        internal double FollowElapsed;
    }

    private readonly ClassData _class;
    private readonly CampusPopulation _actors;
    private readonly CampusRoomView _rooms;
    private readonly CampusSocialState _social;
    private readonly NpcPlanner _planner;
    private readonly Func<CampusActorLocation> _playerLocation;
    private readonly Func<int, bool> _playerArrived;
    private readonly CampusGroupRules _groupRules = new();
    private readonly CampusLowTalk _lowTalk = new();
    private readonly Dictionary<int, Routine> _routines = [];
    private readonly List<Gathering> _gatherings = [];
    private readonly Dictionary<int, double> _ready = [];
    private readonly HashSet<int> _visitedClassroom = [];
    private readonly Func<int>? _sharedDraw;
    private double _clock;
    private CampusPeriod _period;
    private float _movementScale = 1;

    internal CampusAutonomy(
        ClassData details,
        CampusPopulation actors,
        CampusRoomView rooms,
        CampusSocialState social,
        Func<CampusActorLocation> playerLocation,
        Func<int, bool> playerArrived,
        Func<int>? sharedDraw = null)
    {
        _class = details;
        _actors = actors;
        _rooms = rooms;
        _social = social;
        _playerLocation = playerLocation;
        _playerArrived = playerArrived;
        _sharedDraw = sharedDraw;
        _social.SchoolDay = actors.SchoolDay;
        _social.AiActivitySource = ReadAiActivity;
        _planner = new NpcPlanner(
            Draw,
            _visitedClassroom.Contains,
            actors.SchoolDay,
            () => PublicSlapPrompt is not null);
        Reset();
        InitializeLunchWithdrawal(actors.SchoolDay.Period);
    }

    internal event Action<int, int, AudioStream>? SpeechStarted;
    internal event Action<int, int, AudioStream>? EscapeVoiceStarted;
    internal event Action<int>? SpeechStopped;
    internal event Action<int, int, IReadOnlyList<int>, bool, int?>? PlayerActivityFinished;
    internal event Action<int, int, int>? PlayerEffortRequested;
    internal event Action<int, string, AudioStream?>? PlayerGroupLineStarted;
    internal event Action<IReadOnlyList<CampusEncounterRequest>>? EncountersReady;
    internal Func<int, NpcPlan, bool>? PlayerPrompt
    {
        get; set;
    }

    internal bool CanStartPlayerActivity(int partner)
    {
        return !ReadAiActivity(partner).HasGroupEncounterPairContext && !IsPublicSlapRecovering(partner) && ContactForSeat(partner) is null && !IsPublicContactIdlePending(partner) &&
        !_gatherings.Any(
            gathering => gathering.Includes(partner) || gathering.Includes(_class.PlayerSeat));
    }

    private Routine? ActiveConversation(int participantSeat)
    {
        return _routines.Values.FirstOrDefault(
            routine =>
        routine.Stage == RoutineStage.Acting && routine.Plan.TargetSeat is { } partner &&
        (routine.Seat == participantSeat || partner == participantSeat ||
            routine.Plan.Action is >= FirstNativeInterruptionAction and <= LastNativeInterruptionAction && routine.Plan.AboutSeat == participantSeat));
    }

    internal bool HasConversationPartner(int participantSeat)
    {
        return ActiveConversation(participantSeat) is not null;
    }

    internal bool CanStartPlayerConversation(int partnerSeat)
    {
        return CanStartPlayerActivity(partnerSeat) && !HasConversationPartner(partnerSeat);
    }

    internal bool IsChangingRooms(int actorSeat)
    {
        return _routines.TryGetValue(actorSeat, out var routine) &&
            routine.Stage is RoutineStage.Door or RoutineStage.RoomEntry;
    }

    internal int? InterruptiblePartner(int participantSeat, int currentRoom)
    {
        if (ActiveConversation(participantSeat) is not { } routine || !CanStartPlayerActivity(participantSeat) ||
            CampusSocialState.IsEncounterConversation(routine.Plan.Action) && !_npcEncounters.ContainsKey(routine))
        {
            return null;
        }

        int partner = routine.Seat == participantSeat ? routine.Plan.TargetSeat!.Value : routine.Seat;

        return partner != _class.PlayerSeat && CanStartPlayerActivity(partner) &&
            _actors.TryGetLocation(partner, out var location) && location.Room == currentRoom ? partner : null;
    }

    internal void CompleteInterruption(int participantSeat, int partner)
    {
        if (ActiveConversation(participantSeat) is { } routine &&
            (routine.Seat == partner || routine.Plan.TargetSeat == partner))
        {
            Finish(routine);
        }
    }

    internal void ReleasePlayerPrompt(int actorSeat)
    {
        if (_routines.TryGetValue(actorSeat, out var routine) && routine.Stage == RoutineStage.PlayerPrompt)
        {
            if (routine.Plan.Action == (int)CampusAction.GoodbyeKiss)
            {
                CompletePublicAffection(routine);
            }
            else
            {
                Finish(routine);
            }
        }
    }

    internal void StartPlayerActivity(CampusSocialOutcome outcome, int destination)
    {
        int player = _class.PlayerSeat;
        int partner = outcome.InitiatorSeat == player ? outcome.RecipientSeat : outcome.InitiatorSeat;
        InterruptForPlayer(partner);
        int[] invitees = [outcome.RecipientSeat];
        var gathering = new Gathering(
            outcome.Action,
            outcome.InitiatorSeat,
            destination,
            invitees,
            null);
        StartGathering(gathering);
    }

    internal void ChooseEffort(int choice)
    {
        var gathering = _gatherings.FirstOrDefault(
            task => task.Includes(_class.PlayerSeat) && task.WaitingForChoice);
        if (gathering is not null)
        {
            gathering.PlayerChoice = choice;
        }
    }

    internal void CancelPlayerActivity()
    {
        var gathering = _gatherings.FirstOrDefault(
            task => task.Includes(_class.PlayerSeat));
        if (gathering is null)
        {
            return;
        }

        foreach (int participantSeat in gathering.Seats)
        {
            if (_routines.TryGetValue(participantSeat, out var routine))
            {
                Finish(routine);
            }
        }

        _gatherings.Remove(gathering);
        PlayerActivityFinished?.Invoke(
            gathering.ActionId,
            gathering.Initiator,
            gathering.Invitees,
            false,
            null);
    }

    // Destinations for the original With and WithNonChat tasks (59CCE0).
    internal int PairDestination(int action, int initiator, int currentRoom)
    {
        return action switch
        {
            >= (int)CampusAction.ChatDailyLife and <= (int)CampusAction.ChatLewdTopics => currentRoom,
            (int)CampusAction.StudyTogether => (int)CampusRoom.Library,
            (int)CampusAction.DoSports => (int)CampusRoom.AthleticField,
            (int)CampusAction.DoClubActivity => CampusSchedule.ClubRoomId(initiator, _class),
            (int)CampusAction.Massage or (int)CampusAction.RequestMassage => currentRoom,
            (int)CampusAction.GoToClass => (int)CampusRoom.Classroom,
            (int)CampusAction.HaveLunch => (int)CampusRoom.Rooftop,
            (int)CampusAction.TakeRest => (int)CampusRoom.Courtyard,
            (int)CampusAction.GoHome => (int)CampusRoom.Station,
            >= (int)CampusAction.HaveFun and <= (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.LewdReward => (int)CampusRoom.Station,
            >= (int)CampusAction.SkipClass and <= (int)CampusAction.SkipClassSurpriseEncounter => NoRoutineRoom,
            _ => NoRoutineRoom,
        };
    }

    internal void Reset()
    {
        _specialAttackPending = false;
        _manualAiActivities.Clear();
        _manualGreetingRoutines.Clear();
        _promisedDateActivity = null;
        _idleGreetingPoses.Clear();
        ReleaseEncounterState(assignIdle: false);
        _encounterRoleFlags.Clear();
        _encounterContinuations.Clear();
        ResetEncounterGroupApproaches();
        _encounterReactionActors.Clear();
        ReleaseDoorFollower();
        foreach (var gathering in _gatherings)
        {
            RestoreHomeStudyParticipants(gathering);
        }

        foreach (var routine in _routines.Values)
        {
            CancelNpcEncounter(routine);
            RestoreNpcTouch(routine);
        }

        _routines.Clear();
        _publicContacts.Clear();
        _publicContactIdle.Clear();
        _publicContactFrameMilliseconds = 0;
        _gatherings.Clear();
        _npcOutings.Clear();
        _npcGathers.Clear();
        _planner.ResetRetries();
        ResetPublicReactions();
        _ready.Clear();
        _idleSecondaryMilliseconds.Clear();
        foreach (int actorSeat in _actors.Seats)
        {
            _actors.SetMotion(actorSeat, false);
            _ready[actorSeat] = _clock + IdleDelay(actorSeat);
        }
        _social.BeginPeriod();
    }

    internal void Update(
        double delta,
        CampusPeriod period,
        float movementScale,
        int playerRoom)
    {
        bool autoPlayerEnabled = CampusSocialRules.AdditionalFlag("pc_auto_mode");
        SyncAutoPlayer(autoPlayerEnabled);
        if (_actors.SchoolDay.Period != period)
        {
            _actors.SetPeriod(period);
        }
        InitializeLunchWithdrawal(period);
        // 55BA10 latches classroom entry until the daily reset in 519FD0.
        foreach (int actorSeat in _actors.Seats)
        {
            if (_actors.TryGetLocation(actorSeat, out var location) && location.Room == (int)CampusRoom.Classroom)
            {
                _visitedClassroom.Add(actorSeat);
            }
        }

        if (!CampusSchedule.IsFreeTime(period) || delta <= 0)
        {
            return;
        }

        _period = period;
        _movementScale = movementScale;
        _clock += delta;
        _publicContactFrameMilliseconds = delta * CampusMillisecondsPerSecond;
        UpdatePairedRoutines();

        ContinueEncounterGroupApproaches();
        CompleteGatherings();
        // 55BA10 advances controller geometry in roster order before observation.
        // Paired controllers have already advanced; movement handlers run later
        // in shuffled order.
        foreach (int actorSeat in _class.Roster.Keys)
        {
            AdvancePublicContactMotion(actorSeat);
            if (_routines.TryGetValue(actorSeat, out var routine))
            {
                if (!IsManualRoutineHeld(routine))
                {
                    global::CampusAutonomy.Routine movingRoutine = routine;
                    float scaledMovementDeltaSeconds = (float)delta * MovementScaleFor(actorSeat);
                    AdvanceMotion(movingRoutine, scaledMovementDeltaSeconds);
                }
                else if (!_manualInteractionSeats.Contains(actorSeat) && routine.Stage is RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Approach or RoutineStage.Local or RoutineStage.Departing)
                {
                    SetMovementMotion(routine, false);
                }
            }
        }
        ObservePublicReactions();

        int player = _class.PlayerSeat;
        // 55BA10 shuffles the full roster on every active update, including the manual
        // player's slot, before eligibility checks. Individual timers gate new plans.
        var order = _class.Roster.Keys.ToArray();
        for (int shuffleIndex = 1; shuffleIndex < order.Length; shuffleIndex++)
        {
            int swap = Draw() % (shuffleIndex + 1);
            (order[shuffleIndex], order[swap]) = (order[swap], order[shuffleIndex]);
        }
        foreach (int actorSeat in order)
        {
            if (_lunchWithdrawn.Contains(actorSeat))
            {
                continue;
            }

            if (UpdatePublicContactSeat(actorSeat))
            {
                continue;
            }

            if (_routines.TryGetValue(actorSeat, out var routine) && !IsManualRoutineHeld(routine) &&
                !IsPairedControllerRoutine(routine))
            {
                UpdateRoutine(routine, 0);
            }
            if (IsManualInteractionReserved(actorSeat))
            {
                continue;
            }

            if (IsManualPlayer(actorSeat))
            {
                continue;
            }
            // A preceding handler can end a pair or cross a doorway. Later
            // actors must see those new reservations and current room IDs.
            var busy = ReservedSeats();
            if (!_actors.TryGetLocation(actorSeat, out var location) || location.Room is >= PublicActivityRoomLimit and <= LastFollowerTimeoutPausedRoom)
            {
                continue;
            }
            // An unoccupied wanderer can notice a pair without first finishing
            // its walk (553220 excludes paired state 7, not locomotion).
            bool unpairedWander = _routines.TryGetValue(actorSeat, out var wanderingRoutine) && !wanderingRoutine.AutomaticPartingDeparture && !wanderingRoutine.PublicReactionEscape && wanderingRoutine.Plan.Action == (int)CampusAction.None &&
                !wanderingRoutine.Plan.TargetSeat.HasValue &&
                wanderingRoutine.Stage is RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Local or RoutineStage.Acting;
            bool unpairedLink = _routines.TryGetValue(actorSeat, out var observationLink) && OrdinaryLinkCanReact(observationLink);
            if ((!busy.Contains(actorSeat) || unpairedWander || unpairedLink) &&
                (PlanEncounterContinuation(actorSeat, busy) || PlanEncounterObservation(actorSeat, busy)))
            {
                continue;
            }

            if (_routines.TryGetValue(actorSeat, out var planningLink) && planningLink.Plan.Action == StalkFromAfarAction &&
                planningLink.OrdinaryLink is { } planningState)
            {
                planningState.ControllerTarget = null; //517C80 clears158 before priority/ordinary planning.
            }

            if (TryPlanPublicReaction(actorSeat, delta, busy))
            {
                InitializePendingOrdinaryLink(actorSeat);
                if (_publicReactionPromptOpened)
                {
                    break;
                }

                continue;
            }
            bool linkedOrdinary = _routines.TryGetValue(actorSeat, out var linked) && OrdinaryLinkCanPlan(linked);
            if (UpdateIdleGreetingPose(actorSeat))
            {
                InitializePendingOrdinaryLink(actorSeat);

                continue;
            }
            if (busy.Contains(actorSeat) && !linkedOrdinary || _clock < _ready.GetValueOrDefault(actorSeat))
            {
                InitializePendingOrdinaryLink(actorSeat);
                continue;
            }
            var subjects = new List<NpcCandidate>();
            foreach (int candidate in _actors.Seats)
            {
                if (!IsManualPlayer(candidate) && _actors.TryGetLocation(candidate, out var candidateLocation))
                {
                    var subject = new NpcCandidate(candidate, candidateLocation.Room);
                    subjects.Add(subject);
                }
            }
            if (IsManualPlayer(player) && playerRoom is >= 0 and < PublicActivityRoomLimit && _class.Roster.ContainsKey(player))
            {
                var playerSubject = new NpcCandidate(player, playerRoom);
                subjects.Add(playerSubject);
            }
            if (Plan(
                actorSeat,
                location.Room,
                period,
                subjects,
                busy))
            {
                break;
            }
            InitializePendingOrdinaryLink(actorSeat);
        }
        _social.UpdatePopularityCache();
    }

    private HashSet<int> ReservedSeats()
    {
        var busy = new HashSet<int>(_routines.Keys);
        busy.UnionWith(_manualInteractionSeats);
        busy.UnionWith(_encounterParticipants);
        foreach (var routine in _routines.Values)
        {
            if (!routine.FollowingPlayer && !routine.ObservingFight && !IsOrdinaryLink(routine) && routine.Plan.TargetSeat is { } targetSeat)
            {
                busy.Add(targetSeat);
            }

            if (routine.Plan.Action is >= FirstNativeInterruptionAction and <= LastNativeInterruptionAction && routine.Plan.AboutSeat is { } thirdSeat)
            {
                busy.Add(thirdSeat);
            }
        }
        if (_gatherings.Any(
            gathering => gathering.Includes(_class.PlayerSeat)))
        {
            busy.Add(_class.PlayerSeat);
        }

        return busy;
    }

    private bool Plan(
        int actorSeat,
        int actorRoom,
        CampusPeriod period,
        List<NpcCandidate> subjects,
        HashSet<int> busy)
    {
        var candidates = subjects.Where(
            candidate => candidate.Seat != actorSeat &&
            (!IsManualPlayer(candidate.Seat) || PlayerPrompt is not null) &&
            IsAvailableOrdinaryTarget(candidate.Seat, busy)).ToList();

        if (_planner.Plan(
            actorSeat,
            actorRoom,
            period,
            _class,
            candidates,
            _social,
            subjects) is not { } plan)
        {
            // Degenerate coefficient tables resume selection next frame without forcing a different branch.
            return false;
        }

        if (plan.Action == EncounterGroupAction)
        {
            BeginEncounterGroup(actorSeat, actorRoom, busy);

            return false;
        }

        if (CampusGroupRules.Supports(plan.Action))
        {
            int player = _class.PlayerSeat;
            bool canAskPlayer = OpenIncomingGroup is not null && CanAskPlayerToJoinGroup?.Invoke(actorRoom) == true &&
                !CampusSocialRules.AdditionalFlag("pc_auto_mode") &&
                !CampusSocialRules.AdditionalFlag("disable_npc_to_pc_action");
            var task = canAskPlayer
                ? _groupRules.BeginIncoming(
                    plan.Action,
                    actorSeat,
                    actorRoom,
                    _class,
                    period,
                    candidates,
                    _social,
                    Draw,
                    _clock,
                    plan.AboutSeat,
                    (from, to) => _rooms.GetExits(from).Contains(to))
                : _groupRules.Begin(
                    plan.Action,
                    actorSeat,
                    actorRoom,
                    _class,
                    period,
                    candidates,
                    _social,
                    Draw,
                    _clock,
                    plan.AboutSeat,
                    (from, to) => _rooms.GetExits(from).Contains(to));
            if (task is { } group)
            {
                if (IsManualPlayer(player) && group.Participants.Contains(player) && OpenIncomingGroup is { } open)
                {
                    _social.RecordIncomingFriendIntroduction(group);
                    open(group);

                    return true;
                }
                var gathering = new Gathering(
                    group.ActionId,
                    group.Initiator,
                    group.DestinationRoom,
                    group.Participants,
                    group);
                StartGathering(gathering);
                busy.UnionWith(gathering.Seats);
            }
            else
            {
                _ready[actorSeat] = _clock + IdleDelay(actorSeat);
            }

            return false;
        }
        int routineSeat = actorSeat;
        global::NpcPlan routinePlan = plan;
        bool routineRuns = ShouldRun(actorSeat, actorRoom, plan);
        var routine = new Routine(routineSeat, routinePlan, routineRuns);
        if (!PrepareLeg(routine))
        {
            // 573E20 leaves the pending transition intact when its route is unavailable.
            // Retry that transition on the next update rather than drawing another action.
            routine.Stage = RoutineStage.PendingRoute;
            _actors.SetMotion(actorSeat, false, actionId: plan.Action);
        }
        _routines[actorSeat] = routine;
        busy.Add(actorSeat);
        if (!IsOrdinaryLink(routine) && plan.TargetSeat is { } targetSeat)
        {
            busy.Add(targetSeat);
        }

        return false;
    }

    private void StartGathering(Gathering gathering)
    {
        if (gathering.ActionId == EncounterGroupAction)
        {
            StartEncounterGathering(gathering);

            return;
        }

        _gatherings.Add(gathering);
        if (gathering.Group is { ActionId: >= NativeFirstGroupAction and <= NativeLastGroupAction } proposal && IsManualPlayer(proposal.Initiator))
        {
            BeginPlayerGroupProposal(gathering, proposal);
        }

        if (gathering.Group is { ActionId: NativeFriendIntroductionAction or (int)CampusAction.GatherAround } group)
        {
            if (HasManualPlayer(gathering) && !group.PlayerResponded)
            {
                global::CampusAutonomy.Gathering announcementGathering = gathering;
                int announcementSpeakerSeat = group.Initiator;
                int announcementRow = group.ActionId == NativeFriendIntroductionAction ? FriendIntroductionAnnouncementRow : NpcGatherAnnouncementRow;
                PlayGroupSpeech(
                    announcementGathering,
                    announcementSpeakerSeat,
                    announcementRow,
                    group.SubjectSeat);
            }

            if (!IsNpcGather(gathering))
            {
                _social.BeginSocialGathering(
                    group,
                    Draw);
            }

            gathering.WaitingToGather = group.ActionId == (int)CampusAction.GatherAround;
        }
        var plan = new NpcPlan(gathering.ActionId, null, gathering.DestinationRoom);
        foreach (int participantSeat in gathering.Seats)
        {
            if (IsManualPlayer(participantSeat))
            {
                continue;
            }
            // 59CCE0 assigns the group's action and destination before 575E10
            // selects locomotion. Group travel must use that same gait rule.
            int participantRoom = _actors.TryGetLocation(participantSeat, out var location) ? location.Room : gathering.DestinationRoom;
            int movingParticipantSeat = participantSeat;
            global::NpcPlan participantPlan = plan;
            bool participantRuns = ShouldRun(participantSeat, participantRoom, plan);
            var routine = new Routine(movingParticipantSeat, participantPlan, participantRuns)
            {
                Gathering = gathering
            };
            _routines[participantSeat] = routine;
            if (gathering.WaitingToGather || gathering.WaitingForPlayerGroupProposal)
            {
                WaitAtDestination(routine);
            }
            else
            {
                PrepareGatheringLeg(routine, gathering);
            }
        }
    }

    private void PrepareGatheringLeg(Routine routine, Gathering gathering)
    {
        if (PrepareLeg(routine))
        {
            return;
        }

        if (IsNpcGather(gathering) || IsNpcOuting(gathering))
        {
            routine.Stage = RoutineStage.PendingRoute;
            _actors.SetMotion(routine.Seat, false, actionId: routine.Plan.Action);

            return;
        }
        gathering.Failed = true;
        WaitAtDestination(routine);
    }

    private void CompleteGatherings()
    {
        foreach (var gathering in _gatherings.ToArray())
        {
            if (gathering.ActionId == EncounterGroupAction)
            {
                ContinueEncounterGathering(gathering);
                continue;
            }

            int? activityOutcomeTier = null;
            if (IsNpcOuting(gathering))
            {
                if (!ContinueNpcOuting(gathering))
                {
                    continue;
                }
            }
            else if (IsNpcGather(gathering))
            {
                if (!ContinueNpcGather(gathering))
                {
                    continue;
                }
            }
            else if (gathering.Group is { } group)
            {
                if (_clock < gathering.GroupSpeechUntil)
                {
                    continue;
                }

                if (gathering.WaitingForPlayerGroupProposal && !AdvancePlayerGroupProposal(gathering, group))
                {
                    continue;
                }

                bool playerGroupEnded = IsManualPlayer(group.Initiator) &&
                    group.ActionId is >= NativeFirstGroupAction and <= NativeLastGroupAction && !gathering.PlayerGroupTravelDeadline.HasValue;
                if (!playerGroupEnded && HasManualPlayer(gathering) &&
                    !gathering.PlayerTravelExpired && !Arrived(_class.PlayerSeat))
                {
                    double deadline = gathering.PlayerGroupTravelDeadline ?? group.Deadline;
                    if (group.ActionId is not (>= FirstPassiveGatheringAction and <= LastPassiveGatheringAction) || _clock < deadline)
                    {
                        continue;
                    }

                    gathering.PlayerTravelExpired = true;
                    PlayerGroupTravelExpired?.Invoke();
                }
                if (gathering.WaitingToGather)
                {
                    // 5A5440 assigns the group room through 59CCE0 after the second voice line.
                    if (BeginGroupReply(gathering, group))
                    {
                        continue;
                    }

                    gathering.WaitingToGather = false;
                    foreach (int participant in gathering.Invitees)
                    {
                        if (_routines.TryGetValue(participant, out var invitee))
                        {
                            PrepareGatheringLeg(invitee, gathering);
                        }
                    }
                }
                if (!playerGroupEnded)
                {
                    if (!group.IsComplete(
                        _clock,
                        Arrived,
                        gathering.PlayerGroupTravelDeadline))
                    {
                        continue;
                    }

                    if (WaitForPlayerEffort())
                    {
                        continue;
                    }

                    if (group.ActionId is GroupHaveLunchAction or GroupTakeRestAction && HasManualPlayer(gathering))
                    {
                        // 5A3D70 and 5A6350 wait two seconds before resolving the break.
                        gathering.GroupResultAt ??= _clock + GroupBreakResultDelaySeconds;
                        if (_clock < gathering.GroupResultAt)
                        {
                            continue;
                        }
                    }
                    if (group.ActionId == NativeFriendIntroductionAction && BeginGroupReply(gathering, group))
                    {
                        continue;
                    }

                    if (group.ActionId == NativeFriendIntroductionAction)
                    {
                        _social.CompleteFriendIntroduction(
                            group,
                            Draw);
                    }
                    else if (group.ActionId <= LastPassiveGatheringAction)
                    {
                        activityOutcomeTier = _social.ApplyGroup(
                            group.ActionId,
                            group.Initiator,
                            group.Participants,
                            Draw,
                            gathering.PlayerChoice,
                            contactsApplied: group.PlayerResponded);
                    }
                }
            }
            else if (!gathering.Failed)
            {
                bool npcOnlyHomeStudy = gathering.ActionId is (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.LewdReward && !HasManualPlayer(gathering);
                if (gathering.StudyStationPoses is null && !gathering.Seats.All(
                    Arrived))
                {
                    continue;
                }

                if (npcOnlyHomeStudy && !CompleteNpcHomeStudy(gathering))
                {
                    continue;
                }

                if (WaitForPlayerEffort())
                {
                    continue;
                }

                if (npcOnlyHomeStudy && gathering.ActionId is (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.LewdReward)
                {
                    int partner = gathering.Invitees[0];
                    var homeStudyEncounterRequest = new CampusEncounterRequest(
                        gathering.ActionId,
                        gathering.Initiator,
                        partner,
                        (int)CampusRoom.Station,
                        CampusEncounterRoute.Invitation);
                    var styles = EncounterStyle.Load();
                    _social.SimulateEncounter(
                        homeStudyEncounterRequest,
                        _class.CycleDay,
                        styles,
                        Draw);
                }
                else if ((npcOnlyHomeStudy || gathering.ActionId is not (>= (int)CampusAction.HaveFun and <= (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.LewdReward)) &&
                    !(HasManualPlayer(gathering) && gathering.ActionId is >= (int)CampusAction.SkipClass and <= (int)CampusAction.SkipClassSurpriseEncounter))
                {
                    var social = _social;
                    int completedAction = gathering.ActionId;
                    int initiator = gathering.Initiator;
                    int invitee = gathering.Invitees[0];
                    activityOutcomeTier = social.ApplyPairedActivity(
                        completedAction,
                        initiator,
                        invitee,
                        Draw,
                        gathering.PlayerChoice);
                }
            }
            foreach (int participantSeat in gathering.Seats)
            {
                if (IsManualPlayer(participantSeat))
                {
                    continue;
                }

                var routine = _routines[participantSeat];
                routine.Gathering = null;
                if (routine.Stage == RoutineStage.Gathering)
                {
                    Finish(routine);
                }
                else
                {
                    // 59EB90 clears the completed group's action even for an
                    // actor whose pending route continues after task release.
                    routine.Plan = routine.Plan with
                    {
                        Action = (int)CampusAction.None,
                        TargetSeat = null,
                        AboutSeat = null
                    };
                    routine.MotionActionId = (int)CampusAction.None;
                    global::CampusPopulation population = _actors;
                    int movingParticipantSeat = participantSeat;
                    bool continuesWalking = routine.Stage != RoutineStage.PendingRoute;
                    bool continuesRunning = routine.Running;
                    float scaledAnimationRate = routine.AnimationRate * MovementScaleFor(participantSeat);
                    population.SetMotion(
                        movingParticipantSeat,
                        continuesWalking,
                        continuesRunning,
                        animationRate: scaledAnimationRate);
                }
            }
            _gatherings.Remove(gathering);
            if (HasManualPlayer(gathering))
            {
                if (PlayerActivityFinished is { } finished)
                {
                    int completedAction = gathering.ActionId;
                    int initiator = gathering.Initiator;
                    var invitees = gathering.Invitees;
                    bool activityAccepted = gathering.Group?.ActionId switch
                    {
                        NativeFriendIntroductionAction or (int)CampusAction.GatherAround => gathering.Invitees.Count > 0,
                        EncounterGroupAction => gathering.Group.Encounters.Count > 0,
                        >= NativeFirstGroupAction and <= NativeLastGroupAction when IsManualPlayer(gathering.Initiator) => gathering.PlayerGroupTravelDeadline.HasValue,
                        _ => gathering.Group is not null || !gathering.Failed,
                    };
                    finished(
                        completedAction,
                        initiator,
                        invitees,
                        activityAccepted,
                        activityOutcomeTier);
                }
            }

            if (gathering.Group is { ActionId: EncounterGroupAction, Encounters.Count: > 0 } encounterGroup)
            {
                EncountersReady?.Invoke(encounterGroup.Encounters);
            }

            bool Arrived(int participantSeat)
            {
                return IsManualPlayer(participantSeat)
                ? _playerArrived(gathering.DestinationRoom)
                : _actors.TryGetLocation(participantSeat, out var location) && location.Room == gathering.DestinationRoom &&
                    (participantSeat != gathering.Initiator && !HasManualPlayer(gathering) ||
                        _routines[participantSeat].Stage == RoutineStage.Gathering);
            }

            bool WaitForPlayerEffort()
            {
                if (!HasManualPlayer(gathering) || gathering.PlayerChoice.HasValue ||
                    gathering.ActionId is not (>= (int)CampusAction.StudyTogether and <= (int)CampusAction.Massage or (int)CampusAction.RequestMassage or >= NativeFirstGroupAction and <= NativeLastGroupTrainingAction) || PlayerEffortRequested is null)
                {
                    return false;
                }

                if (!gathering.WaitingForChoice)
                {
                    gathering.WaitingForChoice = true;
                    var requested = PlayerEffortRequested!;
                    int effortAction = gathering.ActionId;
                    int initiator = gathering.Initiator;
                    int invitee = gathering.Invitees[0];
                    requested.Invoke(effortAction, initiator, invitee);
                }

                return true;
            }
        }
    }

    private bool CompleteNpcHomeStudy(Gathering gathering)
    {
        int home = AutomaticMaleHomeRoom + _class.Roster[gathering.Initiator].Gender;
        if (gathering.StudyStationPoses is null)
        {
            // 5AD0F0 visits the initiator's home and waits before returning to MP39.
            gathering.StudyStationPoses = gathering.Seats.Select(
                seat =>
            {
                _actors.TryGetLocation(seat, out var location);
                _actors.Move(seat, home, location.Pose);

                return (seat, location.Pose);
            }).ToArray();
            gathering.StudyUntil = _clock + (HomeStudyMinimumMilliseconds + Draw() % HomeStudyDelayChoices) / CampusMillisecondsPerSecond;

            return false;
        }
        if (_clock < gathering.StudyUntil)
        {
            return false;
        }

        RestoreHomeStudyParticipants(gathering, home);

        return true;
    }

    private void RestoreHomeStudyParticipants(Gathering gathering, int? returnFrom = null)
    {
        if (gathering.StudyStationPoses is not { } station)
        {
            return;
        }

        Transform3D? anchor = returnFrom is { } room && _rooms.TryStationAnchor(room, NpcOutingDepartureVariant, out var arrival) ? arrival : null;
        foreach (var (seat, pose) in station)
        {
            global::CampusPopulation population = _actors;
            int participantSeat = seat;
            global::Godot.Transform3D returnPose = anchor ?? pose;
            population.Move(participantSeat, (int)CampusRoom.Station, returnPose);
        }

        gathering.StudyStationPoses = null;
    }

    private void WaitAtDestination(Routine routine)
    {
        routine.Stage = RoutineStage.Gathering;
        global::CampusPopulation population = _actors;
        int waitingSeat = routine.Seat;
        int waitingAction = routine.Plan.Action;
        int waitingPartnerSeat = routine.Gathering?.Partner(routine.Seat) ?? NoActivitySeat;
        CampusGesture? gesture = null;
        if (routine.Gathering is { ActionId: (int)CampusAction.Massage or (int)CampusAction.RequestMassage } massage)
        {
            bool givesMassage = (routine.Seat == massage.Initiator) != (massage.ActionId == (int)CampusAction.RequestMassage);
            gesture = givesMassage ? CampusGesture.MassageGive : CampusGesture.MassageReceive;
        }
        population.SetMotion(
            waitingSeat,
            false,
            actionId: waitingAction,
            partner: waitingPartnerSeat,
            gesture: gesture);
    }

    private bool PrepareLeg(Routine routine)
    {
        if (IsOrdinaryLink(routine))
        {
            return PrepareOrdinaryLink(routine);
        }

        if (!_actors.TryGetLocation(routine.Seat, out var location))
        {
            return false;
        }

        var plan = routine.Plan;
        int destination = plan.Room;
        bool leaving = !plan.TargetSeat.HasValue && plan.Room is AutomaticMaleHomeRoom or AutomaticFemaleHomeRoom;
        if (leaving)
        {
            destination = (int)CampusRoom.Station;
        }

        Vector3 targetPoint = default;
        if (plan.TargetSeat is { } targetSeat)
        {
            if (!TryTargetLocation(targetSeat, out var targetLocation))
            {
                return false;
            }

            destination = targetLocation.Room;
            targetPoint = targetLocation.Pose.Origin;
        }

        var startPosition = location.Pose.Origin;
        if (location.Room != destination)
        {
            var route = _rooms.GetRoute(location.Room, destination);
            if (route.Count < 2)
            {
                return false;
            }

            routine.NextRoom = route[1];
            var path = _rooms.PathToDoor(
                location.Room,
                startPosition,
                routine.NextRoom);
            routine.ExitFrame = path.ExitFrame;

            return routine.ExitFrame is not null && QueueLeg(routine, RoutineStage.Door, path.Points);
        }

        if (plan.TargetSeat.HasValue)
        {
            float clearance = routine.FollowingPlayer ? FollowPathClearance : ConversationSpacing;
            var points = ApproachPath(
                location.Room,
                startPosition,
                targetPoint,
                clearance);

            return QueueLeg(routine, RoutineStage.Approach, points);
        }

        if (routine.TravelOnly)
        {
            Finish(routine);

            return true;
        }

        if (leaving)
        {
            global::CampusAutonomy.Routine departingRoutine = routine;
            global::System.Collections.Generic.IReadOnlyList<global::Godot.Vector3> stationExitPath = _rooms.PathToStationExit(startPosition, plan.Room, NpcOutingDepartureVariant);

            return QueueLeg(departingRoutine, RoutineStage.Departing, stationExitPath);
        }

        if (routine.Gathering is not null)
        {
            WaitAtDestination(routine);

            return true;
        }
        if (IsPairedActivity(plan.Action) || CampusGroupRules.Supports(plan.Action))
        {
            return false;
        }

        return PrepareLocalLeg(routine, location.Room, startPosition);
    }

    private Vector3[] ApproachPath(
        int room,
        Vector3 startPosition,
        Vector3 targetPosition,
        float clearance)
    {
        var points = _rooms.PathInRoom(room, startPosition, targetPosition).ToArray();
        if (points.Length == 0)
        {
            return points;
        }

        var previousWaypoint = points.Length > 1 ? points[^2] : startPosition;
        var endpoint = points[^1];
        float lastSegmentLength = FlatDistance(previousWaypoint, endpoint);
        if (lastSegmentLength > clearance)
        {
            float retainedFraction = 1 - clearance / lastSegmentLength;
            points[^1] = previousWaypoint.Lerp(endpoint, retainedFraction);
        }
        else
        {
            points[^1] = previousWaypoint;
        }

        return points;
    }

    private bool PrepareLocalLeg(
        Routine routine,
        int room,
        Vector3 startPosition,
        Vector3? inward = null)
    {
        var anchors = _actors.WalkableAnchors(room);
        if (anchors.Count == 0)
        {
            return false;
        }

        int firstAnchorIndex = Draw() % anchors.Count;
        for (int anchorOffset = 0; anchorOffset < anchors.Count; anchorOffset++)
        {
            var goal = anchors[(firstAnchorIndex + anchorOffset) % anchors.Count].Origin;
            if (FlatDistance(startPosition, goal) < MinimumLocalRouteDistance)
            {
                continue;
            }

            global::CampusRoomView roomView = _rooms;
            int pathRoom = room;
            global::Godot.Vector3 pathStart = inward ?? startPosition;
            var path = roomView.PathInRoom(pathRoom, pathStart, goal);
            if (inward is { } entryPoint && path.Count > 0)
            {
                path = new[]
                {
                    entryPoint
                }.Concat(path).ToArray();
            }

            if (QueueLeg(routine, RoutineStage.Local, path))
            {
                return true;
            }
        }

        return false;
    }

    private bool QueueLeg(Routine routine, RoutineStage nextStage, IReadOnlyList<Vector3> points)
    {
        if (points.Count == 0)
        {
            return false;
        }
        // 56E590/56F6C0 start the local movement deadline before 5754F0
        // selects locomotion. Arrival can finish this state before the timeout.
        if (nextStage == RoutineStage.Local || nextStage == RoutineStage.Departing && routine.Plan.Room == (int)CampusRoom.Station &&
            routine.Gathering is { ActionId: >= (int)CampusAction.HaveFun and <= (int)CampusAction.GoToKaraoke or >= FirstGroupOutingAction and <= LastGroupOutingAction })
        {
            routine.LocalDeadline = _clock + LocalRouteMinimumSeconds + Draw() % LocalRouteDelayChoices / CampusMillisecondsPerSecond;
        }
        else
        {
            routine.LocalDeadline = 0;
        }

        routine.AnimationRate = AnimationRate(routine);
        bool groupApproach = InitializeEncounterGroupApproachMotion(routine);
        if (routine.ObservingFight)
        {
            InitializePublicFightObservationMotion(routine);
        }
        else if (UsesPublicContactPursuit(routine))
        {
            InitializePublicContactPursuit(routine);
        }
        else if (!groupApproach && nextStage == RoutineStage.Approach && routine.Stage != RoutineStage.Approach && !routine.FollowingPlayer)
        {
            // 56FF40 initializes both state4 timers AFTER5754F0 locomotion setup.
            // A path refresh inside that state must retain the existing clocks.
            routine.ApproachFollowMilliseconds = ApproachFollowMinimumMilliseconds + Draw() % ApproachFollowDelayChoices;
            routine.ApproachWaitMilliseconds = ApproachWaitMinimumMilliseconds + Draw() % ApproachWaitDelayChoices;
        }

        return Queue(routine, nextStage, points);
    }

    private bool Queue(Routine routine, RoutineStage nextStage, IReadOnlyList<Vector3> points)
    {
        if (points.Count == 0)
        {
            return false;
        }

        routine.Stage = nextStage;
        routine.MotionAdvanced = false;
        foreach (var point in points)
        {
            routine.Points.Enqueue(point);
        }

        _actors.TryGetLocation(routine.Seat, out var location);
        bool moving = points.Any(
            point => FlatDistance(location.Pose.Origin, point) > MovementFacingTolerance);
        SetMovementMotion(routine, moving);

        return true;
    }

    private void SetMovementMotion(Routine routine, bool moving)
    {
        if (!moving && _actors.NativeGesture(routine.Seat) is not null)
        {
            return;
        }

        bool running = moving && routine.Running;
        int partner = routine.Gathering?.Partner(routine.Seat) ?? NoActivitySeat;
        float animationRate = routine.AnimationRate * MovementScaleFor(routine.Seat);
        _actors.SetMotion(
            routine.Seat,
            moving,
            running,
            routine.MotionActionId,
            partner,
            animationRate: animationRate);
    }

    private static bool IsPairedControllerRoutine(Routine routine)
    {
        return routine.Stage == RoutineStage.Acting && routine.Plan.TargetSeat.HasValue &&
            routine.Gathering is null && !routine.FollowingPlayer && !routine.ObservingFight &&
            !IsOrdinaryLink(routine);
    }

    private void UpdatePairedRoutines()
    {
        //Public dialogue and physical pair controllers finish before perception.
        //The snapshot also leaves a newly started pair until the next frame.
        var routines = _routines.Values.ToArray();
        foreach (var routine in routines)
        {
            if (IsPairedControllerRoutine(routine) && !IsManualRoutineHeld(routine))
            {
                UpdateRoutine(routine, 0);
            }
        }
    }

    private void UpdateRoutine(Routine routine, float delta)
    {
        // An earlier shuffled handler can replace a conversation in this frame's snapshot.
        if (_routines.GetValueOrDefault(routine.Seat) != routine)
        {
            return;
        }

        if (!IsRoomReactionCurrent(routine))
        {
            Finish(routine);

            return;
        }

        if (UpdateOrdinaryLink(routine))
        {
            return;
        }

        if (UpdateNpcEncounter(routine))
        {
            return;
        }

        if (UpdatePublicContactPursuit(routine))
        {
            return;
        }

        if (UpdatePublicSlap(routine))
        {
            return;
        }

        if (UpdatePublicConversationReaction(routine))
        {
            return;
        }

        if (UpdatePublicFight(routine))
        {
            return;
        }

        if (UpdatePublicFightObservation(routine))
        {
            return;
        }

        if (UpdatePublicAffection(routine))
        {
            return;
        }

        if (routine.Stage == RoutineStage.PendingRoute)
        {
            if (routine.Plan.TargetSeat is { } targetSeat && !TryTargetLocation(targetSeat, out _))
            {
                EndMovement(routine);
            }
            else
            {
                PrepareLeg(routine);
            }

            return;
        }
        if (routine.Stage is RoutineStage.Gathering or RoutineStage.PlayerPrompt)
        {
            return;
        }

        if (routine.FollowingPlayer && UpdateFollower(routine))
        {
            return;
        }

        if (routine.Stage == RoutineStage.Acting)
        {
            if (_clock >= routine.Until)
            {
                if (routine.Speech.Count > 0)
                {
                    PlayNextLine(routine);

                    return;
                }
                bool continuing = routine.Accepted && StartPairedActivity(routine);
                if (routine.Accepted && routine.Plan.Action is (int)CampusAction.LewdPromise or (int)CampusAction.LewdReward && routine.Plan.TargetSeat is { } promisePartner)
                {
                    _social.CompleteNpcPromiseConversation(
                        routine.Plan.Action,
                        routine.Seat,
                        promisePartner,
                        _class.CycleDay,
                        _period);
                }
                if (continuing)
                {
                    return;
                }

                if (FinishNpcEncounterConversation(routine))
                {
                    return;
                }

                if (CompletePublicReaction(routine))
                {
                    return;
                }

                if (routine.Plan.Action is >= SoloIntelligenceTrainingAction and <= SoloClubTrainingAction)
                {
                    _social.CompleteTraining(
                        routine.Seat,
                        routine.Plan.Action,
                        Draw);
                }

                Finish(routine);
            }

            return;
        }
        if (!_actors.TryGetLocation(routine.Seat, out var location))
        {
            EndMovement(routine);

            return;
        }
        // 559330 checks contact with the moving target on every update.
        // A queued approach endpoint can already be behind the other actor.
        if (routine.Stage == RoutineStage.Approach && !routine.FollowingPlayer && !routine.ObservingFight && routine.Plan.TargetSeat is { } approached &&
            TryTargetLocation(approached, out var currentTarget) && HasReachedContactTarget(routine, location, currentTarget))
        {
            routine.Points.Clear();
            if (!BeginContactOrActivity(routine))
            {
                EndMovement(routine);
            }

            return;
        }
        if (!routine.MotionAdvanced)
        {
            AdvanceMotion(routine, delta);
        }

        routine.MotionAdvanced = false;
        bool localTimedOut = routine.Stage is RoutineStage.Local or RoutineStage.Departing && routine.LocalDeadline > 0 &&
            _clock >= routine.LocalDeadline;
        if (routine.MotionPending && !localTimedOut)
        {
            return;
        }

        if (localTimedOut)
        {
            routine.Points.Clear();
        }

        switch (routine.Stage)
        {
            case RoutineStage.Departing:
                CompleteDeparture(routine, location.Pose);

                return;
            case RoutineStage.Door:
                if (ContinueDoorMovement(routine, location))
                {
                    return;
                }

                break;
            case RoutineStage.RoomEntry:
                if (PrepareLeg(routine))
                {
                    return;
                }

                break;
            case RoutineStage.Approach:
                if (ContinueApproachMovement(routine))
                {
                    return;
                }

                goto case RoutineStage.Local;
            case RoutineStage.Local:
                if (!routine.TravelOnly && BeginActivity(routine))
                {
                    return;
                }

                break;
            case RoutineStage.Acting:
            case RoutineStage.Gathering:
            case RoutineStage.PlayerPrompt:
            case RoutineStage.Following:
            case RoutineStage.PendingRoute:
            case RoutineStage.ContactWaiting:
            case RoutineStage.LinkedFacing:
                break;
        }
        EndMovement(routine);
    }

    private void CompleteDeparture(Routine routine, Transform3D pose)
    {
        _actors.Move(routine.Seat, routine.Plan.Room, pose);
        if (routine.Gathering is not null)
        {
            WaitAtDestination(routine);
        }
        else
        {
            Finish(routine);
        }
    }

    private bool ContinueDoorMovement(Routine routine, CampusActorLocation location)
    {
        // 59D010 binds the invited NPC to the leader's movement controller.
        if (routine.Gathering is { Group: null } pair && routine.Seat != pair.Initiator &&
            _actors.TryGetLocation(pair.Initiator, out var leader) && leader.Room == location.Room)
        {
            _actors.SetMotion(
                routine.Seat,
                false,
                actionId: routine.Plan.Action,
                partner: pair.Initiator);

            return true;
        }
        if (_rooms.Crossing(location.Room, routine.NextRoom, routine.ExitFrame!) is { } crossing)
        {
            var spawn = crossing.Spawn;
            var inward = crossing.Inward;
            _actors.Move(routine.Seat, routine.NextRoom, spawn);
            if (routine.NextRoom == routine.Plan.Room)
            {
                routine.PublicReactionEscape = false;
            }
            // 574B80 requests local1 immediately at the final room.
            // Include the authored doorway entry in that same local
            // route rather than delaying its timer behind another state.
            if (routine.NextRoom == routine.Plan.Room && routine.Plan.TargetSeat is null &&
                !routine.TravelOnly && routine.Gathering is null &&
                routine.Plan.Action is (int)CampusAction.None or PrepareForPeriodAction or >= SoloIntelligenceTrainingAction and <= SoloClubTrainingAction)
            {
                if (PrepareLocalLeg(
                    routine,
                    routine.NextRoom,
                    spawn.Origin,
                    inward))
                {
                    return true;
                }

                routine.Stage = RoutineStage.PendingRoute;
                _actors.SetMotion(routine.Seat, false, actionId: routine.Plan.Action);

                return true;
            }
            if (inward is { } point)
            {
                Vector3[] entryPath = [point];
                if (QueueLeg(routine, RoutineStage.RoomEntry, entryPath))
                {
                    return true;
                }
            }

            if (PrepareLeg(routine))
            {
                //574B80 returns to572A40 in the same task pass, after perception
                //was sampled without the arriving actor in the destination room.
                if (routine.Stage == RoutineStage.Approach && UsesPublicContactPursuit(routine) &&
                    routine.Plan.TargetSeat is { } targetSeat && _actors.TryGetLocation(routine.Seat, out var entered) &&
                    TryTargetLocation(targetSeat, out var recipient) && HasReachedContactTarget(routine, entered, recipient))
                {
                    return BeginContactOrActivity(routine);
                }

                return true;
            }
        }

        return false;
    }

    private bool ContinueApproachMovement(Routine routine)
    {
        if (routine.ObservingFight)
        {
            routine.Points.Clear();
            global::CampusPopulation population = _actors;
            int observerSeat = routine.Seat;
            int observedPartnerSeat = routine.Plan.TargetSeat ?? NoActivitySeat;
            population.SetMotion(observerSeat, false, partner: observedPartnerSeat);

            return true;
        }
        if (routine.FollowingPlayer)
        {
            routine.Stage = RoutineStage.Following;

            return true;
        }
        if (UsesPublicContactPursuit(routine))
        {
            if (!BeginContactOrActivity(routine))
            {
                EndMovement(routine);
            }

            return true;
        }

        return false;
    }

    private void AdvanceMotion(Routine routine, float delta)
    {
        if (routine.FollowingPlayer)
        {
            AdvanceFollowerMotion(routine);

            return;
        }
        if (AdvanceOrdinaryLinkMotion(routine, delta))
        {
            return;
        }

        if (routine.Stage is not (RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Approach or RoutineStage.Local or RoutineStage.Departing) ||
            !_actors.TryGetLocation(routine.Seat, out var location))
        {
            return;
        }
        // 559330 tests live target contact inside controller advancement.
        // Stop geometry now; dialogue/effects still belong to the shuffled handler.
        routine.ContactTarget = null;
        float contactBudget = float.PositiveInfinity;
        if (routine.Stage == RoutineStage.Approach && routine.Plan.TargetSeat is { } targetSeat &&
            TryTargetLocation(targetSeat, out var partner) && partner.Room == location.Room)
        {
            float distance = FlatDistance(location.Pose.Origin, partner.Pose.Origin);
            contactBudget = distance <= ConversationSpacing + PublicReactionSpacingTolerance ? 0 : distance - ConversationSpacing;
            if (contactBudget <= 0)
            {
                routine.ContactTarget = targetSeat;
            }
            else if (UsesPublicContactPursuit(routine))
            {
                var points = ApproachPath(
                    location.Room,
                    location.Pose.Origin,
                    partner.Pose.Origin,
                    ConversationSpacing);
                routine.Points.Clear();
                foreach (var point in points)
                {
                    routine.Points.Enqueue(point);
                }
            }
        }
        if (contactBudget <= 0)
        {
            routine.MotionPending = false;
            routine.MotionAdvanced = true;

            return;
        }
        var member = _class.Roster[routine.Seat];
        float speed = CampusMotion.MovementSpeed(member, routine.Running, routine.AnimationRate);
        float movementDistance = Math.Min(delta * speed, contactBudget);
        routine.MotionPending = Move(
            routine,
            location.Room,
            location.Pose,
            movementDistance);
        _actors.TryGetLocation(routine.Seat, out var moved);
        if (routine.Stage == RoutineStage.Approach && routine.Plan.TargetSeat is { } reached &&
            TryTargetLocation(reached, out var recipient) && HasReachedContactTarget(routine, moved, recipient))
        {
            routine.ContactTarget = reached;
            routine.MotionPending = false;
        }
        if (routine.MotionPending)
        {
            bool moving = movementDistance > 0;
            SetMovementMotion(routine, moving);
        }
        routine.MotionAdvanced = true;
    }

    private void EndMovement(Routine routine)
    {
        if (routine.Gathering is { } gathering)
        {
            gathering.Failed = true;
            WaitAtDestination(routine);
        }
        else
        {
            Finish(routine);
        }
    }

    private bool Move(
        Routine routine,
        int room,
        Transform3D pose,
        float budget)
    {
        _rooms.UpdatePath(room, pose.Origin, routine.Points);
        while (routine.Points.TryPeek(out var point))
        {
            float segmentLength = FlatDistance(pose.Origin, point);
            if (segmentLength > MovementFacingTolerance)
            {
                pose = Face(pose, point);
            }

            if (budget < segmentLength)
            {
                float progress = budget / segmentLength;
                var position = pose.Origin.Lerp(point, progress);
                if (_rooms.TryFloorHeight(room, position, out float height))
                {
                    position.Y = height;
                }

                var actors = _actors;
                var nextPose = new Transform3D(pose.Basis, position);
                actors.Move(routine.Seat, room, nextPose);

                return true;
            }
            pose.Origin = point;
            budget -= segmentLength;
            routine.Points.Dequeue();
        }
        _actors.Move(routine.Seat, room, pose);

        return false;
    }

    private bool BeginActivity(Routine routine)
    {
        if (!IsRoomReactionCurrent(routine))
        {
            return false;
        }

        if (IsEncounterGroupApproach(routine))
        {
            return BeginEncounterGroupPairContact(routine);
        }

        switch (routine.Plan.Action)
        {
            case NeverMindConversationAction:
                return BeginPublicNeverMindConversation(routine);
            case (int)CampusAction.Fight:
                return BeginPublicFight(routine);
            case >= (int)CampusAction.RecruitToClub and <= (int)CampusAction.BreakUp:
                return BeginPublicRomance(routine);
            case >= (int)CampusAction.Caress and <= (int)CampusAction.Kiss:
            case (int)CampusAction.RequestKiss:
            case (int)CampusAction.RequestHug:
                return BeginPublicAffection(routine);
            case GoodMorningKissAction:
            case GoodbyeKissAction:
            case UnpromptedKissAction:
            case StopFollowingAction:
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
            case StopEncounterAction:
            case (int)CampusAction.JoinThreeCharacterEncounter:
                return BeginEncounterInterruption(routine);
            default:
                return BeginOrdinaryActivity(routine);
        }
    }

    private bool BeginOrdinaryActivity(Routine routine)
    {
        var plan = routine.Plan;
        if (!_actors.TryGetLocation(routine.Seat, out var actor))
        {
            return false;
        }

        if (!plan.TargetSeat.HasValue && routine.Gathering is null)
        {
            if (plan.Action == PrepareForPeriodAction)
            {
                _actors.PrepareForPeriod(routine.Seat, actor.Room);
            }
            // 56E980 resolves solo training when local movement completes (or
            // times out), then requests idle0. There is no extra room dwell.
            bool inMatchingTrainingRoom = plan.Action switch
            {
                SoloIntelligenceTrainingAction => actor.Room == (int)CampusRoom.Library,
                SoloStrengthTrainingAction => actor.Room == (int)CampusRoom.AthleticField,
                SoloClubTrainingAction => actor.Room == CampusSchedule.ClubRoomId(routine.Seat, _class),
                _ => false,
            };
            if (inMatchingTrainingRoom)
            {
                _social.CompleteTraining(
                    routine.Seat,
                    plan.Action,
                    Draw);
            }

            Finish(routine);

            return true;
        }
        if (plan.TargetSeat is { } targetSeat)
        {
            if (HasConversationPartner(routine.Seat) || HasConversationPartner(targetSeat))
            {
                return false;
            }

            if (!TryTargetLocation(targetSeat, out var partner))
            {
                return false;
            }
            // 559330 recomputes distance against the target's current pose before the transition.
            if (!HasReachedContactTarget(routine, actor, partner))
            {
                return PrepareLeg(routine);
            }

            if (plan.Action is TogetherForeverAction or MurderAction)
            {
                return BeginSpecialAttack(routine, targetSeat);
            }
            if (plan.Action == PregnancyRevealAction)
            {
                return BeginPregnancyReveal(routine, targetSeat);
            }

            if (IsManualPlayer(targetSeat))
            {
                if (PlayerPrompt?.Invoke(routine.Seat, plan) != true)
                {
                    return false;
                }

                routine.Stage = RoutineStage.PlayerPrompt;
                _actors.SetMotion(
                    routine.Seat,
                    false,
                    actionId: plan.Action,
                    partner: targetSeat);

                return true;
            }
            if (!TryDetachContactTarget(targetSeat))
            {
                return false;
            }
            if (plan.Action is >= (int)CampusAction.Encourage and <= (int)CampusAction.StudyAtHome || CampusSocialState.IsEncounterConversation(plan.Action))
            {
                _social.CompletePublicMeetingContact(
                    routine.Seat,
                    targetSeat,
                    actor.Room,
                    Draw);
            }
            CampusSocialOutcome? outcome;
            if (CampusSocialState.IsEncounterConversation(plan.Action) || CampusSocialState.IsRequestConversation(plan.Action))
            {
                global::CampusSocialState socialState = _social;
                int conversationAction = plan.Action;
                int initiatorSeat = routine.Seat;
                int recipientSeat = targetSeat;
                global::System.Func<int> drawRandom = Draw;
                global::System.Action<global::CampusSocialOutcome> queueConversationSpeech = QueueSpeech;
                int? conversationRoom = actor.Room;
                int cycleDay = _class.CycleDay;
                int roomOccupantCount = RoomOccupants(actor.Room);
                outcome = socialState.ResolveConflict(
                    conversationAction,
                    initiatorSeat,
                    recipientSeat,
                    subject: plan.AboutSeat,
                    draw: drawRandom,
                    beforeEffects: queueConversationSpeech,
                    conversationRoom: conversationRoom,
                    cycleDay: cycleDay,
                    roomOccupants: roomOccupantCount,
                    details: _class,
                    period: _period);
                if (CampusSocialState.IsEncounterConversation(plan.Action))
                {
                    routine.EncounterOutcome = outcome;
                }
            }
            else if (plan.Action == (int)CampusAction.Confess)
            {
                outcome = _social.ResolveRomance(
                    (int)CampusAction.Confess,
                    routine.Seat,
                    targetSeat,
                    _class,
                    actor.Room,
                    draw: Draw,
                    beforeEffects: QueueSpeech);
            }
            else
            {
                outcome = plan.AboutSeat is { } about
                    ? _social.ResolveAbout(
                        plan.Action,
                        routine.Seat,
                        targetSeat,
                        about,
                        Draw,
                        QueueSpeech)
                    : _social.ResolveNpcConversation(
                        plan.Action,
                        routine.Seat,
                        targetSeat,
                        _class,
                        _period,
                        Draw,
                        QueueSpeech);
            }

            if (outcome is null)
            {
                return false;
            }

            routine.Accepted = outcome.Response == (int)CampusResponse.Accepted;
            routine.RefusalGesture = outcome.Response == (int)CampusResponse.Refused && CampusMotion.HasRefusal(plan.Action);
            global::CampusPopulation initiatorPopulation = _actors;
            int initiatorFacingSeat = routine.Seat;
            int initiatorRoom = actor.Room;
            global::Godot.Transform3D initiatorFacingPose = Face(actor.Pose, partner.Pose.Origin);
            initiatorPopulation.Move(initiatorFacingSeat, initiatorRoom, initiatorFacingPose);
            global::CampusPopulation recipientPopulation = _actors;
            int recipientFacingSeat = targetSeat;
            int recipientRoom = partner.Room;
            global::Godot.Transform3D recipientFacingPose = Face(partner.Pose, actor.Pose.Origin);
            recipientPopulation.Move(recipientFacingSeat, recipientRoom, recipientFacingPose);
            _actors.SetMotion(
                targetSeat,
                false,
                actionId: plan.Action,
                partner: routine.Seat);
        }
        routine.Stage = RoutineStage.Acting;
        global::CampusPopulation population = _actors;
        int actingSeat = routine.Seat;
        int actingAction = plan.Action;
        int actingPartnerSeat = plan.TargetSeat ?? NoActivitySeat;
        population.SetMotion(
            actingSeat,
            false,
            actionId: actingAction,
            partner: actingPartnerSeat);
        if (plan.TargetSeat.HasValue)
        {
            PlayNextLine(routine);
        }

        return true;

        void QueueSpeech(CampusSocialOutcome outcome)
        {
            foreach (var line in _lowTalk.Select(outcome, _class, _social))
            {
                routine.Speech.Enqueue(line);
            }
        }
    }

    private bool StartPairedActivity(Routine routine)
    {
        var plan = routine.Plan;
        if (!IsPairedActivity(plan.Action) || plan.TargetSeat is not { } partnerSeat ||
            !_actors.TryGetLocation(routine.Seat, out var actor))
        {
            return false;
        }

        // NPC-only WithNonChat actions use 59CCE0 for the destination and 5ACF80 for arrival.
        int destination = PairDestination(plan.Action, routine.Seat, actor.Room);
        int[] invitees = [partnerSeat];
        var gathering = new Gathering(
            plan.Action,
            routine.Seat,
            destination,
            invitees,
            null);
        StartGathering(gathering);

        return true;
    }

    private static bool IsPairedActivity(int action)
    {
        return action is >= (int)CampusAction.ChatDailyLife and <= (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.RequestMassage or >= (int)CampusAction.SkipClass and <= (int)CampusAction.SkipClassSurpriseEncounter or (int)CampusAction.LewdReward;
    }

    private bool TryTargetLocation(int targetSeat, out CampusActorLocation location)
    {
        if (!IsManualPlayer(targetSeat))
        {
            return _actors.TryGetLocation(targetSeat, out location);
        }

        location = _playerLocation();

        return true;
    }

    private void PlayNextLine(Routine routine)
    {
        bool phaseCompleted = routine.Speech.Count == 0;
        bool playing = false;
        while (routine.Speech.TryPeek(out var line))
        {
            var voiceLine = line;
            int variant = routine.VoiceVariant++;
            if (voiceLine.Load(variant) is { } stream && stream.GetLength() > 0)
            {
                routine.Until = _clock + stream.GetLength();
                if (_actors.TryGetLocation(line.SpeakerSeat, out var speaker))
                {
                    SpeechStarted?.Invoke(line.SpeakerSeat, speaker.Room, stream);
                }

                playing = true;
                break;
            }
            routine.Speech.Dequeue();
            routine.VoiceVariant = 0;
            phaseCompleted = true;
        }
        if (phaseCompleted && routine.RefusalGesture)
        {
            //43EBE0 advances the next voice phase before43EC40 consumes the selector.
            routine.RefusalGesture = false;
            BeginPublicAffectionGesture(routine, (int)CampusResponse.Refused);
        }
        if (!playing)
        {
            routine.Until = _clock + ConversationEndDelay;
        }
    }

    private void Finish(Routine routine)
    {
        FinishRoutine(routine, ordinaryManualClose: false);
    }

    private void FinishRoutine(Routine routine, bool ordinaryManualClose)
    {
        if (_routines.GetValueOrDefault(routine.Seat) != routine)
        {
            return;
        }

        CancelEncounterGroupApproach(routine);
        ClearIdleGreetingPose(routine.Seat);
        CancelNpcEncounter(routine);
        ForgetPublicAffection(routine);
        _publicFightObservations.Remove(routine);
        if (TryCancelManualIntervention(routine))
        {
            return;
        }

        if (TryCancelPublicContact(routine))
        {
            return;
        }

        if (TryCancelPublicFight(routine))
        {
            return;
        }

        if (TryCancelPublicConversationReaction(routine))
        {
            return;
        }

        if (routine.Plan.Action != (int)CampusAction.ContestEncounter)
        {
            _encounterRoleFlags.Remove(routine.Seat);
        }

        _encounterReactionActors.Remove(routine.Seat);
        if (routine.Plan.Action != (int)CampusAction.ContestEncounter && routine.Plan.TargetSeat is { } formerPartner && !routine.ObservingFight && !IsOrdinaryLink(routine))
        {
            _encounterRoleFlags.Remove(formerPartner);
        }

        bool suppressIdleTurn = ordinaryManualClose || routine.FollowingPlayer || routine.Plan.TargetSeat.HasValue &&
            routine.Stage is RoutineStage.Acting or RoutineStage.PlayerPrompt;
        RestoreNpcTouch(routine);
        _routines.Remove(routine.Seat);
        _actors.SetMotion(routine.Seat, false);
        _ready[routine.Seat] = _clock + IdleDelay(routine.Seat, suppressTurn: suppressIdleTurn);
        if (!routine.FollowingPlayer && !routine.ObservingFight &&
            routine.Stage is RoutineStage.Acting or RoutineStage.PlayerPrompt && routine.Plan.TargetSeat is { } partnerSeat)
        {
            if (!IsManualPlayer(partnerSeat))
            {
                _actors.SetMotion(partnerSeat, false);
                _ready[partnerSeat] = _clock + IdleDelay(partnerSeat, suppressTurn: suppressIdleTurn);
            }
        }
    }

    private bool ShouldRun(int actorSeat, int currentRoom, NpcPlan plan)
    {
        int action = plan.Action;
        if (plan.Room is AutomaticMaleHomeRoom or AutomaticFemaleHomeRoom && !plan.TargetSeat.HasValue)
        {
            return currentRoom != (int)CampusRoom.Station;
        }

        if (action == (int)CampusAction.InviteToEncounter)
        {
            return _rooms.GetRoute(currentRoom, plan.Room).Count > NearbyInviteRouteRoomCount;
        }

        if (action is TogetherForeverAction or MurderAction)
        {
            return false;
        }

        if (action >= 0)
        {
            return true;
        }

        if (actorSeat == ClassSaves.TeacherSeat)
        {
            return false;
        }

        int teacherRunThresholdOffset = _actors.TryGetLocation(ClassSaves.TeacherSeat, out var teacher) && teacher.Room == currentRoom ? TeacherWanderRunThresholdOffset : 0;
        int roll = Draw() % WanderRunRollChoices;

        // AA2Play 0x575e10 mood and teacher adjustment for action -1.
        return _social.MoodAxis(actorSeat) switch
        {
            RunningEnergeticMood or RunningArousedMood => roll < EnergeticOrArousedRunThreshold - teacherRunThresholdOffset,
            RunningEmbarrassedMood => roll < EmbarrassedRunThreshold - teacherRunThresholdOffset,
            RunningJealousMood => roll < JealousRunThreshold - teacherRunThresholdOffset,
            RunningAngryMood => roll < AngryRunThreshold - teacherRunThresholdOffset,
            RunningSeriousMood or RunningNormalMood => roll > SeriousOrNormalRunThreshold - teacherRunThresholdOffset,
            RunningSadMood or RunningRelaxedMood => false,
            _ => false,
        };
    }

    private float AnimationRate(Routine routine)
    {
        // 56C6A0's PC-identity branch precedes all NPC action/mood/teacher
        // logic, including while auto-PC uses the shared planner.
        if (routine.Seat == _class.PlayerSeat)
        {
            var member = _class.Roster[routine.Seat];

            return CampusMotion.PlayerAnimationRate(member);
        }
        // 56C6A0 supplies the same scalar to locomotion and 5589D0 animation advancement.
        float teacher = routine.Seat == ClassSaves.TeacherSeat ? TeacherAnimationScale : 1;
        float trait = _social.HasTrait(routine.Seat, RainbowAnimationTrait) ? RainbowAnimationScale : 1;
        int? selectedPartner = routine.Plan.Action == StalkFromAfarAction ? routine.OrdinaryLink?.ControllerTarget : routine.Plan.TargetSeat;
        float bonus = selectedPartner is { } partner &&
            (_social.RelationshipLevel(routine.Seat, partner, LocomotionLoveAxis) == LocomotionStrongRelationshipLevel ||
             _social.RelationshipLevel(routine.Seat, partner, LocomotionLikeAxis) == LocomotionStrongRelationshipLevel) ? RelationshipAnimationBonus : 0;
        if (routine.Plan.Action is TogetherForeverAction or MurderAction)
        {
            return (bonus + SpecialAttackAnimationRate) * teacher;
        }

        if (routine.Plan.Action == (int)CampusAction.InviteToEncounter && _actors.TryGetLocation(routine.Seat, out var location))
        {
            int routeRoomCount = _rooms.GetRoute(location.Room, routine.Plan.Room).Count;

            float rate = routeRoomCount switch
            {
                > NearbyInviteRouteRoomCount => DistantInviteAnimationRate,
                NearbyInviteRouteRoomCount => NearbyInviteAnimationRate,
                1 => SingleRoomInviteAnimationRate,
                _ => 1,
            };

            return (bonus + rate) * teacher * trait;
        }
        if (routine.Plan.Action != (int)CampusAction.None)
        {
            return (bonus + 1) * teacher * trait;
        }

        if (routine.ObservingFight || routine.PublicReactionEscape || _encounterReactionActors.Contains(routine.Seat))
        {
            return (bonus + ObservationAnimationRate) * teacher * trait;
        }

        _ = Draw(); // 56C8CE consumes a draw even though its result is overwritten.
        int wanderMoodAxis = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? RunningArousedMood : _social.MoodAxis(routine.Seat);
        float[] moodSpeed = [EnergeticWanderAnimationRate, EmbarrassedWanderAnimationRate, JealousWanderAnimationRate, AngryWanderAnimationRate, SadWanderAnimationRate, RelaxedWanderAnimationRate, 1, SeriousWanderAnimationRate, NormalWanderAnimationRate];

        return (bonus + ((uint)wanderMoodAxis < moodSpeed.Length ? moodSpeed[wanderMoodAxis] : 1)) * teacher * trait;
    }

    private float MovementScaleFor(int actorSeat)
    {
        return actorSeat == _class.PlayerSeat ? 1 : _movementScale;
    }

    private static float FlatDistance(Vector3 from, Vector3 to)
    {
        float deltaX = to.X - from.X;
        float deltaZ = to.Z - from.Z;
        var horizontalOffset = new Vector2(deltaX, deltaZ);

        return horizontalOffset.Length();
    }

    private static Transform3D Face(Transform3D pose, Vector3 targetPosition)
    {
        var targetOffset = targetPosition - pose.Origin;

        if (targetOffset.X != 0 || targetOffset.Z != 0)
        {
            var axis = Vector3.Up;
            float angle = Mathf.Atan2(targetOffset.X, targetOffset.Z);
            var facing = new Basis(axis, angle);
            var origin = pose.Origin;

            return new Transform3D(facing, origin);
        }

        return pose;
    }

    private int Draw()
    {
        if (_sharedDraw is not null)
        {
            return _sharedDraw();
        }

        return CampusRandom.Draw();
    }
}
