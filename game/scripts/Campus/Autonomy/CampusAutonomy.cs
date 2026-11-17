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
    private const int NativeGroupBreak56 = 56;
    private const int NativeGroupBreak57 = 57;
    private const int NativeFriendIntroductionAction = 61;
    private const int FriendIntroductionAnnouncementRow = 47;
    private const double GroupBreakResultDelaySeconds = 2;
    private const int NativePreparePeriodAction105 = 105;
    private const int NativeTrainingAction108 = 108;
    private const int NativeTrainingAction109 = 109;
    private const int NativeTrainingAction110 = 110;
    private const int NativeSpecialAttackAction81 = 81;
    private const int NativeSpecialAttackAction82 = 82;
    private const float MinimumLocalRouteDistance = 25;
    private const float MovementFacingTolerance = .001f;
    private const int NearbyInviteRouteRooms = 2;
    private const int WanderRunRollChoices = 100;
    private const int TeacherWanderRunPenalty = 30;
    private const int NativeRunningMood0 = 0;
    private const int NativeRunningMood1 = 1;
    private const int NativeRunningMood2 = 2;
    private const int NativeRunningMood3 = 3;
    private const int NativeRunningMood4 = 4;
    private const int NativeRunningMood5 = 5;
    private const int NativeRunningMood6 = 6;
    private const int NativeRunningMood7 = 7;
    private const int NativeRunningMood8 = 8;
    private const int NativeMood0And6RunThreshold = 60;
    private const int NativeMood1RunThreshold = 20;
    private const int NativeMood2RunThreshold = 40;
    private const int NativeMood3RunThreshold = 80;
    private const int NativeMood7And8RunThreshold = 40;
    private const float TeacherAnimationScale = 1.5f;
    private const int FastAnimationTrait38 = 38;
    private const float Trait38AnimationScale = 3;
    private const int LocomotionLoveAxis = 0;
    private const int LocomotionLikeAxis = 1;
    private const int LocomotionStrongRelationshipLevel = 0;
    private const float RelationshipAnimationBonus = .2f;
    private const float SpecialAttackAnimationRate = .7f;
    private const float DistantInviteAnimationRate = 1.8f;
    private const float NearbyInviteAnimationRate = 1.3f;
    private const float SingleRoomInviteAnimationRate = 1.4f;
    private const float ObservationAnimationRate = 1.5f;
    private const float Mood0WanderAnimationRate = 1.3f;
    private const float Mood1WanderAnimationRate = .7f;
    private const float Mood2WanderAnimationRate = 1.2f;
    private const float Mood3WanderAnimationRate = 1.5f;
    private const float Mood4WanderAnimationRate = .6f;
    private const float Mood5WanderAnimationRate = .8f;
    private const float Mood7WanderAnimationRate = 1.1f;
    private const float Mood8WanderAnimationRate = .9f;

    private enum Stage
    {
        Door = 0,
        Entry = 1,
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
        int Action,
        int Initiator,
        int Room,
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

        internal int Partner(int seat)
        {
            return Group is not null ? NoActivitySeat :
            seat == Initiator ? Invitees[0] : Initiator;
        }

        internal bool Includes(int seat)
        {
            return seat == Initiator || Invitees.Contains(seat);
        }
    }

    private sealed class Routine(int seat, NpcPlan plan, bool running)
    {
        internal readonly int Seat = seat;
        internal NpcPlan Plan = plan;
        internal bool Running = running;
        internal OrdinaryLinkState? OrdinaryLink;
        internal float AnimationRate = 1;
        internal bool MotionAdvanced;
        internal bool MotionPending;
        internal int? ContactTarget;
        internal readonly Queue<Vector3> Points = [];
        internal int MotionAction = plan.Action;
        internal Stage Stage;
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
        internal (int Room, Transform3D Initiator, Transform3D Recipient)? TouchPoses;
        internal bool RefusalGesture;
        internal bool TravelOnly;
        internal bool AutomaticPartingDeparture;
        internal bool FollowingPlayer;
        internal int FollowRoom = NoRoutineRoom;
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
        return !ReadAiActivity(partner).Flag32 && !IsPublicSlapRecovering(partner) && ContactForSeat(partner) is null && !IsPublicContactIdlePending(partner) &&
        !_gatherings.Any(
            gathering => gathering.Includes(partner) || gathering.Includes(_class.PlayerSeat));
    }

    private Routine? ActiveConversation(int seat)
    {
        return _routines.Values.FirstOrDefault(
            routine =>
        routine.Stage == Stage.Acting && routine.Plan.TargetSeat is { } partner &&
        (routine.Seat == seat || partner == seat ||
            routine.Plan.Action is >= FirstNativeInterruptionAction and <= LastNativeInterruptionAction && routine.Plan.AboutSeat == seat));
    }

    internal bool HasConversationPartner(int seat)
    {
        return ActiveConversation(seat) is not null;
    }

    internal bool CanStartPlayerConversation(int seat)
    {
        return CanStartPlayerActivity(seat) && !HasConversationPartner(seat);
    }

    internal bool IsChangingRooms(int seat)
    {
        return _routines.TryGetValue(seat, out var routine) &&
            routine.Stage is Stage.Door or Stage.Entry;
    }

    internal int? InterruptiblePartner(int seat, int room)
    {
        if (ActiveConversation(seat) is not { } routine || !CanStartPlayerActivity(seat) ||
            CampusSocialState.IsEncounterConversation(routine.Plan.Action) && !_npcEncounters.ContainsKey(routine))
        {
            return null;
        }

        int partner = routine.Seat == seat ? routine.Plan.TargetSeat!.Value : routine.Seat;

        return partner != _class.PlayerSeat && CanStartPlayerActivity(partner) &&
            _actors.TryGetLocation(partner, out var location) && location.Room == room ? partner : null;
    }

    internal void CompleteInterruption(int seat, int partner)
    {
        if (ActiveConversation(seat) is { } routine &&
            (routine.Seat == partner || routine.Plan.TargetSeat == partner))
        {
            Finish(routine);
        }
    }

    internal void ReleasePlayerPrompt(int seat)
    {
        if (_routines.TryGetValue(seat, out var routine) && routine.Stage == Stage.PlayerPrompt)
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

        foreach (int seat in gathering.Seats)
        {
            if (_routines.TryGetValue(seat, out var routine))
            {
                Finish(routine);
            }
        }

        _gatherings.Remove(gathering);
        PlayerActivityFinished?.Invoke(
            gathering.Action,
            gathering.Initiator,
            gathering.Invitees,
            false,
            null);
    }

    // Destinations for the original With and WithNonChat tasks (59CCE0).
    internal int PairDestination(int action, int initiator, int room)
    {
        return action switch
        {
            >= (int)CampusAction.ChatDailyLife and <= (int)CampusAction.ChatLewdTopics => room,
            (int)CampusAction.StudyTogether => (int)CampusRoom.Library,
            (int)CampusAction.DoSports => (int)CampusRoom.AthleticField,
            (int)CampusAction.DoClubActivity => CampusSchedule.ClubRoom(initiator, _class),
            (int)CampusAction.Massage or (int)CampusAction.RequestMassage => room,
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
        foreach (int seat in _actors.Seats)
        {
            _actors.SetMotion(seat, false);
            _ready[seat] = _clock + IdleDelay(seat);
        }
        _social.BeginPeriod();
    }

    internal void Update(
        double delta,
        CampusPeriod period,
        float movementScale,
        int playerRoom)
    {
        bool computedEnabled = CampusSocialRules.AdditionalFlag("pc_auto_mode");
        SyncAutoPlayer(computedEnabled);
        if (_actors.SchoolDay.Period != period)
        {
            _actors.SetPeriod(period);
        }
        InitializeLunchWithdrawal(period);
        // 55BA10 latches classroom entry until the daily reset in 519FD0.
        foreach (int seat in _actors.Seats)
        {
            if (_actors.TryGetLocation(seat, out var location) && location.Room == (int)CampusRoom.Classroom)
            {
                _visitedClassroom.Add(seat);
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
        foreach (int seat in _class.Roster.Keys)
        {
            AdvancePublicContactMotion(seat);
            if (_routines.TryGetValue(seat, out var routine))
            {
                if (!IsManualRoutineHeld(routine))
                {
                    global::CampusAutonomy.Routine computedRoutine = routine;
                    float computedDelta = (float)delta * MovementScaleFor(seat);
                    AdvanceMotion(computedRoutine, computedDelta);
                }
                else if (!_manualInteractionSeats.Contains(seat) && routine.Stage is Stage.Door or Stage.Entry or Stage.Approach or Stage.Local or Stage.Departing)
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
        for (int index = 1; index < order.Length; index++)
        {
            int swap = Draw() % (index + 1);
            (order[index], order[swap]) = (order[swap], order[index]);
        }
        foreach (int seat in order)
        {
            if (_lunchWithdrawn.Contains(seat))
            {
                continue;
            }

            if (UpdatePublicContactSeat(seat))
            {
                continue;
            }

            if (_routines.TryGetValue(seat, out var routine) && !IsManualRoutineHeld(routine) &&
                !IsPairedControllerRoutine(routine))
            {
                UpdateRoutine(routine, 0);
            }
            if (IsManualInteractionReserved(seat))
            {
                continue;
            }

            if (IsManualPlayer(seat))
            {
                continue;
            }
            // A preceding handler can end a pair or cross a doorway. Later
            // actors must see those new reservations and current room IDs.
            var busy = ReservedSeats();
            if (!_actors.TryGetLocation(seat, out var location) || location.Room is >= PublicActivityRoomLimit and <= LastPrivateFollowerRoom)
            {
                continue;
            }
            // An unoccupied wanderer can notice a pair without first finishing
            // its walk (553220 excludes paired state 7, not locomotion).
            bool wandering = _routines.TryGetValue(seat, out var current) && !current.AutomaticPartingDeparture && !current.PublicReactionEscape && current.Plan.Action == (int)CampusAction.None &&
                !current.Plan.TargetSeat.HasValue &&
                current.Stage is Stage.Door or Stage.Entry or Stage.Local or Stage.Acting;
            bool unpairedLink = _routines.TryGetValue(seat, out var observationLink) && OrdinaryLinkCanReact(observationLink);
            if ((!busy.Contains(seat) || wandering || unpairedLink) &&
                (PlanEncounterContinuation(seat, busy) || PlanEncounterObservation(seat, busy)))
            {
                continue;
            }

            if (_routines.TryGetValue(seat, out var planningLink) && planningLink.Plan.Action == NativeOperation107 &&
                planningLink.OrdinaryLink is { } planningState)
            {
                planningState.ControllerTarget = null; //517C80 clears158 before priority/ordinary planning.
            }

            if (TryPlanPublicReaction(seat, delta, busy))
            {
                InitializePendingOrdinaryLink(seat);
                if (_publicReactionPromptOpened)
                {
                    break;
                }

                continue;
            }
            bool linkedOrdinary = _routines.TryGetValue(seat, out var linked) && OrdinaryLinkCanPlan(linked);
            if (UpdateIdleGreetingPose(seat))
            {
                InitializePendingOrdinaryLink(seat);

                continue;
            }
            if (busy.Contains(seat) && !linkedOrdinary || _clock < _ready.GetValueOrDefault(seat))
            {
                InitializePendingOrdinaryLink(seat);
                continue;
            }
            var subjects = new List<NpcCandidate>();
            foreach (int candidate in _actors.Seats)
            {
                if (!IsManualPlayer(candidate) && _actors.TryGetLocation(candidate, out var other))
                {
                    var subject = new NpcCandidate(candidate, other.Room);
                    subjects.Add(subject);
                }
            }
            if (IsManualPlayer(player) && playerRoom is >= 0 and < PublicActivityRoomLimit && _class.Roster.ContainsKey(player))
            {
                var playerSubject = new NpcCandidate(player, playerRoom);
                subjects.Add(playerSubject);
            }
            if (Plan(
                seat,
                location.Room,
                period,
                subjects,
                busy))
            {
                break;
            }
            InitializePendingOrdinaryLink(seat);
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
            if (!routine.FollowingPlayer && !routine.ObservingFight && !IsOrdinaryLink(routine) && routine.Plan.TargetSeat is { } target)
            {
                busy.Add(target);
            }

            if (routine.Plan.Action is >= FirstNativeInterruptionAction and <= LastNativeInterruptionAction && routine.Plan.AboutSeat is { } other)
            {
                busy.Add(other);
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
        int seat,
        int room,
        CampusPeriod period,
        List<NpcCandidate> subjects,
        HashSet<int> busy)
    {
        var candidates = subjects.Where(
            candidate => candidate.Seat != seat &&
            (!IsManualPlayer(candidate.Seat) || PlayerPrompt is not null) &&
            IsAvailableOrdinaryTarget(candidate.Seat, busy)).ToList();

        if (_planner.Plan(
            seat,
            room,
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
            BeginEncounterGroup(seat, room, busy);

            return false;
        }

        if (CampusGroupRules.Supports(plan.Action))
        {
            int player = _class.PlayerSeat;
            bool canAskPlayer = OpenIncomingGroup is not null && CanAskPlayerToJoinGroup?.Invoke(room) == true &&
                !CampusSocialRules.AdditionalFlag("pc_auto_mode") &&
                !CampusSocialRules.AdditionalFlag("disable_npc_to_pc_action");
            var task = canAskPlayer
                ? _groupRules.BeginIncoming(
                    plan.Action,
                    seat,
                    room,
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
                    seat,
                    room,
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
                    group.Action,
                    group.Initiator,
                    group.Room,
                    group.Participants,
                    group);
                StartGathering(gathering);
                busy.UnionWith(gathering.Seats);
            }
            else
            {
                _ready[seat] = _clock + IdleDelay(seat);
            }

            return false;
        }
        int computedSeat = seat;
        global::NpcPlan computedPlan = plan;
        bool computedRunning = ShouldRun(seat, room, plan);
        var routine = new Routine(computedSeat, computedPlan, computedRunning);
        if (!PrepareLeg(routine))
        {
            // 573E20 leaves the pending transition intact when its route is unavailable.
            // Retry that transition on the next update rather than drawing another action.
            routine.Stage = Stage.PendingRoute;
            _actors.SetMotion(seat, false, action: plan.Action);
        }
        _routines[seat] = routine;
        busy.Add(seat);
        if (!IsOrdinaryLink(routine) && plan.TargetSeat is { } target)
        {
            busy.Add(target);
        }

        return false;
    }

    private void StartGathering(Gathering gathering)
    {
        if (gathering.Action == EncounterGroupAction)
        {
            StartEncounterGathering(gathering);

            return;
        }

        _gatherings.Add(gathering);
        if (gathering.Group is { Action: >= NativeFirstGroupAction and <= NativeLastGroupAction } proposal && IsManualPlayer(proposal.Initiator))
        {
            BeginPlayerGroupProposal(gathering, proposal);
        }

        if (gathering.Group is { Action: NativeFriendIntroductionAction or (int)CampusAction.GatherAround } group)
        {
            if (HasManualPlayer(gathering) && !group.PlayerResponded)
            {
                global::CampusAutonomy.Gathering computedGathering = gathering;
                int computedSeat2 = group.Initiator;
                int computedRow = group.Action == NativeFriendIntroductionAction ? FriendIntroductionAnnouncementRow : NpcGatherAnnouncementRow;
                PlayGroupSpeech(
                    computedGathering,
                    computedSeat2,
                    computedRow,
                    group.SubjectSeat);
            }

            if (!IsNpcGather(gathering))
            {
                _social.BeginSocialGathering(
                    group,
                    Draw);
            }

            gathering.WaitingToGather = group.Action == (int)CampusAction.GatherAround;
        }
        var plan = new NpcPlan(gathering.Action, null, gathering.Room);
        foreach (int seat in gathering.Seats)
        {
            if (IsManualPlayer(seat))
            {
                continue;
            }
            // 59CCE0 assigns the group's action and destination before 575E10
            // selects locomotion. Group travel must use that same gait rule.
            int room = _actors.TryGetLocation(seat, out var location) ? location.Room : gathering.Room;
            int computedSeat3 = seat;
            global::NpcPlan computedPlan2 = plan;
            bool computedRunning2 = ShouldRun(seat, room, plan);
            var routine = new Routine(computedSeat3, computedPlan2, computedRunning2)
            {
                Gathering = gathering
            };
            _routines[seat] = routine;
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
            routine.Stage = Stage.PendingRoute;
            _actors.SetMotion(routine.Seat, false, action: routine.Plan.Action);

            return;
        }
        gathering.Failed = true;
        WaitAtDestination(routine);
    }

    private void CompleteGatherings()
    {
        foreach (var gathering in _gatherings.ToArray())
        {
            if (gathering.Action == EncounterGroupAction)
            {
                ContinueEncounterGathering(gathering);
                continue;
            }

            int? result = null;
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
                    group.Action is >= NativeFirstGroupAction and <= NativeLastGroupAction && !gathering.PlayerGroupTravelDeadline.HasValue;
                if (!playerGroupEnded && HasManualPlayer(gathering) &&
                    !gathering.PlayerTravelExpired && !Arrived(_class.PlayerSeat))
                {
                    double deadline = gathering.PlayerGroupTravelDeadline ?? group.Deadline;
                    if (group.Action is not (>= FirstPassiveGatheringAction and <= LastPassiveGatheringAction) || _clock < deadline)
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

                    if (group.Action is NativeGroupBreak56 or NativeGroupBreak57 && HasManualPlayer(gathering))
                    {
                        // 5A3D70 and 5A6350 wait two seconds before resolving the break.
                        gathering.GroupResultAt ??= _clock + GroupBreakResultDelaySeconds;
                        if (_clock < gathering.GroupResultAt)
                        {
                            continue;
                        }
                    }
                    if (group.Action == NativeFriendIntroductionAction && BeginGroupReply(gathering, group))
                    {
                        continue;
                    }

                    if (group.Action == NativeFriendIntroductionAction)
                    {
                        _social.CompleteFriendIntroduction(
                            group,
                            Draw);
                    }
                    else if (group.Action <= LastPassiveGatheringAction)
                    {
                        result = _social.ApplyGroup(
                            group.Action,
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
                bool npcHomeStudy = gathering.Action is (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.LewdReward && !HasManualPlayer(gathering);
                if (gathering.StudyStationPoses is null && !gathering.Seats.All(
                    Arrived))
                {
                    continue;
                }

                if (npcHomeStudy && !CompleteNpcHomeStudy(gathering))
                {
                    continue;
                }

                if (WaitForPlayerEffort())
                {
                    continue;
                }

                if (npcHomeStudy && gathering.Action is (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.LewdReward)
                {
                    int partner = gathering.Invitees[0];
                    var request = new CampusEncounterRequest(
                        gathering.Action,
                        gathering.Initiator,
                        partner,
                        (int)CampusRoom.Station,
                        CampusEncounterRoute.Invitation);
                    var styles = EncounterStyle.Load();
                    _social.SimulateEncounter(
                        request,
                        _class.CycleDay,
                        styles,
                        Draw);
                }
                else if ((npcHomeStudy || gathering.Action is not (>= (int)CampusAction.HaveFun and <= (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.LewdReward)) &&
                    !(HasManualPlayer(gathering) && gathering.Action is >= (int)CampusAction.SkipClass and <= (int)CampusAction.SkipClassSurpriseEncounter))
                {
                    var social = _social;
                    int action = gathering.Action;
                    int initiator = gathering.Initiator;
                    int invitee = gathering.Invitees[0];
                    result = social.ApplyPairedActivity(
                        action,
                        initiator,
                        invitee,
                        Draw,
                        gathering.PlayerChoice);
                }
            }
            foreach (int seat in gathering.Seats)
            {
                if (IsManualPlayer(seat))
                {
                    continue;
                }

                var routine = _routines[seat];
                routine.Gathering = null;
                if (routine.Stage == Stage.Gathering)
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
                    routine.MotionAction = (int)CampusAction.None;
                    global::CampusPopulation receiverActors = _actors;
                    int computedSeat4 = seat;
                    bool computedWalking = routine.Stage != Stage.PendingRoute;
                    bool computedRunning3 = routine.Running;
                    float computedAnimationRate = routine.AnimationRate * MovementScaleFor(seat);
                    receiverActors.SetMotion(
                        computedSeat4,
                        computedWalking,
                        computedRunning3,
                        animationRate: computedAnimationRate);
                }
            }
            _gatherings.Remove(gathering);
            if (HasManualPlayer(gathering))
            {
                if (PlayerActivityFinished is { } finished)
                {
                    int action = gathering.Action;
                    int initiator = gathering.Initiator;
                    var invitees = gathering.Invitees;
                    bool accepted = gathering.Group?.Action switch
                    {
                        NativeFriendIntroductionAction or (int)CampusAction.GatherAround => gathering.Invitees.Count > 0,
                        EncounterGroupAction => gathering.Group.Encounters.Count > 0,
                        >= NativeFirstGroupAction and <= NativeLastGroupAction when IsManualPlayer(gathering.Initiator) => gathering.PlayerGroupTravelDeadline.HasValue,
                        _ => gathering.Group is not null || !gathering.Failed,
                    };
                    finished(
                        action,
                        initiator,
                        invitees,
                        accepted,
                        result);
                }
            }

            if (gathering.Group is { Action: EncounterGroupAction, Encounters.Count: > 0 } encounterGroup)
            {
                EncountersReady?.Invoke(encounterGroup.Encounters);
            }

            bool Arrived(int seat)
            {
                return IsManualPlayer(seat)
                ? _playerArrived(gathering.Room)
                : _actors.TryGetLocation(seat, out var location) && location.Room == gathering.Room &&
                    (seat != gathering.Initiator && !HasManualPlayer(gathering) ||
                        _routines[seat].Stage == Stage.Gathering);
            }

            bool WaitForPlayerEffort()
            {
                if (!HasManualPlayer(gathering) || gathering.PlayerChoice.HasValue ||
                    gathering.Action is not (>= (int)CampusAction.StudyTogether and <= (int)CampusAction.Massage or (int)CampusAction.RequestMassage or >= NativeFirstGroupAction and <= NativeLastGroupTrainingAction) || PlayerEffortRequested is null)
                {
                    return false;
                }

                if (!gathering.WaitingForChoice)
                {
                    gathering.WaitingForChoice = true;
                    var requested = PlayerEffortRequested!;
                    int action = gathering.Action;
                    int initiator = gathering.Initiator;
                    int invitee = gathering.Invitees[0];
                    requested.Invoke(action, initiator, invitee);
                }

                return true;
            }
        }
    }

    private bool CompleteNpcHomeStudy(Gathering gathering)
    {
        int home = AutomaticFirstHomeRoom + _class.Roster[gathering.Initiator].Gender;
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
            global::CampusPopulation receiverActors2 = _actors;
            int computedSeat5 = seat;
            global::Godot.Transform3D computedPose = anchor ?? pose;
            receiverActors2.Move(computedSeat5, (int)CampusRoom.Station, computedPose);
        }

        gathering.StudyStationPoses = null;
    }

    private void WaitAtDestination(Routine routine)
    {
        routine.Stage = Stage.Gathering;
        global::CampusPopulation receiverActors3 = _actors;
        int computedSeat6 = routine.Seat;
        int computedAction = routine.Plan.Action;
        int computedPartner = routine.Gathering?.Partner(routine.Seat) ?? NoActivitySeat;
        CampusGesture? gesture = null;
        if (routine.Gathering is { Action: (int)CampusAction.Massage or (int)CampusAction.RequestMassage } massage)
        {
            bool gives = (routine.Seat == massage.Initiator) != (massage.Action == (int)CampusAction.RequestMassage);
            gesture = gives ? CampusGesture.MassageGive : CampusGesture.MassageReceive;
        }
        receiverActors3.SetMotion(
            computedSeat6,
            false,
            action: computedAction,
            partner: computedPartner,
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
        bool leaving = !plan.TargetSeat.HasValue && plan.Room is AutomaticFirstHomeRoom or AutomaticSecondHomeRoom;
        if (leaving)
        {
            destination = (int)CampusRoom.Station;
        }

        Vector3 targetPoint = default;
        if (plan.TargetSeat is { } target)
        {
            if (!TryTargetLocation(target, out var targetLocation))
            {
                return false;
            }

            destination = targetLocation.Room;
            targetPoint = targetLocation.Pose.Origin;
        }

        var start = location.Pose.Origin;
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
                start,
                routine.NextRoom);
            routine.ExitFrame = path.ExitFrame;

            return routine.ExitFrame is not null && QueueLeg(routine, Stage.Door, path.Points);
        }

        if (plan.TargetSeat.HasValue)
        {
            float clearance = routine.FollowingPlayer ? FollowPathClearance : ConversationSpacing;
            var points = ApproachPath(
                location.Room,
                start,
                targetPoint,
                clearance);

            return QueueLeg(routine, Stage.Approach, points);
        }

        if (routine.TravelOnly)
        {
            Finish(routine);

            return true;
        }

        if (leaving)
        {
            global::CampusAutonomy.Routine computedRoutine2 = routine;
            global::System.Collections.Generic.IReadOnlyList<global::Godot.Vector3> computedPoints = _rooms.PathToStationExit(start, plan.Room, NpcOutingDepartureVariant);

            return QueueLeg(computedRoutine2, Stage.Departing, computedPoints);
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

        return PrepareLocalLeg(routine, location.Room, start);
    }

    private Vector3[] ApproachPath(
        int room,
        Vector3 start,
        Vector3 target,
        float clearance)
    {
        var points = _rooms.PathInRoom(room, start, target).ToArray();
        if (points.Length == 0)
        {
            return points;
        }

        var previous = points.Length > 1 ? points[^2] : start;
        var endpoint = points[^1];
        float length = FlatDistance(previous, endpoint);
        if (length > clearance)
        {
            float retainedFraction = 1 - clearance / length;
            points[^1] = previous.Lerp(endpoint, retainedFraction);
        }
        else
        {
            points[^1] = previous;
        }

        return points;
    }

    private bool PrepareLocalLeg(
        Routine routine,
        int room,
        Vector3 start,
        Vector3? inward = null)
    {
        var anchors = _actors.WalkableAnchors(room);
        if (anchors.Count == 0)
        {
            return false;
        }

        int first = Draw() % anchors.Count;
        for (int index = 0; index < anchors.Count; index++)
        {
            var goal = anchors[(first + index) % anchors.Count].Origin;
            if (FlatDistance(start, goal) < MinimumLocalRouteDistance)
            {
                continue;
            }

            global::CampusRoomView receiverRooms = _rooms;
            int computedRoom = room;
            global::Godot.Vector3 computedStart = inward ?? start;
            var path = receiverRooms.PathInRoom(computedRoom, computedStart, goal);
            if (inward is { } entry && path.Count > 0)
            {
                path = new[]
                {
                    entry
                }.Concat(path).ToArray();
            }

            if (QueueLeg(routine, Stage.Local, path))
            {
                return true;
            }
        }

        return false;
    }

    private bool QueueLeg(Routine routine, Stage stage, IReadOnlyList<Vector3> points)
    {
        if (points.Count == 0)
        {
            return false;
        }
        // 56E590/56F6C0 start the local movement deadline before 5754F0
        // selects locomotion. Arrival can finish this state before the timeout.
        if (stage == Stage.Local || stage == Stage.Departing && routine.Plan.Room == (int)CampusRoom.Station &&
            routine.Gathering is { Action: >= (int)CampusAction.HaveFun and <= (int)CampusAction.GoToKaraoke or >= FirstNativeGroupOutingAction and <= LastNativeGroupOutingAction })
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
        else if (!groupApproach && stage == Stage.Approach && routine.Stage != Stage.Approach && !routine.FollowingPlayer)
        {
            // 56FF40 initializes both state4 timers AFTER5754F0 locomotion setup.
            // A path refresh inside that state must retain the existing clocks.
            routine.ApproachFollowMilliseconds = ApproachFollowMinimumMilliseconds + Draw() % ApproachFollowDelayChoices;
            routine.ApproachWaitMilliseconds = ApproachWaitMinimumMilliseconds + Draw() % ApproachWaitDelayChoices;
        }

        return Queue(routine, stage, points);
    }

    private bool Queue(Routine routine, Stage stage, IReadOnlyList<Vector3> points)
    {
        if (points.Count == 0)
        {
            return false;
        }

        routine.Stage = stage;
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
            routine.MotionAction,
            partner,
            animationRate: animationRate);
    }

    private static bool IsPairedControllerRoutine(Routine routine)
    {
        return routine.Stage == Stage.Acting && routine.Plan.TargetSeat.HasValue &&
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

        if (routine.Stage == Stage.PendingRoute)
        {
            if (routine.Plan.TargetSeat is { } target && !TryTargetLocation(target, out _))
            {
                EndMovement(routine);
            }
            else
            {
                PrepareLeg(routine);
            }

            return;
        }
        if (routine.Stage is Stage.Gathering or Stage.PlayerPrompt)
        {
            return;
        }

        if (routine.FollowingPlayer && UpdateFollower(routine))
        {
            return;
        }

        if (routine.Stage == Stage.Acting)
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

                if (routine.Plan.Action is >= NativeTrainingAction108 and <= NativeTrainingAction110)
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
        if (routine.Stage == Stage.Approach && !routine.FollowingPlayer && !routine.ObservingFight && routine.Plan.TargetSeat is { } approached &&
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
        bool localTimedOut = routine.Stage is Stage.Local or Stage.Departing && routine.LocalDeadline > 0 &&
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
            case Stage.Departing:
                CompleteDeparture(routine, location.Pose);

                return;
            case Stage.Door:
                if (ContinueDoorMovement(routine, location))
                {
                    return;
                }

                break;
            case Stage.Entry:
                if (PrepareLeg(routine))
                {
                    return;
                }

                break;
            case Stage.Approach:
                if (ContinueApproachMovement(routine))
                {
                    return;
                }

                goto case Stage.Local;
            case Stage.Local:
                if (!routine.TravelOnly && BeginActivity(routine))
                {
                    return;
                }

                break;
            case Stage.Acting:
            case Stage.Gathering:
            case Stage.PlayerPrompt:
            case Stage.Following:
            case Stage.PendingRoute:
            case Stage.ContactWaiting:
            case Stage.LinkedFacing:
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
                action: routine.Plan.Action,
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
                routine.Plan.Action is (int)CampusAction.None or NativePreparePeriodAction105 or >= NativeTrainingAction108 and <= NativeTrainingAction110)
            {
                if (PrepareLocalLeg(
                    routine,
                    routine.NextRoom,
                    spawn.Origin,
                    inward))
                {
                    return true;
                }

                routine.Stage = Stage.PendingRoute;
                _actors.SetMotion(routine.Seat, false, action: routine.Plan.Action);

                return true;
            }
            if (inward is { } point)
            {
                Vector3[] entryPath = [point];
                if (QueueLeg(routine, Stage.Entry, entryPath))
                {
                    return true;
                }
            }

            if (PrepareLeg(routine))
            {
                //574B80 returns to572A40 in the same task pass, after perception
                //was sampled without the arriving actor in the destination room.
                if (routine.Stage == Stage.Approach && UsesPublicContactPursuit(routine) &&
                    routine.Plan.TargetSeat is { } target && _actors.TryGetLocation(routine.Seat, out var entered) &&
                    TryTargetLocation(target, out var recipient) && HasReachedContactTarget(routine, entered, recipient))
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
            global::CampusPopulation receiverActors5 = _actors;
            int computedSeat8 = routine.Seat;
            int computedPartner3 = routine.Plan.TargetSeat ?? NoActivitySeat;
            receiverActors5.SetMotion(computedSeat8, false, partner: computedPartner3);

            return true;
        }
        if (routine.FollowingPlayer)
        {
            routine.Stage = Stage.Following;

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

        if (routine.Stage is not (Stage.Door or Stage.Entry or Stage.Approach or Stage.Local or Stage.Departing) ||
            !_actors.TryGetLocation(routine.Seat, out var location))
        {
            return;
        }
        // 559330 tests live target contact inside controller advancement.
        // Stop geometry now; dialogue/effects still belong to the shuffled handler.
        routine.ContactTarget = null;
        float contactBudget = float.PositiveInfinity;
        if (routine.Stage == Stage.Approach && routine.Plan.TargetSeat is { } target &&
            TryTargetLocation(target, out var partner) && partner.Room == location.Room)
        {
            float distance = FlatDistance(location.Pose.Origin, partner.Pose.Origin);
            contactBudget = distance <= ConversationSpacing + PublicReactionSpacingTolerance ? 0 : distance - ConversationSpacing;
            if (contactBudget <= 0)
            {
                routine.ContactTarget = target;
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
        if (routine.Stage == Stage.Approach && routine.Plan.TargetSeat is { } reached &&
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
            float length = FlatDistance(pose.Origin, point);
            if (length > MovementFacingTolerance)
            {
                pose = Face(pose, point);
            }

            if (budget < length)
            {
                float progress = budget / length;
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
            budget -= length;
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
            case InternalConversation52Action:
                return BeginNormalPublicConversation52(routine);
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
            case NativeEncounterInterruption67:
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
            if (plan.Action == NativePreparePeriodAction105)
            {
                _actors.PrepareForPeriod(routine.Seat, actor.Room);
            }
            // 56E980 resolves solo training when local movement completes (or
            // times out), then requests idle0. There is no extra room dwell.
            bool trainingRoom = plan.Action switch
            {
                NativeTrainingAction108 => actor.Room == (int)CampusRoom.Library,
                NativeTrainingAction109 => actor.Room == (int)CampusRoom.AthleticField,
                NativeTrainingAction110 => actor.Room == CampusSchedule.ClubRoom(routine.Seat, _class),
                _ => false,
            };
            if (trainingRoom)
            {
                _social.CompleteTraining(
                    routine.Seat,
                    plan.Action,
                    Draw);
            }

            Finish(routine);

            return true;
        }
        if (plan.TargetSeat is { } target)
        {
            if (HasConversationPartner(routine.Seat) || HasConversationPartner(target))
            {
                return false;
            }

            if (!TryTargetLocation(target, out var partner))
            {
                return false;
            }
            // 559330 recomputes distance against the target's current pose before the transition.
            if (!HasReachedContactTarget(routine, actor, partner))
            {
                return PrepareLeg(routine);
            }

            if (plan.Action is NativeSpecialAttackAction81 or NativeSpecialAttackAction82)
            {
                return BeginSpecialAttack(routine, target);
            }
            if (plan.Action == NativePregnancyReveal88)
            {
                return BeginPregnancyReveal(routine, target);
            }

            if (IsManualPlayer(target))
            {
                if (PlayerPrompt?.Invoke(routine.Seat, plan) != true)
                {
                    return false;
                }

                routine.Stage = Stage.PlayerPrompt;
                _actors.SetMotion(
                    routine.Seat,
                    false,
                    action: plan.Action,
                    partner: target);

                return true;
            }
            if (!TryDetachContactTarget(target))
            {
                return false;
            }
            if (plan.Action is >= (int)CampusAction.Encourage and <= (int)CampusAction.StudyAtHome || CampusSocialState.IsEncounterConversation(plan.Action))
            {
                _social.CompletePublicMeetingContact(
                    routine.Seat,
                    target,
                    actor.Room,
                    Draw);
            }
            CampusSocialOutcome? outcome;
            if (CampusSocialState.IsEncounterConversation(plan.Action) || CampusSocialState.IsRequestConversation(plan.Action))
            {
                global::CampusSocialState receiverSocial5 = _social;
                int computedAction8 = plan.Action;
                int computedInitiator2 = routine.Seat;
                int computedRecipient2 = target;
                global::System.Func<int> computedDraw2 = Draw;
                global::System.Action<global::CampusSocialOutcome> computedBeforeEffects = QueueSpeech;
                int? computedConversationRoom = actor.Room;
                int computedCycleDay2 = _class.CycleDay;
                int computedRoomOccupants2 = RoomOccupants(actor.Room);
                outcome = receiverSocial5.ResolveConflict(
                    computedAction8,
                    computedInitiator2,
                    computedRecipient2,
                    subject: plan.AboutSeat,
                    draw: computedDraw2,
                    beforeEffects: computedBeforeEffects,
                    conversationRoom: computedConversationRoom,
                    cycleDay: computedCycleDay2,
                    roomOccupants: computedRoomOccupants2,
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
                    target,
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
                        target,
                        about,
                        Draw,
                        QueueSpeech)
                    : _social.ResolveNpcConversation(
                        plan.Action,
                        routine.Seat,
                        target,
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
            global::CampusPopulation receiverActors6 = _actors;
            int computedSeat9 = routine.Seat;
            int computedRoom2 = actor.Room;
            global::Godot.Transform3D computedPose2 = Face(actor.Pose, partner.Pose.Origin);
            receiverActors6.Move(computedSeat9, computedRoom2, computedPose2);
            global::CampusPopulation receiverActors7 = _actors;
            int computedSeat10 = target;
            int computedRoom3 = partner.Room;
            global::Godot.Transform3D computedPose3 = Face(partner.Pose, actor.Pose.Origin);
            receiverActors7.Move(computedSeat10, computedRoom3, computedPose3);
            _actors.SetMotion(
                target,
                false,
                action: plan.Action,
                partner: routine.Seat);
        }
        routine.Stage = Stage.Acting;
        global::CampusPopulation receiverActors8 = _actors;
        int computedSeat11 = routine.Seat;
        int computedAction3 = plan.Action;
        int computedPartner4 = plan.TargetSeat ?? NoActivitySeat;
        receiverActors8.SetMotion(
            computedSeat11,
            false,
            action: computedAction3,
            partner: computedPartner4);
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
        if (!IsPairedActivity(plan.Action) || plan.TargetSeat is not { } target ||
            !_actors.TryGetLocation(routine.Seat, out var actor))
        {
            return false;
        }

        // NPC-only WithNonChat actions use 59CCE0 for the destination and 5ACF80 for arrival.
        int destination = PairDestination(plan.Action, routine.Seat, actor.Room);
        int[] invitees = [target];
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

    private bool TryTargetLocation(int seat, out CampusActorLocation location)
    {
        if (!IsManualPlayer(seat))
        {
            return _actors.TryGetLocation(seat, out location);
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
                if (_actors.TryGetLocation(line.Seat, out var speaker))
                {
                    SpeechStarted?.Invoke(line.Seat, speaker.Room, stream);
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
            routine.Stage is Stage.Acting or Stage.PlayerPrompt;
        RestoreNpcTouch(routine);
        _routines.Remove(routine.Seat);
        _actors.SetMotion(routine.Seat, false);
        _ready[routine.Seat] = _clock + IdleDelay(routine.Seat, suppressTurn: suppressIdleTurn);
        if (!routine.FollowingPlayer && !routine.ObservingFight &&
            routine.Stage is Stage.Acting or Stage.PlayerPrompt && routine.Plan.TargetSeat is { } target)
        {
            if (!IsManualPlayer(target))
            {
                _actors.SetMotion(target, false);
                _ready[target] = _clock + IdleDelay(target, suppressTurn: suppressIdleTurn);
            }
        }
    }

    private bool ShouldRun(int seat, int room, NpcPlan plan)
    {
        int action = plan.Action;
        if (plan.Room is AutomaticFirstHomeRoom or AutomaticSecondHomeRoom && !plan.TargetSeat.HasValue)
        {
            return room != (int)CampusRoom.Station;
        }

        if (action == (int)CampusAction.InviteToEncounter)
        {
            return _rooms.GetRoute(room, plan.Room).Count > NearbyInviteRouteRooms;
        }

        if (action is NativeSpecialAttackAction81 or NativeSpecialAttackAction82)
        {
            return false;
        }

        if (action >= 0)
        {
            return true;
        }

        if (seat == ClassSaves.TeacherSeat)
        {
            return false;
        }

        int offset = _actors.TryGetLocation(ClassSaves.TeacherSeat, out var teacher) && teacher.Room == room ? TeacherWanderRunPenalty : 0;
        int roll = Draw() % WanderRunRollChoices;

        // AA2Play 0x575e10 mood and teacher adjustment for action -1.
        return _social.Mood(seat) switch
        {
            NativeRunningMood0 or NativeRunningMood6 => roll < NativeMood0And6RunThreshold - offset,
            NativeRunningMood1 => roll < NativeMood1RunThreshold - offset,
            NativeRunningMood2 => roll < NativeMood2RunThreshold - offset,
            NativeRunningMood3 => roll < NativeMood3RunThreshold - offset,
            NativeRunningMood7 or NativeRunningMood8 => roll > NativeMood7And8RunThreshold - offset,
            NativeRunningMood4 or NativeRunningMood5 => false,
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
        float trait = _social.HasTrait(routine.Seat, FastAnimationTrait38) ? Trait38AnimationScale : 1;
        int? selectedPartner = routine.Plan.Action == NativeOperation107 ? routine.OrdinaryLink?.ControllerTarget : routine.Plan.TargetSeat;
        float bonus = selectedPartner is { } partner &&
            (_social.RelationshipLevel(routine.Seat, partner, LocomotionLoveAxis) == LocomotionStrongRelationshipLevel ||
             _social.RelationshipLevel(routine.Seat, partner, LocomotionLikeAxis) == LocomotionStrongRelationshipLevel) ? RelationshipAnimationBonus : 0;
        if (routine.Plan.Action is NativeSpecialAttackAction81 or NativeSpecialAttackAction82)
        {
            return (bonus + SpecialAttackAnimationRate) * teacher;
        }

        if (routine.Plan.Action == (int)CampusAction.InviteToEncounter && _actors.TryGetLocation(routine.Seat, out var location))
        {
            int count = _rooms.GetRoute(location.Room, routine.Plan.Room).Count;

            float rate = count switch
            {
                > NearbyInviteRouteRooms => DistantInviteAnimationRate,
                NearbyInviteRouteRooms => NearbyInviteAnimationRate,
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
        int mood = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? NativeRunningMood6 : _social.Mood(routine.Seat);
        float[] moodSpeed = [Mood0WanderAnimationRate, Mood1WanderAnimationRate, Mood2WanderAnimationRate, Mood3WanderAnimationRate, Mood4WanderAnimationRate, Mood5WanderAnimationRate, 1, Mood7WanderAnimationRate, Mood8WanderAnimationRate];

        return (bonus + ((uint)mood < moodSpeed.Length ? moodSpeed[mood] : 1)) * teacher * trait;
    }

    private float MovementScaleFor(int seat)
    {
        return seat == _class.PlayerSeat ? 1 : _movementScale;
    }

    private static float FlatDistance(Vector3 from, Vector3 to)
    {
        float x = to.X - from.X;
        float z = to.Z - from.Z;
        var offset = new Vector2(x, z);

        return offset.Length();
    }

    private static Transform3D Face(Transform3D pose, Vector3 target)
    {
        var offset = target - pose.Origin;

        if (offset.X != 0 || offset.Z != 0)
        {
            var axis = Vector3.Up;
            float angle = Mathf.Atan2(offset.X, offset.Z);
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
