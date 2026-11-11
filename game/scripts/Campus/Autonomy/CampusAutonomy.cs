using Godot;

internal sealed partial class CampusAutonomy
{
    private const float ConversationSpacing = CampusMotion.ConversationDistance;
    private const double PlanningInterval = 0.25;
    private const double ConversationEndDelay = 1;
    private const int RouteRetries = 4;

    private enum Stage { Door, Entry, Approach, Local, Acting, Gathering, PlayerPrompt, HoldingMeeting, Following }

    private sealed record Gathering(int Action, int Initiator, int Room, IReadOnlyList<int> Invitees, CampusGroupTask? Group)
    {
        internal IEnumerable<int> Seats => Invitees.Prepend(Initiator);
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

        internal int Partner(int seat) => Group is not null ? -1 :
            seat == Initiator ? Invitees[0] : Initiator;

        internal bool Includes(int seat) => seat == Initiator || Invitees.Contains(seat);
    }

    private sealed class Routine(int seat, NpcPlan plan, bool running)
    {
        internal readonly int Seat = seat;
        internal readonly NpcPlan Plan = plan;
        internal readonly bool Running = running;
        internal float AnimationRate = 1;
        internal readonly Queue<Vector3> Points = [];
        internal int MotionAction = plan.Action;
        internal Stage Stage;
        internal int NextRoom;
        internal string? ExitFrame;
        internal double Until;
        internal Gathering? Gathering;
        internal readonly Queue<CampusSpeechLine> Speech = [];
        internal int VoiceVariant;
        internal bool Accepted;
        internal CampusSocialOutcome? EncounterOutcome;
        internal (int Room, Transform3D Initiator, Transform3D Recipient)? TouchPoses;
        internal bool RefusalGesture;
        internal bool TravelOnly;
        internal int? MeetingRequester;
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
    private double _clock;
    private double _nextPlan;
    private SchoolPeriod _period;
    private float _movementScale = 1;

    internal CampusAutonomy(ClassData details, CampusPopulation actors, CampusRoomView rooms, CampusSocialState social,
        uint seed, Func<(int Room, Transform3D Pose)> playerLocation, Func<int, bool> playerArrived)
    {
        _class = details;
        _actors = actors;
        _rooms = rooms;
        _social = social;
        _playerLocation = playerLocation;
        _playerArrived = playerArrived;
        _random = seed;
        _planner = new NpcPlanner(Draw, _visitedClassroom.Contains);
        Reset();
    }

    internal event Action<int, int, AudioStream>? SpeechStarted;
    internal event Action<int, int, IReadOnlyList<int>, bool, int?>? PlayerActivityFinished;
    internal event Action<int, int, int>? PlayerEffortRequested;
    internal event Action<int, string, AudioStream?>? PlayerGroupLineStarted;
    internal event Action<IReadOnlyList<CampusEncounterRequest>>? EncountersReady;
    internal Func<int, NpcPlan, bool>? PlayerPrompt { get; set; }

    internal bool CanStartPlayerActivity(int partner) =>
        !_gatherings.Any(gathering => gathering.Includes(partner) || gathering.Includes(_class.PlayerSeat));

    private Routine? ActiveConversation(int seat) => _routines.Values.FirstOrDefault(routine =>
        routine.Stage == Stage.Acting && routine.Plan.TargetSeat is { } partner &&
        (routine.Seat == seat || partner == seat));

    internal bool HasConversationPartner(int seat) => ActiveConversation(seat) is not null;

    internal bool CanStartPlayerConversation(int seat) => CanStartPlayerActivity(seat) && !HasConversationPartner(seat);

    internal int? InterruptiblePartner(int seat, int room)
    {
        if (ActiveConversation(seat) is not { } routine || !CanStartPlayerActivity(seat) ||
            CampusSocialState.IsEncounterConversation(routine.Plan.Action))
            return null;

        int partner = routine.Seat == seat ? routine.Plan.TargetSeat!.Value : routine.Seat;
        return partner != _class.PlayerSeat && CanStartPlayerActivity(partner) &&
            _actors.TryGetLocation(partner, out var location) && location.Room == room ? partner : null;
    }

    internal void CompleteInterruption(int seat, int partner)
    {
        if (ActiveConversation(seat) is { } routine &&
            (routine.Seat == partner || routine.Plan.TargetSeat == partner))
            Finish(routine);
    }

    internal void ReleasePlayerPrompt(int seat)
    {
        if (_routines.TryGetValue(seat, out var routine) && routine.Stage == Stage.PlayerPrompt)
            Finish(routine);
    }

    internal void StartPlayerActivity(CampusSocialOutcome outcome, int destination)
    {
        int player = _class.PlayerSeat;
        int partner = outcome.InitiatorSeat == player ? outcome.RecipientSeat : outcome.InitiatorSeat;
        InterruptForPlayer(partner);
        StartGathering(new Gathering(outcome.Action, outcome.InitiatorSeat, destination, [outcome.RecipientSeat], null));
    }

    internal void ChooseEffort(int choice)
    {
        var gathering = _gatherings.FirstOrDefault(task => task.Includes(_class.PlayerSeat) && task.WaitingForChoice);
        if (gathering is not null)
            gathering.PlayerChoice = choice;
    }

    internal void CancelPlayerActivity()
    {
        var gathering = _gatherings.FirstOrDefault(task => task.Includes(_class.PlayerSeat));
        if (gathering is null)
            return;
        foreach (int seat in gathering.Seats)
            if (_routines.TryGetValue(seat, out var routine))
                Finish(routine);
        _gatherings.Remove(gathering);
        PlayerActivityFinished?.Invoke(gathering.Action, gathering.Initiator, gathering.Invitees, false, null);
    }

    // Destinations for the original With and WithNonChat tasks (59CCE0).
    internal int PairDestination(int action, int initiator, int room) => action switch
    {
        >= 15 and <= 19 => room,
        20 => 18,
        21 => 29,
        22 => SchoolSchedule.ClubRoom(initiator, _class),
        23 => room,
        24 => 19,
        25 => 22,
        26 => 25,
        27 => 39,
        >= 28 and <= 31 => 39,
        _ => -1,
    };

    internal void Reset()
    {
        ReleaseEncounter();
        ReleaseDoorFollower();
        foreach (var gathering in _gatherings)
            RestoreHomeStudyParticipants(gathering);
        foreach (var routine in _routines.Values)
            RestoreNpcTouch(routine);
        _routines.Clear();
        _gatherings.Clear();
        _ready.Clear();
        foreach (int seat in _actors.Seats)
        {
            _ready[seat] = _clock + IdleDelay();
            _actors.SetMotion(seat, false);
        }
        _nextPlan = _clock;
        _social.BeginPeriod();
    }

    internal void Update(double delta, SchoolPeriod period, float movementScale, int playerRoom)
    {
        // 55BA10 latches classroom entry until the daily reset in 519FD0.
        foreach (int seat in _actors.Seats)
            if (_actors.TryGetLocation(seat, out var location) && location.Room == 19)
                _visitedClassroom.Add(seat);
        if (!SchoolSchedule.IsFreeTime(period) || delta <= 0)
            return;
        _period = period;
        _movementScale = movementScale;
        _clock += delta;
        foreach (int observer in _actors.Seats)
            _encounterObservationTime[observer] = Math.Min(10, _encounterObservationTime.GetValueOrDefault(observer) + delta);
        foreach (var routine in _routines.Values.ToArray())
            if (_routines.GetValueOrDefault(routine.Seat) == routine)
                UpdateRoutine(routine, (float)delta * movementScale);
        CompleteGatherings();
        if (_clock < _nextPlan)
            return;
        _nextPlan = _clock + PlanningInterval;

        var busy = new HashSet<int>(_routines.Keys);
        busy.UnionWith(_encounterParticipants);
        foreach (var routine in _routines.Values)
            if (!routine.FollowingPlayer && routine.Plan.TargetSeat is { } target)
                busy.Add(target);
        if (_gatherings.Any(gathering => gathering.Includes(_class.PlayerSeat)))
            busy.Add(_class.PlayerSeat);
        var subjects = new List<NpcCandidate>();
        foreach (int seat in _actors.Seats)
            if (_actors.TryGetLocation(seat, out var location))
                subjects.Add(new(seat, location.Room));
        int player = _class.PlayerSeat;
        if (playerRoom is >= 0 and < 40 && _class.Roster.ContainsKey(player))
            subjects.Add(new(player, playerRoom));
        var order = _actors.Seats.Order().ToArray();
        // The native scheduler shuffles the roster before planning and applies each result in that order.
        for (int index = 1; index < order.Length; index++)
        {
            int swap = Draw() % (index + 1);
            (order[index], order[swap]) = (order[swap], order[index]);
        }
        foreach (int seat in order)
        {
            // An unoccupied wanderer can notice a pair without first finishing
            // its walk (553220 excludes paired state 7, not locomotion).
            if (_routines.TryGetValue(seat, out var wandering) && wandering.Plan.Action == -1 &&
                !wandering.Plan.TargetSeat.HasValue &&
                wandering.Stage is Stage.Door or Stage.Entry or Stage.Local && PlanEncounterObservation(seat, busy))
                continue;
            if (busy.Contains(seat) || _clock < _ready.GetValueOrDefault(seat) ||
                !_actors.TryGetLocation(seat, out var location))
                continue;
            if (location.Room is 43 or 44)
                continue;
            if (PlanEncounterObservation(seat, busy))
                continue;
            if (StartMeeting(seat))
                busy.Add(seat);
            else if (Plan(seat, location.Room, period, subjects, busy))
                break;
        }
    }

    private bool Plan(int seat, int room, SchoolPeriod period, List<NpcCandidate> subjects, HashSet<int> busy)
    {
        var candidates = subjects.Where(candidate => candidate.Seat != seat &&
            (candidate.Seat != _class.PlayerSeat || PlayerPrompt is not null) &&
            !busy.Contains(candidate.Seat)).ToList();

        for (int attempt = 0; attempt < RouteRetries; attempt++)
        {
            var plan = _planner.Plan(seat, room, period, _class, candidates, _social, attempt, subjects);
            if (CampusGroupRules.Supports(plan.Action))
            {
                int player = _class.PlayerSeat;
                bool canAskPlayer = OpenIncomingGroup is not null && CanAskPlayerToJoinGroup?.Invoke(room) == true &&
                    !CampusSocialRules.AdditionalFlag("pc_auto_mode") &&
                    !CampusSocialRules.AdditionalFlag("disable_npc_to_pc_action");
                var task = canAskPlayer
                    ? _groupRules.BeginIncoming(plan.Action, seat, room, _class, period, candidates, _social, Draw, _clock, plan.AboutSeat)
                    : _groupRules.Begin(plan.Action, seat, room, _class, period, candidates, _social, Draw, _clock, plan.AboutSeat);
                if (task is { } group)
                {
                    if (group.Participants.Contains(player) && OpenIncomingGroup is { } open)
                    {
                        _social.RecordIncomingFriendIntroduction(group);
                        open(group);
                        return true;
                    }
                    var gathering = new Gathering(group.Action, group.Initiator, group.Room, group.Participants, group);
                    StartGathering(gathering);
                    busy.UnionWith(gathering.Seats);
                }
                else
                    _ready[seat] = _clock + IdleDelay();
                return false;
            }
            var routine = new Routine(seat, plan, ShouldRun(seat, room, plan));
            if (PrepareLeg(routine))
            {
                _routines.Add(seat, routine);
                busy.Add(seat);
                if (plan.TargetSeat is { } target)
                    busy.Add(target);
                return false;
            }
            if (plan.TargetSeat is { } unreachable)
                candidates.RemoveAll(candidate => candidate.Seat == unreachable);
        }
        _ready[seat] = _clock + IdleDelay();
        return false;
    }

    private void StartGathering(Gathering gathering)
    {
        _gatherings.Add(gathering);
        if (gathering.Group is { Action: >= 53 and <= 60 } proposal && proposal.Initiator == _class.PlayerSeat)
            BeginPlayerGroupProposal(gathering, proposal);
        if (gathering.Group is { Action: 61 or 62 } group)
        {
            if (gathering.Includes(_class.PlayerSeat) && !group.PlayerResponded)
                PlayGroupSpeech(gathering, group.Initiator, group.Action == 61 ? 47 : 48, group.SubjectSeat);
            _social.BeginSocialGathering(group, Draw);
            gathering.WaitingToGather = group.Action == 62;
        }
        var plan = new NpcPlan(gathering.Action, null, gathering.Room);
        foreach (int seat in gathering.Seats)
        {
            if (seat == _class.PlayerSeat)
                continue;
            // 59CCE0 assigns the group's action and destination before 575E10
            // selects locomotion. Group travel must use that same gait rule.
            int room = _actors.TryGetLocation(seat, out var location) ? location.Room : gathering.Room;
            var routine = new Routine(seat, plan, ShouldRun(seat, room, plan)) { Gathering = gathering };
            _routines[seat] = routine;
            if (gathering.WaitingToGather || gathering.WaitingForPlayerGroupProposal)
                WaitAtDestination(routine);
            else
                PrepareGatheringLeg(routine, gathering);
        }
    }

    private void PrepareGatheringLeg(Routine routine, Gathering gathering)
    {
        if (PrepareLeg(routine))
            return;
        gathering.Failed = true;
        WaitAtDestination(routine);
    }

    private void CompleteGatherings()
    {
        foreach (var gathering in _gatherings.ToArray())
        {
            int? result = null;
            if (gathering.Group is { } group)
            {
                if (_clock < gathering.GroupSpeechUntil)
                    continue;
                if (gathering.WaitingForPlayerGroupProposal && !AdvancePlayerGroupProposal(gathering, group))
                    continue;
                bool playerGroupEnded = group.Initiator == _class.PlayerSeat &&
                    group.Action is >= 53 and <= 60 && !gathering.PlayerGroupTravelDeadline.HasValue;
                if (!playerGroupEnded && gathering.Includes(_class.PlayerSeat) &&
                    !gathering.PlayerTravelExpired && !Arrived(_class.PlayerSeat))
                {
                    double deadline = gathering.PlayerGroupTravelDeadline ?? group.Deadline;
                    if (group.Action is not (>= 53 and <= 57) || _clock < deadline)
                        continue;
                    gathering.PlayerTravelExpired = true;
                    PlayerGroupTravelExpired?.Invoke();
                }
                if (gathering.WaitingToGather)
                {
                    // 5A5440 assigns the group room through 59CCE0 after the second voice line.
                    if (BeginGroupReply(gathering, group))
                        continue;
                    gathering.WaitingToGather = false;
                    foreach (int participant in gathering.Invitees)
                        if (_routines.TryGetValue(participant, out var invitee))
                            PrepareGatheringLeg(invitee, gathering);
                }
                if (!playerGroupEnded)
                {
                    if (!group.IsComplete(_clock, Arrived, gathering.PlayerGroupTravelDeadline))
                        continue;
                    if (WaitForPlayerEffort())
                        continue;
                    if (group.Action is 56 or 57 && gathering.Includes(_class.PlayerSeat))
                    {
                        // 5A3D70 and 5A6350 wait two seconds before resolving the break.
                        gathering.GroupResultAt ??= _clock + 2;
                        if (_clock < gathering.GroupResultAt)
                            continue;
                    }
                    if (group.Action == 61 && BeginGroupReply(gathering, group))
                        continue;
                    if (group.Action == 61)
                        _social.CompleteFriendIntroduction(group, Draw);
                    else if (group.Action <= 57)
                    result = _social.ApplyGroup(group.Action, group.Initiator, group.Participants, Draw, gathering.PlayerChoice,
                        contactsApplied: group.PlayerResponded);
                }
            }
            else if (!gathering.Failed)
            {
                bool npcHomeStudy = gathering.Action == 31 && !gathering.Includes(_class.PlayerSeat);
                if (gathering.StudyStationPoses is null && !gathering.Seats.All(Arrived))
                    continue;
                if (npcHomeStudy && !CompleteNpcHomeStudy(gathering))
                    continue;
                if (WaitForPlayerEffort())
                    continue;
                if (npcHomeStudy || gathering.Action is not (>= 28 and <= 31))
                    result = _social.ApplyPairedActivity(gathering.Action, gathering.Initiator, gathering.Invitees[0], Draw, gathering.PlayerChoice);
            }
            foreach (int seat in gathering.Seats)
            {
                if (seat == _class.PlayerSeat)
                    continue;
                var routine = _routines[seat];
                routine.Gathering = null;
                if (routine.Stage == Stage.Gathering)
                    Finish(routine);
                else
                {
                    routine.MotionAction = -1;
                    _actors.SetMotion(seat, true, routine.Running,
                        animationRate: routine.AnimationRate * _movementScale);
                }
            }
            _gatherings.Remove(gathering);
            if (gathering.Includes(_class.PlayerSeat))
                PlayerActivityFinished?.Invoke(gathering.Action, gathering.Initiator,
                    gathering.Invitees, gathering.Group?.Action switch
                    {
                        61 or 62 => gathering.Invitees.Count > 0,
                        117 => gathering.Group.Encounters.Count > 0,
                        >= 53 and <= 60 when gathering.Initiator == _class.PlayerSeat => gathering.PlayerGroupTravelDeadline.HasValue,
                        _ => gathering.Group is not null || !gathering.Failed,
                    }, result);
            if (gathering.Group is { Action: 117, Encounters.Count: > 0 } encounterGroup)
                EncountersReady?.Invoke(encounterGroup.Encounters);

            bool Arrived(int seat) => seat == _class.PlayerSeat
                ? _playerArrived(gathering.Room)
                : _actors.TryGetLocation(seat, out var location) && location.Room == gathering.Room &&
                    (seat != gathering.Initiator && !gathering.Includes(_class.PlayerSeat) ||
                        _routines[seat].Stage == Stage.Gathering);

            bool WaitForPlayerEffort()
            {
                if (!gathering.Includes(_class.PlayerSeat) || gathering.PlayerChoice.HasValue ||
                    gathering.Action is not (>= 20 and <= 23 or >= 53 and <= 55) || PlayerEffortRequested is null)
                    return false;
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
            gathering.StudyStationPoses = gathering.Seats.Select(seat =>
            {
                _actors.TryGetLocation(seat, out var location);
                _actors.Move(seat, home, location.Pose);
                return (seat, location.Pose);
            }).ToArray();
            gathering.StudyUntil = _clock + (10000 + Draw() % 50001) / 1000.0;
            return false;
        }
        if (_clock < gathering.StudyUntil)
            return false;
        RestoreHomeStudyParticipants(gathering, home);
        return true;
    }

    private void RestoreHomeStudyParticipants(Gathering gathering, int? returnFrom = null)
    {
        if (gathering.StudyStationPoses is not { } station)
            return;
        Transform3D? anchor = returnFrom is { } room && _rooms.TryStationAnchor(room, 0, out var arrival) ? arrival : null;
        foreach (var (seat, pose) in station)
            _actors.Move(seat, 39, anchor ?? pose);
        gathering.StudyStationPoses = null;
    }

    private void WaitAtDestination(Routine routine)
    {
        routine.Stage = Stage.Gathering;
        _actors.SetMotion(routine.Seat, false, action: routine.Plan.Action,
            partner: routine.Gathering?.Partner(routine.Seat) ?? -1);
    }

    private bool PrepareLeg(Routine routine)
    {
        if (!_actors.TryGetLocation(routine.Seat, out var location))
            return false;
        var plan = routine.Plan;
        routine.AnimationRate = AnimationRate(routine);
        int destination = plan.Room;
        Vector3 targetPoint = default;
        if (plan.TargetSeat is { } target)
        {
            if (!TryTargetLocation(target, out var targetLocation))
                return false;
            destination = targetLocation.Room;
            targetPoint = targetLocation.Pose.Origin;
        }

        var start = location.Pose.Origin;
        if (location.Room != destination)
        {
            var route = _rooms.GetRoute(location.Room, destination);
            if (route.Count < 2)
                return false;
            routine.NextRoom = route[1];
            var path = _rooms.PathToDoor(location.Room, start, routine.NextRoom, out routine.ExitFrame);
            return routine.ExitFrame is not null && Queue(routine, Stage.Door, path);
        }

        if (plan.TargetSeat.HasValue)
        {
            var path = _rooms.PathInRoom(location.Room, start, targetPoint);
            if (path.Count == 0)
                return false;
            var points = path.ToArray();
            var previous = points.Length > 1 ? points[^2] : start;
            float length = FlatDistance(previous, points[^1]);
            float clearance = routine.FollowingPlayer ? 5.52f : ConversationSpacing;
            points[^1] = length > clearance
                ? previous.Lerp(points[^1], 1 - clearance / length) : previous;
            return Queue(routine, Stage.Approach, points);
        }

        if (routine.TravelOnly)
        {
            if (routine.MeetingRequester.HasValue)
            {
                routine.Stage = Stage.HoldingMeeting;
                _actors.SetMotion(routine.Seat, false, action: routine.Plan.Action);
            }
            else
                Finish(routine);
            return true;
        }

        if (routine.Gathering is not null)
        {
            WaitAtDestination(routine);
            return true;
        }
        if (IsPairedActivity(plan.Action) || CampusGroupRules.Supports(plan.Action))
            return false;

        var anchors = _actors.WalkableAnchors(location.Room);
        if (anchors.Count == 0)
            return false;
        int first = Draw() % anchors.Count;
        for (int index = 0; index < anchors.Count; index++)
        {
            var goal = anchors[(first + index) % anchors.Count].Origin;
            if (FlatDistance(start, goal) < 25)
                continue;
            var path = _rooms.PathInRoom(location.Room, start, goal);
            if (Queue(routine, Stage.Local, path))
                return true;
        }
        return false;
    }

    private bool Queue(Routine routine, Stage stage, IReadOnlyList<Vector3> points)
    {
        if (points.Count == 0)
            return false;
        routine.Stage = stage;
        foreach (var point in points)
            routine.Points.Enqueue(point);
        _actors.SetMotion(routine.Seat, true, routine.Running, routine.MotionAction,
            routine.Gathering?.Partner(routine.Seat) ?? -1, animationRate: routine.AnimationRate * _movementScale);
        return true;
    }

    private void UpdateRoutine(Routine routine, float delta)
    {
        if (routine.Stage is Stage.Gathering or Stage.PlayerPrompt)
            return;
        if (routine.Stage == Stage.HoldingMeeting)
        {
            if (!_social.PendingMeetings(routine.Seat).Contains((routine.MeetingRequester!.Value, routine.Plan.Room)))
                Finish(routine);
            return;
        }
        if (routine.FollowingPlayer && UpdateFollower(routine))
            return;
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
                    return;
                if (FinishNpcEncounterConversation(routine))
                    return;
                if (routine.Plan.Action is >= 108 and <= 110)
                    _social.CompleteTraining(routine.Seat, routine.Plan.Action, Draw);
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
        if (routine.Stage == Stage.Approach && !routine.FollowingPlayer && routine.Plan.TargetSeat is { } approached &&
            TryTargetLocation(approached, out var currentTarget) && currentTarget.Room == location.Room &&
            location.Pose.Origin.DistanceTo(currentTarget.Pose.Origin) <= ConversationSpacing)
        {
            routine.Points.Clear();
            if (!BeginActivity(routine))
                EndMovement(routine);
            return;
        }
        float speed = CampusMotion.MovementSpeed(_class.Roster[routine.Seat], routine.Running, routine.AnimationRate);
        if (routine.FollowingPlayer)
        {
            var player = _playerLocation();
            if (player.Room == location.Room && FlatDistance(location.Pose.Origin, player.Pose.Origin) > 13)
                speed = 2 * CampusMotion.MovementSpeed(_class.Roster[routine.Seat], false, routine.AnimationRate);
        }
        if (Move(routine, location.Room, location.Pose, delta * speed))
            return;

        switch (routine.Stage)
        {
            case Stage.Door:
                // 59D010 binds the invited NPC to the leader's movement controller.
                if (routine.Gathering is { Group: null } pair && routine.Seat != pair.Initiator &&
                    _actors.TryGetLocation(pair.Initiator, out var leader) && leader.Room == location.Room)
                {
                    _actors.SetMotion(routine.Seat, false, action: routine.Plan.Action, partner: pair.Initiator);
                    return;
                }
                if (_rooms.TryCrossing(location.Room, routine.NextRoom, routine.ExitFrame!, out var spawn, out var inward))
                {
                    _actors.Move(routine.Seat, routine.NextRoom, spawn);
                    if (routine.NextRoom == 19)
                        _visitedClassroom.Add(routine.Seat);
                    if (inward is { } point && Queue(routine, Stage.Entry, [point]))
                        return;
                    if (PrepareLeg(routine))
                        return;
                }
                break;
            case Stage.Entry:
                if (PrepareLeg(routine))
                    return;
                break;
            case Stage.Approach:
                if (routine.FollowingPlayer)
                {
                    routine.Stage = Stage.Following;
                    _actors.SetMotion(routine.Seat, false, action: routine.Plan.Action, partner: _class.PlayerSeat);
                    return;
                }
                goto case Stage.Local;
            case Stage.Local:
                if (!routine.TravelOnly && BeginActivity(routine))
                    return;
                break;
        }
        EndMovement(routine);
    }

    private void EndMovement(Routine routine)
    {
        if (routine.Gathering is { } gathering)
        {
            gathering.Failed = true;
            WaitAtDestination(routine);
        }
        else
            Finish(routine);
    }

    private bool Move(Routine routine, int room, Transform3D pose, float budget)
    {
        while (routine.Points.TryPeek(out var point))
        {
            float length = FlatDistance(pose.Origin, point);
            if (length > 0.001f)
                pose = Face(pose, point);
            if (budget < length)
            {
                var position = pose.Origin.Lerp(point, budget / length);
                if (_rooms.TryFloorHeight(room, position, out float height))
                    position.Y = height;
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
        if (routine.Plan.Action is 66 or 67)
            return BeginEncounterInterruption(routine);
        var plan = routine.Plan;
        if (!_actors.TryGetLocation(routine.Seat, out var actor))
            return false;
        if (plan.TargetSeat is { } target)
        {
            if (HasConversationPartner(routine.Seat) || HasConversationPartner(target))
                return false;
            if (!TryTargetLocation(target, out var partner))
                return false;
            // 559330 recomputes distance against the target's current pose before the transition.
            if (actor.Room != partner.Room || actor.Pose.Origin.DistanceTo(partner.Pose.Origin) > ConversationSpacing + 0.01f)
                return PrepareLeg(routine);
            if (plan.Action is 81 or 82)
            {
                if (SpecialNoticeRemovalRequested is null ||
                    !_social.CanPlanSpecialAttack(plan.Action, routine.Seat, target, _class.Weekday, _period))
                    return false;
                var removals = _social.CompleteSpecialAttack(plan.Action, routine.Seat, target);
                Finish(routine);
                foreach (var removal in removals)
                    SpecialNoticeRemovalRequested.Invoke(removal);
                return true;
            }
            if (target == _class.PlayerSeat)
            {
                if (PlayerPrompt?.Invoke(routine.Seat, plan) != true)
                    return false;
                routine.Stage = Stage.PlayerPrompt;
                _actors.SetMotion(routine.Seat, false, action: plan.Action, partner: target);
                return true;
            }
            CampusSocialOutcome? outcome;
            if (CampusSocialState.IsEncounterConversation(plan.Action))
            {
                outcome = _social.ResolveConflict(plan.Action, routine.Seat, target, draw: Draw, beforeEffects: QueueSpeech,
                    conversationRoom: actor.Room, cycleDay: _class.CycleDay, roomOccupants: RoomOccupants(actor.Room));
                routine.EncounterOutcome = outcome;
            }
            else if (plan.Action == 41)
                outcome = _social.ResolveRomance(41, routine.Seat, target, _class, actor.Room,
                    draw: Draw, beforeEffects: QueueSpeech);
            else
                outcome = plan.AboutSeat is { } about
                    ? _social.ResolveAbout(plan.Action, routine.Seat, target, about, Draw, QueueSpeech)
                    : _social.ResolveNpcConversation(plan.Action, routine.Seat, target, _class, _period, Draw, QueueSpeech);
            if (outcome is null)
                return false;
            routine.Accepted = outcome.Response == 1;
            // The selector at 456A10 admits these ordinary actions to paired refusal clip group 12.
            routine.RefusalGesture = outcome.Response == 0 &&
                plan.Action is >= 4 and <= 9 or >= 11 and <= 13 or >= 15 and <= 22 or >= 24 and <= 26;
            _actors.Move(routine.Seat, actor.Room, Face(actor.Pose, partner.Pose.Origin));
            _actors.Move(target, partner.Room, Face(partner.Pose, actor.Pose.Origin));
            _actors.SetMotion(target, false, action: plan.Action, partner: routine.Seat);
        }
        routine.Stage = Stage.Acting;
        _actors.SetMotion(routine.Seat, false, action: plan.Action, partner: plan.TargetSeat ?? -1);
        if (plan.TargetSeat.HasValue)
            PlayNextLine(routine);
        else
            // Native movement state 1 sets a 25–30 second room dwell.
            routine.Until = _clock + 25 + (Draw() % 5001) / 1000.0;
        return true;

        void QueueSpeech(CampusSocialOutcome outcome)
        {
            foreach (var line in _lowTalk.Select(outcome, _class, _social))
                routine.Speech.Enqueue(line);
        }
    }

    private bool StartPairedActivity(Routine routine)
    {
        var plan = routine.Plan;
        if (!IsPairedActivity(plan.Action) || plan.TargetSeat is not { } target ||
            !_actors.TryGetLocation(routine.Seat, out var actor))
            return false;

        // NPC-only WithNonChat actions use 59CCE0 for the destination and 5ACF80 for arrival.
        int destination = PairDestination(plan.Action, routine.Seat, actor.Room);
        StartGathering(new Gathering(plan.Action, routine.Seat, destination, [target], null));
        return true;
    }

    private static bool IsPairedActivity(int action) => action is >= 15 and <= 31;

    private bool TryTargetLocation(int seat, out (int Room, Transform3D Pose) location)
    {
        if (seat != _class.PlayerSeat)
            return _actors.TryGetLocation(seat, out location);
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
                    SpeechStarted?.Invoke(line.Seat, speaker.Room, stream);
                return;
            }
            routine.Speech.Dequeue();
            routine.VoiceVariant = 0;
        }
        if (routine.RefusalGesture && routine.Plan.TargetSeat is { } target)
        {
            // 43EC40 starts the original two refusal clips after the last voice variant.
            _actors.SetMotion(routine.Seat, false, action: routine.Plan.Action, partner: target,
                gesture: CampusGesture.RefusalFirst);
            _actors.SetMotion(target, false, action: routine.Plan.Action, partner: routine.Seat,
                gesture: CampusGesture.RefusalSecond);
        }
        routine.Until = _clock + ConversationEndDelay;
    }

    private void Finish(Routine routine)
    {
        RestoreNpcTouch(routine);
        _routines.Remove(routine.Seat);
        _actors.SetMotion(routine.Seat, false);
        _ready[routine.Seat] = _clock + IdleDelay();
        if (routine.Plan.TargetSeat is { } target)
        {
            if (target != _class.PlayerSeat)
            {
                _actors.SetMotion(target, false);
                _ready[target] = _clock + IdleDelay();
            }
        }
    }

    private bool ShouldRun(int seat, int room, NpcPlan plan)
    {
        int action = plan.Action;
        if (plan.Room is 43 or 44 && !plan.TargetSeat.HasValue)
            return false;
        if (action == 48)
            return _rooms.GetRoute(room, plan.Room).Count > 2;
        if (action is 81 or 82)
            return false;
        if (action >= 0)
            return true;
        if (seat == ClassSaves.SeatCount - 1)
            return false;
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
        // 56C6A0 supplies the same scalar to locomotion and 5589D0 animation advancement.
        float teacher = routine.Seat == ClassSaves.SeatCount - 1 ? 1.5f : 1;
        float trait = _social.HasTrait(routine.Seat, 38) ? 3 : 1;
        float bonus = routine.Plan.TargetSeat is { } partner &&
            (_social.RelationshipLevel(routine.Seat, partner, 0) == 0 ||
             _social.RelationshipLevel(routine.Seat, partner, 1) == 0) ? 0.2f : 0;
        if (routine.Plan.Action is 81 or 82)
            return (bonus + 0.7f) * teacher;
        if (routine.Plan.Action == 48 && _actors.TryGetLocation(routine.Seat, out var location))
        {
            int count = _rooms.GetRoute(location.Room, routine.Plan.Room).Count;
            return (bonus + (count > 2 ? 1.8f : count == 2 ? 1.3f : count == 1 ? 1.4f : 1)) * teacher * trait;
        }
        if (routine.Plan.Action != -1)
            return (bonus + 1) * teacher * trait;
        _ = Draw(); // 56C8CE consumes a draw even though its result is overwritten.
        int mood = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? 6 : _social.Mood(routine.Seat);
        float[] moodSpeed = [1.3f, 0.7f, 1.2f, 1.5f, 0.6f, 0.8f, 1, 1.1f, 0.9f];
        return (bonus + ((uint)mood < moodSpeed.Length ? moodSpeed[mood] : 1)) * teacher * trait;
    }

    private static float FlatDistance(Vector3 from, Vector3 to) =>
        new Vector2(to.X - from.X, to.Z - from.Z).Length();

    private static Transform3D Face(Transform3D pose, Vector3 target)
    {
        var offset = target - pose.Origin;
        return offset.X != 0 || offset.Z != 0
            ? new Transform3D(new Basis(Vector3.Up, Mathf.Atan2(offset.X, offset.Z)), pose.Origin) : pose;
    }

    private double IdleDelay() => 3 + (Draw() % 3001) / 1000.0;

    private int Draw()
    {
        _random = unchecked(_random * 0x343fdu + 0x269ec3u);
        return (int)((_random >> 16) & 0x7fff);
    }
}
