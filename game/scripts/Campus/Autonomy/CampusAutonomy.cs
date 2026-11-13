using Godot;

internal sealed partial class CampusAutonomy
{
    private const float ConversationSpacing = CampusMotion.ConversationDistance;
    private const double ConversationEndDelay = 1;

    private enum Stage
    {
        Door,
        Entry,
        Approach,
        Local,
        Acting,
        Gathering,
        PlayerPrompt,
        Following,
        Departing,
        PendingRoute,
        ContactWaiting,
        LinkedFacing,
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

        internal int Partner(int seat)
        {
            return Group is not null ? -1 :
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
        internal int FollowRoom = -1;
        internal double LastFollowUpdate;
        internal double FollowElapsed;
    }

    private readonly ClassData _class;
    private readonly CampusPopulation _actors;
    private readonly CampusRoomView _rooms;
    private readonly CampusSocialState _social;
    private readonly NpcPlanner _planner;
    private readonly Func<(int Room, Transform3D Pose)> _playerLocation;
    private readonly Func<int, bool> _playerArrived;
    private readonly CampusGroupRules _groupRules = new();
    private readonly CampusLowTalk _lowTalk = new();
    private readonly Dictionary<int, Routine> _routines = [];
    private readonly List<Gathering> _gatherings = [];
    private readonly Dictionary<int, double> _ready = [];
    private readonly HashSet<int> _visitedClassroom = [];
    private uint _random;
    private readonly Func<int>? _sharedDraw;
    private double _clock;
    private CampusPeriod _period;
    private float _movementScale = 1;

    internal CampusAutonomy(
        ClassData details,
        CampusPopulation actors,
        CampusRoomView rooms,
        CampusSocialState social,
        uint seed,
        Func<(int Room, Transform3D Pose)> playerLocation,
        Func<int, bool> playerArrived,
        Func<int>? sharedDraw = null)
    {
        _class = details;
        _actors = actors;
        _rooms = rooms;
        _social = social;
        _playerLocation = playerLocation;
        _playerArrived = playerArrived;
        _random = seed;
        _sharedDraw = sharedDraw;
        _social.SchoolDay = actors.SchoolDay;
        _social.AiActivitySource = ReadAiActivity;
        _planner = new NpcPlanner(
            Draw,
            _visitedClassroom.Contains,
            actors.SchoolDay,
            () => PublicSlapPrompt is not null);
        Reset();
    }

    internal event Action<int, int, AudioStream>? SpeechStarted;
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
        return !IsPublicSlapRecovering(partner) && ContactForSeat(partner) is null && !IsPublicContactIdlePending(partner) &&
        !_gatherings.Any(
            gathering => gathering.Includes(partner) || gathering.Includes(_class.PlayerSeat));
    }

    private Routine? ActiveConversation(int seat)
    {
        return _routines.Values.FirstOrDefault(
            routine =>
        routine.Stage == Stage.Acting && routine.Plan.TargetSeat is { } partner &&
        (routine.Seat == seat || partner == seat ||
            routine.Plan.Action is 63 or 64 or 65 && routine.Plan.AboutSeat == seat));
    }

    internal bool HasConversationPartner(int seat)
    {
        return ActiveConversation(seat) is not null;
    }

    internal bool CanStartPlayerConversation(int seat)
    {
        return CanStartPlayerActivity(seat) && !HasConversationPartner(seat);
    }

    internal int? InterruptiblePartner(int seat, int room)
    {
        if (ActiveConversation(seat) is not { } routine || !CanStartPlayerActivity(seat) ||
            CampusSocialState.IsEncounterConversation(routine.Plan.Action))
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
            Finish(routine);
        }
    }

    internal void StartPlayerActivity(CampusSocialOutcome outcome, int destination)
    {
        int player = _class.PlayerSeat;
        int partner = outcome.InitiatorSeat == player ? outcome.RecipientSeat : outcome.InitiatorSeat;
        InterruptForPlayer(partner);
        StartGathering(new Gathering(
            outcome.Action,
            outcome.InitiatorSeat,
            destination,
            [outcome.RecipientSeat],
            null));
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
            >= 15 and <= 19 => room,
            20 => 18,
            21 => 29,
            22 => CampusSchedule.ClubRoom(initiator, _class),
            23 => room,
            24 => 19,
            25 => 22,
            26 => 25,
            27 => 39,
            >= 28 and <= 31 => 39,
            _ => -1,
        };
    }

    internal void Reset()
    {
        _manualAiActivities.Clear();
        ReleaseEncounter();
        ReleaseDoorFollower();
        foreach (var gathering in _gatherings)
        {
            RestoreHomeStudyParticipants(gathering);
        }

        foreach (var routine in _routines.Values)
        {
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
            _ready[seat] = _clock + IdleDelay(seat);
            _actors.SetMotion(seat, false);
        }
        _social.BeginPeriod();
    }

    internal void Update(
        double delta,
        CampusPeriod period,
        float movementScale,
        int playerRoom)
    {
        SyncAutoPlayer(CampusSocialRules.AdditionalFlag("pc_auto_mode"));
        if (_actors.SchoolDay.Period != period)
        {
            _actors.SetPeriod(period);
        }
        // 55BA10 latches classroom entry until the daily reset in 519FD0.
        foreach (int seat in _actors.Seats)
        {
            if (_actors.TryGetLocation(seat, out var location) && location.Room == 19)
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
        _publicContactFrameMilliseconds = delta * 1000;
        UpdatePairedRoutines();
        foreach (int observer in _actors.Seats)
        {
            _encounterObservationTime[observer] = Math.Min(10, _encounterObservationTime.GetValueOrDefault(observer) + delta);
        }

        CompleteGatherings();
        // 55BA10 advances controller geometry in roster order before observation.
        // Paired controllers have already advanced; movement handlers run later
        // in shuffled order.
        foreach (int seat in _class.Roster.Keys)
        {
            AdvancePublicContactMotion(seat);
            if (_routines.TryGetValue(seat, out var routine) && !IsManualRoutineHeld(routine))
            {
                AdvanceMotion(routine, (float)delta * MovementScaleFor(seat));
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
            if (!_actors.TryGetLocation(seat, out var location) || location.Room is >= 40 and <= 60)
            {
                continue;
            }
            // An unoccupied wanderer can notice a pair without first finishing
            // its walk (553220 excludes paired state 7, not locomotion).
            bool wandering = _routines.TryGetValue(seat, out var current) && !current.AutomaticPartingDeparture && current.Plan.Action == -1 &&
                !current.Plan.TargetSeat.HasValue &&
                current.Stage is Stage.Door or Stage.Entry or Stage.Local or Stage.Acting;
            bool unpairedLink = _routines.TryGetValue(seat, out var observationLink) && OrdinaryLinkCanReact(observationLink);
            if ((!busy.Contains(seat) || wandering || unpairedLink) && PlanEncounterObservation(seat, busy))
            {
                continue;
            }

            if (_routines.TryGetValue(seat, out var planningLink) && planningLink.Plan.Action == 107 &&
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
                    subjects.Add(new(candidate, other.Room));
                }
            }
            if (IsManualPlayer(player) && playerRoom is >= 0 and < 40 && _class.Roster.ContainsKey(player))
            {
                subjects.Add(new(player, playerRoom));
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

            if (routine.Plan.Action is 63 or 64 or 65 && routine.Plan.AboutSeat is { } other)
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
        var routine = new Routine(seat, plan, ShouldRun(seat, room, plan));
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
        _gatherings.Add(gathering);
        if (gathering.Group is { Action: >= 53 and <= 60 } proposal && IsManualPlayer(proposal.Initiator))
        {
            BeginPlayerGroupProposal(gathering, proposal);
        }

        if (gathering.Group is { Action: 61 or 62 } group)
        {
            if (HasManualPlayer(gathering) && !group.PlayerResponded)
            {
                PlayGroupSpeech(
                    gathering,
                    group.Initiator,
                    group.Action == 61 ? 47 : 48,
                    group.SubjectSeat);
            }

            if (!IsNpcGather(gathering))
            {
                _social.BeginSocialGathering(group, Draw);
            }

            gathering.WaitingToGather = group.Action == 62;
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
            var routine = new Routine(seat, plan, ShouldRun(seat, room, plan))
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
                    group.Action is >= 53 and <= 60 && !gathering.PlayerGroupTravelDeadline.HasValue;
                if (!playerGroupEnded && HasManualPlayer(gathering) &&
                    !gathering.PlayerTravelExpired && !Arrived(_class.PlayerSeat))
                {
                    double deadline = gathering.PlayerGroupTravelDeadline ?? group.Deadline;
                    if (group.Action is not (>= 53 and <= 57) || _clock < deadline)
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
                    if (!group.IsComplete(_clock, Arrived, gathering.PlayerGroupTravelDeadline))
                    {
                        continue;
                    }

                    if (WaitForPlayerEffort())
                    {
                        continue;
                    }

                    if (group.Action is 56 or 57 && HasManualPlayer(gathering))
                    {
                        // 5A3D70 and 5A6350 wait two seconds before resolving the break.
                        gathering.GroupResultAt ??= _clock + 2;
                        if (_clock < gathering.GroupResultAt)
                        {
                            continue;
                        }
                    }
                    if (group.Action == 61 && BeginGroupReply(gathering, group))
                    {
                        continue;
                    }

                    if (group.Action == 61)
                    {
                        _social.CompleteFriendIntroduction(group, Draw);
                    }
                    else if (group.Action <= 57)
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
                bool npcHomeStudy = gathering.Action == 31 && !HasManualPlayer(gathering);
                if (gathering.StudyStationPoses is null && !gathering.Seats.All(Arrived))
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

                if (npcHomeStudy || gathering.Action is not (>= 28 and <= 31))
                {
                    result = _social.ApplyPairedActivity(
                        gathering.Action,
                        gathering.Initiator,
                        gathering.Invitees[0],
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
                        Action = -1,
                        TargetSeat = null,
                        AboutSeat = null
                    };
                    routine.MotionAction = -1;
                    _actors.SetMotion(
                        seat,
                        routine.Stage != Stage.PendingRoute,
                        routine.Running,
                        animationRate: routine.AnimationRate * MovementScaleFor(seat));
                }
            }
            _gatherings.Remove(gathering);
            if (HasManualPlayer(gathering))
            {
                PlayerActivityFinished?.Invoke(
                    gathering.Action,
                    gathering.Initiator,
                    gathering.Invitees,
                    gathering.Group?.Action switch
                    {
                        61 or 62 => gathering.Invitees.Count > 0,
                        117 => gathering.Group.Encounters.Count > 0,
                        >= 53 and <= 60 when IsManualPlayer(gathering.Initiator) => gathering.PlayerGroupTravelDeadline.HasValue,
                        _ => gathering.Group is not null || !gathering.Failed,
                    },
                    result);
            }

            if (gathering.Group is { Action: 117, Encounters.Count: > 0 } encounterGroup)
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
                    gathering.Action is not (>= 20 and <= 23 or >= 53 and <= 55) || PlayerEffortRequested is null)
                {
                    return false;
                }

                if (!gathering.WaitingForChoice)
                {
                    gathering.WaitingForChoice = true;
                    PlayerEffortRequested.Invoke(gathering.Action, gathering.Initiator, gathering.Invitees[0]);
                }

                return true;
            }
        }
    }

    private bool CompleteNpcHomeStudy(Gathering gathering)
    {
        int home = 43 + _class.Roster[gathering.Initiator].Gender;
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
            gathering.StudyUntil = _clock + (10000 + Draw() % 50001) / 1000.0;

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

        Transform3D? anchor = returnFrom is { } room && _rooms.TryStationAnchor(room, 0, out var arrival) ? arrival : null;
        foreach (var (seat, pose) in station)
        {
            _actors.Move(seat, 39, anchor ?? pose);
        }

        gathering.StudyStationPoses = null;
    }

    private void WaitAtDestination(Routine routine)
    {
        routine.Stage = Stage.Gathering;
        _actors.SetMotion(
            routine.Seat,
            false,
            action: routine.Plan.Action,
            partner: routine.Gathering?.Partner(routine.Seat) ?? -1);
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
        bool leaving = !plan.TargetSeat.HasValue && plan.Room is 43 or 44;
        if (leaving)
        {
            destination = 39;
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
                routine.NextRoom,
                out routine.ExitFrame);

            return routine.ExitFrame is not null && QueueLeg(routine, Stage.Door, path);
        }

        if (plan.TargetSeat.HasValue)
        {
            var path = _rooms.PathInRoom(location.Room, start, targetPoint);
            if (path.Count == 0)
            {
                return false;
            }

            var points = path.ToArray();
            var previous = points.Length > 1 ? points[^2] : start;
            float length = FlatDistance(previous, points[^1]);
            float clearance = routine.FollowingPlayer ? 5.52f : ConversationSpacing;
            points[^1] = length > clearance
                ? previous.Lerp(points[^1], 1 - clearance / length) : previous;

            return QueueLeg(routine, Stage.Approach, points);
        }

        if (routine.TravelOnly)
        {
            Finish(routine);

            return true;
        }

        if (leaving)
        {
            return QueueLeg(routine, Stage.Departing, _rooms.PathToStationExit(start, plan.Room, 0));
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
            if (FlatDistance(start, goal) < 25)
            {
                continue;
            }

            var path = _rooms.PathInRoom(room, inward ?? start, goal);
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
        if (stage == Stage.Local || stage == Stage.Departing && routine.Plan.Room == 39 &&
            routine.Gathering is { Action: >= 28 and <= 30 or >= 58 and <= 60 })
        {
            routine.LocalDeadline = _clock + 25 + Draw() % 5001 / 1000.0;
        }
        else
        {
            routine.LocalDeadline = 0;
        }

        routine.AnimationRate = AnimationRate(routine);
        if (routine.ObservingFight)
        {
            InitializePublicFightObservationMotion(routine);
        }
        else if (UsesPublicContactPursuit(routine))
        {
            InitializePublicContactPursuit(routine);
        }
        else if (stage == Stage.Approach && routine.Stage != Stage.Approach && !routine.FollowingPlayer)
        {
            // 56FF40 initializes both state4 timers AFTER5754F0 locomotion setup.
            // A path refresh inside that state must retain the existing clocks.
            routine.ApproachFollowMilliseconds = 15000 + Draw() % 5001;
            routine.ApproachWaitMilliseconds = 20000 + Draw() % 10001;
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

        _actors.SetMotion(
            routine.Seat,
            true,
            routine.Running,
            routine.MotionAction,
            routine.Gathering?.Partner(routine.Seat) ?? -1,
            animationRate: routine.AnimationRate * MovementScaleFor(routine.Seat));

        return true;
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

        if (UpdateOrdinaryLink(routine))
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
                if (routine.Accepted && StartPairedActivity(routine))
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

                if (routine.Plan.Action is >= 108 and <= 110)
                {
                    _social.CompleteTraining(routine.Seat, routine.Plan.Action, Draw);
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
            TryTargetLocation(approached, out var currentTarget) && currentTarget.Room == location.Room &&
            location.Pose.Origin.DistanceTo(currentTarget.Pose.Origin) <= ConversationSpacing)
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
                _actors.Move(routine.Seat, routine.Plan.Room, location.Pose);
                if (routine.Gathering is not null)
                {
                    WaitAtDestination(routine);
                }
                else
                {
                    Finish(routine);
                }

                return;
            case Stage.Door:
                // 59D010 binds the invited NPC to the leader's movement controller.
                if (routine.Gathering is { Group: null } pair && routine.Seat != pair.Initiator &&
                    _actors.TryGetLocation(pair.Initiator, out var leader) && leader.Room == location.Room)
                {
                    _actors.SetMotion(
                        routine.Seat,
                        false,
                        action: routine.Plan.Action,
                        partner: pair.Initiator);

                    return;
                }
                if (_rooms.TryCrossing(
                    location.Room,
                    routine.NextRoom,
                    routine.ExitFrame!,
                    out var spawn,
                    out var inward))
                {
                    _actors.Move(routine.Seat, routine.NextRoom, spawn);
                    // 574B80 requests local1 immediately at the final room.
                    // Include the authored doorway entry in that same local
                    // route rather than delaying its timer behind another state.
                    if (routine.NextRoom == routine.Plan.Room && routine.Plan.TargetSeat is null &&
                        !routine.TravelOnly && routine.Gathering is null &&
                        routine.Plan.Action is -1 or 105 or >= 108 and <= 110)
                    {
                        if (PrepareLocalLeg(
                            routine,
                            routine.NextRoom,
                            spawn.Origin,
                            inward))
                        {
                            return;
                        }

                        routine.Stage = Stage.PendingRoute;
                        _actors.SetMotion(routine.Seat, false, action: routine.Plan.Action);

                        return;
                    }
                    if (inward is { } point && QueueLeg(routine, Stage.Entry, [point]))
                    {
                        return;
                    }

                    if (PrepareLeg(routine))
                    {
                        return;
                    }
                }
                break;
            case Stage.Entry:
                if (PrepareLeg(routine))
                {
                    return;
                }

                break;
            case Stage.Approach:
                if (routine.ObservingFight)
                {
                    routine.Points.Clear();
                    _actors.SetMotion(routine.Seat, false, partner: routine.Plan.TargetSeat ?? -1);

                    return;
                }
                if (routine.FollowingPlayer)
                {
                    routine.Stage = Stage.Following;
                    _actors.SetMotion(
                        routine.Seat,
                        false,
                        action: routine.Plan.Action,
                        partner: _class.PlayerSeat);

                    return;
                }
                if (UsesPublicContactPursuit(routine))
                {
                    if (!BeginContactOrActivity(routine))
                    {
                        EndMovement(routine);
                    }

                    return;
                }
                goto case Stage.Local;
            case Stage.Local:
                if (!routine.TravelOnly && BeginActivity(routine))
                {
                    return;
                }

                break;
        }
        EndMovement(routine);
    }

    private void AdvanceMotion(Routine routine, float delta)
    {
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
        if (routine.Stage == Stage.Approach && !routine.FollowingPlayer && routine.Plan.TargetSeat is { } target &&
            TryTargetLocation(target, out var partner) && partner.Room == location.Room &&
            location.Pose.Origin.DistanceTo(partner.Pose.Origin) <= ConversationSpacing)
        {
            routine.MotionPending = false;
            routine.MotionAdvanced = true;

            return;
        }
        float speed = CampusMotion.MovementSpeed(_class.Roster[routine.Seat], routine.Running, routine.AnimationRate);
        if (routine.FollowingPlayer)
        {
            var player = _playerLocation();
            if (player.Room == location.Room && FlatDistance(location.Pose.Origin, player.Pose.Origin) > 13)
            {
                speed = 2 * CampusMotion.MovementSpeed(_class.Roster[routine.Seat], false, routine.AnimationRate);
            }
        }
        routine.MotionPending = Move(
            routine,
            location.Room,
            location.Pose,
            delta * speed);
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
        while (routine.Points.TryPeek(out var point))
        {
            float length = FlatDistance(pose.Origin, point);
            if (length > 0.001f)
            {
                pose = Face(pose, point);
            }

            if (budget < length)
            {
                var position = pose.Origin.Lerp(point, budget / length);
                if (_rooms.TryFloorHeight(room, position, out float height))
                {
                    position.Y = height;
                }

                _actors.Move(routine.Seat, room, new Transform3D(pose.Basis, position));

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
        if (routine.Plan.Action == InternalConversation52Action)
        {
            return BeginNormalPublicConversation52(routine);
        }
        if (routine.Plan.Action == 34)
        {
            return BeginPublicFight(routine);
        }

        if (routine.Plan.Action is >= 39 and <= 43)
        {
            return BeginPublicRomance(routine);
        }

        if (routine.Plan.Action is >= 44 and <= 46)
        {
            return BeginPublicAffection(routine);
        }

        if (routine.Plan.Action is 84 or 85 or 86 or 91)
        {
            return BeginPublicAutomaticAlias(routine);
        }
        if (routine.Plan.Action is 63 or 64 or 65)
        {
            return BeginPublicConversationReaction(routine);
        }

        if (routine.Plan.Action is 33 or 35 or 37 or 50 or 83)
        {
            return BeginPublicReaction(routine);
        }

        if (routine.Plan.Action is 66 or 67)
        {
            return BeginEncounterInterruption(routine);
        }

        var plan = routine.Plan;
        if (!_actors.TryGetLocation(routine.Seat, out var actor))
        {
            return false;
        }

        if (!plan.TargetSeat.HasValue && routine.Gathering is null)
        {
            if (plan.Action == 105)
            {
                _actors.PrepareForPeriod(routine.Seat, actor.Room);
            }
            // 56E980 resolves solo training when local movement completes (or
            // times out), then requests idle0. There is no extra room dwell.
            if (plan.Action == 108 && actor.Room == 18 || plan.Action == 109 && actor.Room == 29 ||
                plan.Action == 110 && actor.Room == CampusSchedule.ClubRoom(routine.Seat, _class))
            {
                _social.CompleteTraining(routine.Seat, plan.Action, Draw);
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
            if (actor.Room != partner.Room || actor.Pose.Origin.DistanceTo(partner.Pose.Origin) > ConversationSpacing + 0.01f)
            {
                return PrepareLeg(routine);
            }

            if (plan.Action is 81 or 82)
            {
                if (SpecialNoticeRemovalRequested is null ||
                    !_social.CanPlanSpecialAttack(
                        plan.Action,
                        routine.Seat,
                        target,
                        _class.Weekday,
                        _period))
                {
                    return false;
                }

                var removals = _social.CompleteSpecialAttack(plan.Action, routine.Seat, target);
                Finish(routine);
                foreach (var removal in removals)
                {
                    SpecialNoticeRemovalRequested.Invoke(removal);
                }

                return true;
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
            if (plan.Action is >= 0 and <= 31 || CampusSocialState.IsEncounterConversation(plan.Action))
            {
                _social.CompletePublicMeetingContact(
                    routine.Seat,
                    target,
                    actor.Room,
                    Draw);
            }
            CampusSocialOutcome? outcome;
            if (CampusSocialState.IsEncounterConversation(plan.Action))
            {
                outcome = _social.ResolveConflict(
                    plan.Action,
                    routine.Seat,
                    target,
                    draw: Draw,
                    beforeEffects: QueueSpeech,
                    conversationRoom: actor.Room,
                    cycleDay: _class.CycleDay,
                    roomOccupants: RoomOccupants(actor.Room));
                routine.EncounterOutcome = outcome;
            }
            else if (plan.Action == 41)
            {
                outcome = _social.ResolveRomance(
                    41,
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

            routine.Accepted = outcome.Response == 1;
            // The selector at 456A10 admits these ordinary actions to paired refusal clip group 12.
            routine.RefusalGesture = outcome.Response == 0 &&
                plan.Action is >= 4 and <= 9 or >= 11 and <= 13 or >= 15 and <= 22 or >= 24 and <= 26;
            _actors.Move(routine.Seat, actor.Room, Face(actor.Pose, partner.Pose.Origin));
            _actors.Move(target, partner.Room, Face(partner.Pose, actor.Pose.Origin));
            _actors.SetMotion(
                target,
                false,
                action: plan.Action,
                partner: routine.Seat);
        }
        routine.Stage = Stage.Acting;
        _actors.SetMotion(
            routine.Seat,
            false,
            action: plan.Action,
            partner: plan.TargetSeat ?? -1);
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
        StartGathering(new Gathering(
            plan.Action,
            routine.Seat,
            destination,
            [target],
            null));

        return true;
    }

    private static bool IsPairedActivity(int action)
    {
        return action is >= 15 and <= 31;
    }

    private bool TryTargetLocation(int seat, out (int Room, Transform3D Pose) location)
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
        // 43E390 plays contiguous original variants from 00. 43EBE0 adds a second after the final line.
        while (routine.Speech.TryPeek(out var line))
        {
            if (line.Load(routine.VoiceVariant++) is { } stream && stream.GetLength() > 0)
            {
                routine.Until = _clock + stream.GetLength();
                if (_actors.TryGetLocation(line.Seat, out var speaker))
                {
                    SpeechStarted?.Invoke(line.Seat, speaker.Room, stream);
                }

                return;
            }
            routine.Speech.Dequeue();
            routine.VoiceVariant = 0;
        }
        if (routine.RefusalGesture && routine.Plan.TargetSeat is { } target)
        {
            // 43EC40 starts the original two refusal clips after the last voice variant.
            _actors.SetMotion(
                routine.Seat,
                false,
                action: routine.Plan.Action,
                partner: target,
                gesture: CampusGesture.RefusalFirst);
            _actors.SetMotion(
                target,
                false,
                action: routine.Plan.Action,
                partner: routine.Seat,
                gesture: CampusGesture.RefusalSecond);
        }
        routine.Until = _clock + ConversationEndDelay;
    }

    private void Finish(Routine routine)
    {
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

        bool suppressIdleTurn = routine.FollowingPlayer || routine.Plan.TargetSeat.HasValue &&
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
        if (plan.Room is 43 or 44 && !plan.TargetSeat.HasValue)
        {
            return room != 39;
        }

        if (action == 48)
        {
            return _rooms.GetRoute(room, plan.Room).Count > 2;
        }

        if (action is 81 or 82)
        {
            return false;
        }

        if (action >= 0)
        {
            return true;
        }

        if (seat == ClassSaves.SeatCount - 1)
        {
            return false;
        }

        int offset = _actors.TryGetLocation(ClassSaves.SeatCount - 1, out var teacher) && teacher.Room == room ? 30 : 0;
        int roll = Draw() % 100;

        // AA2Play 0x575e10 mood and teacher adjustment for action -1.
        return _social.Mood(seat) switch
        {
            0 or 6 => roll < 60 - offset,
            1 => roll < 20 - offset,
            2 => roll < 40 - offset,
            3 => roll < 80 - offset,
            7 or 8 => roll > 40 - offset,
            _ => false,
        };
    }

    private float AnimationRate(Routine routine)
    {
        // 56C6A0's PC-identity branch precedes all NPC action/mood/teacher
        // logic, including while auto-PC uses the shared planner.
        if (routine.Seat == _class.PlayerSeat)
        {
            return CampusMotion.PlayerAnimationRate(_class.Roster[routine.Seat]);
        }
        // 56C6A0 supplies the same scalar to locomotion and 5589D0 animation advancement.
        float teacher = routine.Seat == ClassSaves.SeatCount - 1 ? 1.5f : 1;
        float trait = _social.HasTrait(routine.Seat, 38) ? 3 : 1;
        int? selectedPartner = routine.Plan.Action == 107 ? routine.OrdinaryLink?.ControllerTarget : routine.Plan.TargetSeat;
        float bonus = selectedPartner is { } partner &&
            (_social.RelationshipLevel(routine.Seat, partner, 0) == 0 ||
             _social.RelationshipLevel(routine.Seat, partner, 1) == 0) ? 0.2f : 0;
        if (routine.Plan.Action is 81 or 82)
        {
            return (bonus + 0.7f) * teacher;
        }

        if (routine.Plan.Action == 48 && _actors.TryGetLocation(routine.Seat, out var location))
        {
            int count = _rooms.GetRoute(location.Room, routine.Plan.Room).Count;

            return (bonus + (count > 2 ? 1.8f : count == 2 ? 1.3f : count == 1 ? 1.4f : 1)) * teacher * trait;
        }
        if (routine.Plan.Action != -1)
        {
            return (bonus + 1) * teacher * trait;
        }

        _ = Draw(); // 56C8CE consumes a draw even though its result is overwritten.
        int mood = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? 6 : _social.Mood(routine.Seat);
        float[] moodSpeed = [1.3f, 0.7f, 1.2f, 1.5f, 0.6f, 0.8f, 1, 1.1f, 0.9f];

        return (bonus + ((uint)mood < moodSpeed.Length ? moodSpeed[mood] : 1)) * teacher * trait;
    }

    private float MovementScaleFor(int seat)
    {
        return seat == _class.PlayerSeat ? 1 : _movementScale;
    }

    private static float FlatDistance(Vector3 from, Vector3 to)
    {
        return new Vector2(to.X - from.X, to.Z - from.Z).Length();
    }

    private static Transform3D Face(Transform3D pose, Vector3 target)
    {
        var offset = target - pose.Origin;

        return offset.X != 0 || offset.Z != 0
            ? new Transform3D(new Basis(Vector3.Up, Mathf.Atan2(offset.X, offset.Z)), pose.Origin) : pose;
    }

    private int Draw()
    {
        if (_sharedDraw is not null)
        {
            return _sharedDraw();
        }

        _random = unchecked(_random * 0x343fdu + 0x269ec3u);

        return (int)((_random >> 16) & 0x7fff);
    }
}
