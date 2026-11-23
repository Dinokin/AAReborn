using Godot;
using AAReborn.Audio;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Modules.Compatibility.AA2U;

namespace AAReborn.Gameplay.Actions;

internal sealed record CampusAutonomyCallbacks(
    Func<CampusActorLocation> PlayerLocation,
    Func<int, bool> PlayerArrived,
    Func<int, CampusGesture, double> GestureDuration,
    Func<int>? Draw = null)
{
    internal required Func<string, string, byte[]?> ReadMember { get; init; }
    internal Func<ClassData, int, int, RosterMember?>? ChangeClub { get; init; }
    internal CampusMusicTiming? Ambience { get; init; }
    internal Func<CharacterVoiceClip, double?>? ReadVoiceDuration
    {
        get; init;
    }
}

internal sealed partial class CampusAutonomy
{
    private const float ConversationSpacing = CampusPlayerTravel.ConversationDistance;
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
    private const int TemporaryVisitMinimumMilliseconds = 10000;
    private const int TemporaryVisitDelayChoices = 50001;
    private readonly Dictionary<int, int> _specialDoorPartners = [];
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

    private sealed record TemporaryVisitPose(int Seat, Transform3D Pose);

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
        internal bool ManualPlayerFollowsInitiator;
        internal bool ManualSpecialDoorTrip;
        internal CampusDeferredCommand? DeferredFollowCommand;
        internal bool FollowRoomWalkStarted;
        internal bool WaitingForChoice;
        internal bool PresentingResult;
        internal int? PlayerChoice;
        internal double GroupSpeechUntil;
        internal bool GroupReplyStarted;
        internal bool WaitingToGather;
        internal bool PlayerTravelExpired;
        internal double? GroupResultAt;
        internal bool WaitingForPlayerGroupProposal;
        internal double? PlayerGroupCallUntil;
        internal int? GroupReplySeat;
        internal double? PlayerGroupTravelDeadline;
        internal double VisitUntil;
        internal TemporaryVisitPose[]? VisitReturnPoses;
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

    private sealed partial class Routine(int actorSeat, NpcPlan plan, bool running)
    {
        internal readonly int Seat = actorSeat;
        internal NpcPlan Plan = plan;
        internal AauNpcIntent? ActiveAauConversation;
        internal bool Running = running;
        internal OrdinaryLinkState? OrdinaryLink;
        internal LookOnlyTurn? GroupProposalTurn;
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
        internal int LastFollowerRoom;
        internal double FollowElapsed;

        internal bool FollowsActivityLeader => Plan.TargetSeat.HasValue &&
            (Gathering is { Group: null } || UsesGroupRoomPlacement(Gathering) || Gathering is { } gathering && CampusGroupRules.IsOuting(gathering.ActionId) || TravelOnly);

        internal bool TracksLeader => FollowingPlayer || FollowsActivityLeader;
    }

    private readonly ClassData _class;
    private readonly CampusWorld _world;
    private readonly CampusAutonomyCallbacks _callbacks;
    private readonly CampusSocialState _social;
    private readonly CampusConversationActions _conversations;
    private readonly CampusGroupRules _groupRules = new();
    private readonly CampusLowTalk _lowTalk;
    private readonly Dictionary<int, Routine> _routines = [];
    private readonly List<Gathering> _gatherings = [];
    private double _clock;
    private CampusPeriod _period;
    private float _movementScale = 1;

    internal CampusAutonomy(
        ClassData details,
        CampusWorld world,
        CampusSocialState social,
        CampusAutonomyCallbacks callbacks)
    {
        _lowTalk = new(callbacks.ReadMember);
        _class = details;
        _world = world;
        _callbacks = callbacks;
        _social = social;
        _conversations = new(social);
        _social.ActiveAutonomy = this;
        _social.AiActivitySource = ReadAiActivity;
        _planner = new NpcPlanner(
            Draw,
            callbacks.ReadMember,
            world.SchoolDay,
            () => PublicSlapPrompt is not null);
        Reset();
        InitializeLunchWithdrawal(world.SchoolDay.Period);
        if (callbacks.Ambience is { } ambience)
            _social.AttachAmbience(ambience);
    }

    internal event Action<int, int, CharacterVoiceClip>? SpeechStarted;
    internal event Action<int, int, CharacterVoiceClip>? PublicVoiceStarted;
    internal event Action<int>? SpeechStopped;
    internal event Action<int, int, IReadOnlyList<int>, bool, int?>? PlayerActivityFinished;
    internal event Action<int, int, Func<int?>, Action>? PlayerActivityResultRequested;
    internal event Action<int, Func<int?>, Action>? AutomaticDateReturnRequested;
    internal event Action<int, int, int>? PlayerEffortRequested;
    internal event Action<int, string?, CharacterVoiceClip?>? PlayerGroupLineStarted;
    internal event Action<IReadOnlyList<CampusEncounterRequest>>? EncountersReady;
    internal Func<int, NpcPlan, bool>? PlayerPrompt
    {
        get; set;
    }

    internal bool CanStartPlayerActivity(int partner)
    {
        return _social.ActorAt(partner)?.IsNpcInteractionLocked != true && !IsLunchWithdrawn(partner) && !ReadAiActivity(partner).HasGroupEncounterPairContext && !IsPublicSlapRecovering(partner) && ContactForSeat(partner) is null && !IsPublicContactIdlePending(partner) &&
        !_gatherings.Any(
            gathering => gathering.Includes(partner) || gathering.Includes(_class.PlayerSeat));
    }

    internal bool IsLunchWithdrawn(int seat)
    {
        return _lunchWithdrawn.Contains(seat);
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
            _world.Location(partner) is { } location && location.Room == currentRoom ? partner : null;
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

    internal void StartPlayerActivity(CampusSocialOutcome outcome, int destination, CampusDeferredCommand? deferredFollowCommand = null)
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
            null)
        {
            ManualSpecialDoorTrip = outcome.Action == (int)CampusAction.SpecialDoorEncounter,
            DeferredFollowCommand = deferredFollowCommand,
        };
        if (ManualPlayerFollowsInvitation(outcome))
            RegisterManualFollower(gathering);

        StartGathering(gathering);
    }

    private void RegisterManualFollower(Gathering gathering)
    {
        var location = _callbacks.PlayerLocation();
        _world.SetAutoPlayer(true, location);
        gathering.ManualPlayerFollowsInitiator = true;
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
        _npcOutings.Remove(gathering);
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
            (int)CampusAction.SpecialDoorEncounter => (int)CampusSpecialDoorRules.StagingRoom((CampusRoom)currentRoom, initiator, _class.Roster[initiator].Gender),
            PromisedDateAction => AutomaticMaleHomeRoom + _class.Roster[initiator].Gender,
            >= (int)CampusAction.SkipClass and <= (int)CampusAction.SkipClassSurpriseEncounter => NoRoutineRoom,
            _ => NoRoutineRoom,
        };
    }

    internal void Reset(bool retainAutomaticDate = false)
    {
        var returningDate = retainAutomaticDate ? _gatherings.Find(gathering => gathering is { ActionId: PromisedDateAction, PresentingResult: true }) : null;
        _specialAttackPending = false;
        _manualAiActivities.Clear();
        _changedByModules.Clear();
        _manualGreetingRoutines.Clear();
        _promisedDateActivity = null;
        _idleGreetingPoses.Clear();
        ReleaseEncounterState(assignIdle: false);
        _encounterRoleFlags.Clear();
        _encounterContinuations.Clear();
        ResetEncounterGroupApproaches();
        _encounterReactionActors.Clear();
        ReleaseDoorFollower();
        _specialDoorPartners.Clear();
        foreach (var gathering in _gatherings)
        {
            RestoreTemporaryVisitParticipants(gathering);
        }

        foreach (var routine in _routines.Values.ToArray())
        {
            if (returningDate is not null && routine.Gathering == returningDate)
                continue;

            CancelNpcEncounter(routine);
            RestoreNpcTouch(routine);
            _routines.Remove(routine.Seat);
        }

        _commandDeferrals.Clear();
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

            _world.SetMotion(actorSeat, new(false));
            _ready[actorSeat] = _clock + IdleDelay(actorSeat);
        }
        _social.BeginPeriod();
    }

    private HashSet<int> ReservedSeats()
    {
        var busy = new HashSet<int>(_routines.Keys);
        busy.UnionWith(_manualInteractionSeats);
        busy.UnionWith(_encounterParticipants);
        foreach (int seat in _class.Roster.Keys)
        {
            if (_social.ActorAt(seat)?.NpcStatusOverride is { } status && status != CampusAiState.Idle)
                busy.Add(seat);
        }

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

    private sealed record PlanExecution(NpcCandidate Actor, CampusPeriod Period, List<NpcCandidate> Candidates, HashSet<int> ReservedSeats);

    private bool ExecutePlan(NpcPlan plan, PlanExecution execution)
    {
        return ExecuteNpcPlan(plan, execution, queuedByAau: false);
    }

    private bool CommitNpcPlan(NpcPlan plan, PlanExecution execution)
    {
        var (actor, period, candidates, busy) = execution;
        int actorSeat = actor.Seat;
        int actorRoom = actor.Room;

        if (plan.Action == EncounterGroupAction)
        {
            BeginEncounterGroup(actorSeat, actorRoom, busy);

            return false;
        }

        if (CampusGroupRules.Supports(plan.Action))
        {
            int player = _class.PlayerSeat;
            bool canAskPlayer = OpenIncomingGroup is not null && CanAskPlayerToJoinGroup?.Invoke(plan.Action, actorRoom) == true &&
                !GameSession.EffectiveAutoPlayer &&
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
                    (from, to) => _world.Routes.GetExits(from).Contains(to))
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
                    (from, to) => _world.Routes.GetExits(from).Contains(to));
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
        var routine = StartPlanRoutine(actorSeat, actorRoom, plan);
        busy.Add(actorSeat);
        if (!IsOrdinaryLink(routine) && plan.TargetSeat is { } targetSeat)
        {
            busy.Add(targetSeat);
        }

        return false;
    }

    private bool? ExecuteQueuedAauPlan(PlanExecution execution)
    {
        if (_social.Modules is not { } modules)
            return null;

        int seat = execution.Actor.Seat;
        // DEVIATION: original clears a forced action when selecting it; now waits for the target's recovery routine to release it. Reason: recovery temporarily blocks contact.
        if (modules.QueuedNpcIntentTarget(seat) is { } target && _publicSlapRecovery.TryGetValue(target, out var recovery) && _routines.GetValueOrDefault(target) == recovery.Routine)
            return false;

        if (modules.TakeQueuedNpcIntent(seat) is not { } intent || ResolveAauIntent(intent, execution) is not { } plan)
            return null;

        return ExecuteNpcPlan(plan, execution, queuedByAau: true);
    }

    private bool ExecuteNpcPlan(NpcPlan plan, PlanExecution execution, bool queuedByAau)
    {
        int seat = execution.Actor.Seat;
        int previousRoom = _social.Modules?.NpcDestination(seat) ?? _routines.GetValueOrDefault(seat)?.Plan.Room ?? NoRoutineRoom;
        var resolved = PrepareNpcIntent(seat, plan, previousRoom, queuedByAau);

        return resolved is { } resolvedPlan && resolvedPlan.TargetSeat != seat && CommitNpcPlan(resolvedPlan, execution);
    }

    private NpcPlan? ResolveAauIntent(AauNpcIntent intent, PlanExecution execution)
    {
        var actor = execution.Actor;
        if (intent.TargetSeat is { } target)
        {
            // DEVIATION: original publishes a forced self-target intent before movement; now also declines self-contact after publication. Reason: the contact controller needs two actors.
            if (target == actor.Seat)
                return new(intent.Action, target, actor.Room, intent.AboutSeat);

            if (!execution.Candidates.Any(candidate => candidate.Seat == target) || !IsAvailableOrdinaryTarget(target, execution.ReservedSeats) ||
                !TryTargetLocation(target, out var location) || !CanStartAauTalk(intent, actor, new(target, location.Room)))
                return null;

            if (actor.Room != location.Room && _world.Routes.GetRoute(actor.Room, location.Room).Count < 2)
                return null;

            return new(intent.Action, target, location.Room, intent.AboutSeat);
        }

        int room = intent.Room ?? AauSoloDestination(intent.Action, actor);
        int routeRoom = room is AutomaticMaleHomeRoom or AutomaticFemaleHomeRoom ? (int)CampusRoom.Station : room;
        if (room < 0 || actor.Room != routeRoom && _world.Routes.GetRoute(actor.Room, routeRoom).Count < 2)
            return null;

        return new(intent.Action, null, room);
    }

    private int AauSoloDestination(int action, NpcCandidate actor)
    {
        return action switch
        {
            PrepareForPeriodAction => (int)CampusRoom.MaleLockerRoom + _class.Roster[actor.Seat].Gender,
            SoloIntelligenceTrainingAction => (int)CampusRoom.Library,
            SoloStrengthTrainingAction => (int)CampusRoom.AthleticField,
            SoloClubTrainingAction => CampusSchedule.ClubRoomId(actor.Seat, _class),
            _ => CampusGroupRules.Destination(action, actor.Seat, _class, actor.Room)
        };
    }

    private bool CanStartAauTalk(AauNpcIntent intent, NpcCandidate actor, NpcCandidate target)
    {
        return (CampusAction)intent.Action switch
        {
            CampusAction.PublicSlap => IsManualPlayer(target.Seat)
                ? PublicSlapPrompt is not null && _social.CanBeginManualPublicSlap(actor.Seat, target.Seat)
                : _social.CanResolvePublicSlap(actor.Seat, target.Seat),
            CampusAction.Insult => _social.CanResolveConflict(intent.Action, actor.Seat, target.Seat) && !_social.HasFightIgnoreHistory(target.Seat, actor.Seat),
            CampusAction.AskToIgnore or CampusAction.AskToWear => !IsManualPlayer(target.Seat) && _social.CanPlanPublicCommand(intent.Action, actor.Seat, target.Seat) &&
                _social.CanResolveConflict(intent.Action, actor.Seat, target.Seat, intent.AboutSeat),
            CampusAction.Confess => _social.CanResolveRomance(intent.Action, actor.Seat, target.Seat, _class, target.Room),
            CampusAction.RecruitToClub or CampusAction.InviteOnDate or CampusAction.AskToBeLovers or CampusAction.BreakUp =>
                _social.CanResolveNpcRomance(intent.Action, actor.Seat, target.Seat, _class, target.Room),
            CampusAction.ReportSeeingDate or CampusAction.ReportSeeingSex => intent.AboutSeat is { } topic && _social.CanResolveConcernReport(intent.Action, actor.Seat, target.Seat, topic),
            >= CampusAction.Caress and <= CampusAction.Kiss => _social.CanResolvePublicAffection(intent.Action, actor.Seat, target.Seat),
            CampusAction.Fight or CampusAction.FollowMe or CampusAction.MeetLater or CampusAction.AskAboutSexWithSomeone => _social.CanResolveConflict(intent.Action, actor.Seat, target.Seat, intent.AboutSeat),
            _ when CampusSocialState.IsRequestConversation(intent.Action) || CampusSocialState.IsEncounterConversation(intent.Action) =>
                _social.CanResolveConflict(intent.Action, actor.Seat, target.Seat, intent.AboutSeat),
            >= CampusAction.GoHome and <= CampusAction.GoToKaraoke => !IsManualPlayer(target.Seat) && _social.CanAttempt(intent.Action, actor.Seat, target.Seat),
            _ => intent.AboutSeat is { } about
                ? _social.CanAttemptAbout(intent.Action, actor.Seat, target.Seat, about)
                : _social.CanAttempt(intent.Action, actor.Seat, target.Seat)
        };
    }

    private void PublishAauReactionIntent(int seat, Routine? previousRoutine)
    {
        if (!_routines.TryGetValue(seat, out var reaction) || reaction == previousRoutine)
            return;

        var resolved = reaction.ObservingFight && _social.Modules is { } modules
            ? ResolveLuaMovement(modules, seat, reaction.Plan, observing: true)
            : PrepareNpcIntent(seat, reaction.Plan, previousRoutine?.Plan.Room ?? NoRoutineRoom, queuedByAau: false);
        if (resolved is not { } plan)
            Finish(reaction);
        else
        {
            if (plan.ModuleDestination is { } room)
                ChangeModuleDestination(seat, room);

            reaction.Plan = plan;
        }
    }

    private NpcPlan? PrepareNpcIntent(int seat, NpcPlan plan, int previousRoom, bool queuedByAau)
    {
        if (plan.Action == (int)CampusAction.MeetLater && _social.ActorAt(seat)?.NpcMeetingRoomOverride is { } topic)
        {
            plan = plan with
            {
                OrderRoom = topic
            };
        }

        if (_social.Modules is not { } modules)
            return plan;

        if (ResolveLuaMovement(modules, seat, plan, observing: false) is not { } adjusted)
            return null;
        plan = adjusted;

        var id = plan.TargetSeat is null ? (plan.Action == (int)CampusAction.None ? AauEventId.NpcMovesToRoom : AauEventId.NpcSoloIntent) :
            plan.AboutSeat is null ? AauEventId.NpcTalkIntent : AauEventId.NpcTalkAboutIntent;
        if (!modules.HasSubscribers(id))
            return plan;

        // DEVIATION: original reads the actor's native activity room target for talk; now reads its current routine destination. Reason: AAReborn stores the previous destination on the routine.
        int room = id switch
        {
            AauEventId.NpcMovesToRoom => plan.Room,
            AauEventId.NpcSoloIntent => queuedByAau ? NoRoutineRoom : plan.Room,
            AauEventId.NpcTalkIntent or AauEventId.NpcTalkAboutIntent => previousRoom,
            _ => throw new InvalidDataException($"Invalid AA2U NPC intent event {id}.")
        };
        var changes = new AauNpcIntentChanges();
        modules.Dispatch(new(id, seat)
        {
            Intent = new(plan.Action, plan.TargetSeat, plan.AboutSeat, room),
            IntentChanges = changes,
            Draw = Draw
        });
        if (changes.Cancelled)
            return null;

        return plan with
        {
            Room = plan.TargetSeat is null ? changes.Destination ?? plan.Room : plan.Room,
            ModuleDestination = changes.Destination,
            OrderRoom = plan.Action == (int)CampusAction.MeetLater ? changes.TopicRoom ?? plan.OrderRoom : plan.OrderRoom
        };
    }

    private NpcPlan? ResolveLuaMovement(AauModuleRuntime modules, int seat, NpcPlan plan, bool observing)
    {
        var initial = new AauNpcIntent(plan.Action, plan.TargetSeat, plan.AboutSeat, plan.Room);
        if (modules.ApplyLuaMovement(seat, initial, observing) is not { } proposed)
            return null;
        if (proposed == initial)
            return plan;

        int destination = proposed.Room ?? plan.Room;
        if (proposed.TargetSeat is { } target && target != plan.TargetSeat)
        {
            if (target == seat || !TryTargetLocation(target, out var targetLocation))
                return null;

            destination = targetLocation.Room;
        }

        return plan with
        {
            Action = proposed.Action,
            TargetSeat = proposed.TargetSeat,
            AboutSeat = proposed.AboutSeat,
            Room = destination
        };
    }

    private Routine StartPlanRoutine(int actorSeat, int actorRoom, NpcPlan plan)
    {
        _social.Modules?.BeginNpcActivity(actorSeat, plan.ModuleDestination ?? (plan.TargetSeat is null ? plan.Room : null));
        var routine = new Routine(actorSeat, plan, ShouldRun(actorSeat, actorRoom, plan));
        if (!PrepareLeg(routine))
        {
            // 573E20 leaves the pending transition intact when its route is unavailable.
            // Retry that transition on the next update rather than drawing another action.
            routine.Stage = RoutineStage.PendingRoute;
            _world.SetMotion(actorSeat, new(false)
            {
                Action = plan.Action
            });
        }
        _routines[actorSeat] = routine;

        return routine;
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

        if (routine.TracksLeader && UpdateFollower(routine))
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
                EndOrdinaryAauConversation(routine);
                bool continuing = routine.Accepted && (StartNpcFollowAgreement(routine) || StartPairedActivity(routine));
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
        if (_world.Location(routine.Seat) is not { } location)
        {
            EndMovement(routine);

            return;
        }
        // 559330 checks contact with the moving target on every update.
        // A queued approach endpoint can already be behind the other actor.
        if (routine.Stage == RoutineStage.Approach && !routine.TracksLeader && !routine.ObservingFight && routine.Plan.TargetSeat is { } approached &&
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
                if (UsesGroupRoomPlacement(routine.Gathering) || routine.Gathering is { ActionId: (int)CampusAction.FollowMe })
                {
                    WaitAtDestination(routine);

                    return;
                }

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
        _world.Move(routine.Seat, routine.Plan.Room, pose);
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
        if (_world.Routes.Crossing(location.Room, routine.NextRoom, routine.ExitFrame!) is { } crossing)
        {
            var spawn = crossing.Spawn;
            var inward = crossing.Inward;
            _world.Move(routine.Seat, routine.NextRoom, spawn);
            if (routine.NextRoom == routine.Plan.Room)
            {
                routine.PublicReactionEscape = false;
            }
            // 574F83 leaves state 4 tracking its target after the doorway crossing.
            if (routine.TracksLeader)
            {
                routine.Stage = RoutineStage.Following;

                return true;
            }
            // 574B80 requests local1 immediately at the final room.
            // Include the authored doorway entry in that same local
            // route rather than delaying its timer behind another state.
            if (routine.NextRoom == routine.Plan.Room && routine.Plan.TargetSeat is null &&
                !routine.TravelOnly && (UsesGroupRoomPlacement(routine.Gathering) || routine.Gathering is null &&
                    routine.Plan.Action is (int)CampusAction.None or PrepareForPeriodAction or >= SoloIntelligenceTrainingAction and <= SoloClubTrainingAction))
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
                _world.SetMotion(routine.Seat, new(false)
                {
                    Action = routine.Plan.Action
                });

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
                    routine.Plan.TargetSeat is { } targetSeat && _world.Location(routine.Seat) is { } entered &&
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
            int observerSeat = routine.Seat;
            int observedPartnerSeat = routine.Plan.TargetSeat ?? NoActivitySeat;
            _world.SetMotion(observerSeat, new(false)
            {
                Partner = observedPartnerSeat
            });

            return true;
        }
        if (routine.TracksLeader)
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
        if (routine.TracksLeader)
        {
            AdvanceFollowerMotion(routine);

            return;
        }
        if (AdvanceOrdinaryLinkMotion(routine, delta))
        {
            return;
        }

        if (routine.Stage is not (RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Approach or RoutineStage.Local or RoutineStage.Departing) ||
            _world.Location(routine.Seat) is not { } location)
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
        float speed = _world.MovementSpeed(member, routine.Running, routine.AnimationRate);
        float movementDistance = Math.Min(delta * speed, contactBudget);
        routine.MotionPending = Move(
            routine,
            location.Room,
            location.Pose,
            movementDistance);
        var moved = _world.Location(routine.Seat).GetValueOrDefault();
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
        _world.Routes.UpdatePath(room, pose.Origin, routine.Points);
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
                if (_world.Routes.FloorHeight(room, position) is { } height)
                {
                    position.Y = height;
                }

                var nextPose = new Transform3D(pose.Basis, position);
                _world.Move(routine.Seat, room, nextPose);

                return true;
            }
            pose.Origin = point;
            budget -= segmentLength;
            routine.Points.Dequeue();
        }
        _world.Move(routine.Seat, room, pose);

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
            case NeverMindConversationAction when routine.Plan.TargetSeat is { } target && IsManualPlayer(target):
                return BeginOrdinaryActivity(routine);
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

    private bool StartPairedActivity(Routine routine)
    {
        var plan = routine.Plan;
        if (!IsPairedActivity(plan.Action) || plan.TargetSeat is not { } partnerSeat ||
            _world.Location(routine.Seat) is not { } actor)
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
        return action is >= (int)CampusAction.ChatDailyLife and <= (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.RequestMassage or >= (int)CampusAction.SkipClass and <= (int)CampusAction.SkipClassSurpriseEncounter or (int)CampusAction.LewdReward or (int)CampusAction.SpecialDoorEncounter or PromisedDateAction;
    }

    private bool TryTargetLocation(int targetSeat, out CampusActorLocation location)
    {
        if (!IsManualPlayer(targetSeat) || ManualPlayerFollowingActivity)
        {
            return _world.Locations.TryGetValue(targetSeat, out location);
        }

        location = _callbacks.PlayerLocation();

        return true;
    }

    private double? VoiceDuration(CharacterVoiceClip? clip)
    {
        return clip is { } request ? _callbacks.ReadVoiceDuration?.Invoke(request) : null;
    }

    private bool TryStartTimedSpeech(Routine routine, CampusSpeechLine line)
    {
        var voice = line.Voice(routine.VoiceVariant++);
        if (VoiceDuration(voice) is not { } duration || !(duration > 0))
            return false;

        routine.Until = _clock + duration;
        if (_world.Location(line.SpeakerSeat) is { } speaker)
            SpeechStarted?.Invoke(line.SpeakerSeat, speaker.Room, voice);

        return true;
    }

    private void PlayNextLine(Routine routine)
    {
        bool phaseCompleted = routine.Speech.Count == 0;
        bool playing = false;
        while (routine.Speech.TryPeek(out var line))
        {
            if (TryStartTimedSpeech(routine, line))
            {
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

        EndOrdinaryAauConversation(routine);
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
        if (_social.ActorAt(routine.Seat) is { } actor)
        {
            actor.NpcStatusOverride = null;
            actor.NpcInteractionLock = default;
        }

        _social.Modules?.EndNpcActivity(routine.Seat, _world.Location(routine.Seat) is { } finishingLocation ? finishingLocation.Room : NoRoutineRoom);
        if (_class.Roster.ContainsKey(routine.Seat))
        {
            _world.SetMotion(routine.Seat, new(false));
            _ready[routine.Seat] = _clock + IdleDelay(routine.Seat, suppressTurn: suppressIdleTurn);
        }

        if (!routine.FollowingPlayer && !routine.ObservingFight &&
            routine.Stage is RoutineStage.Acting or RoutineStage.PlayerPrompt && routine.Plan.TargetSeat is { } partnerSeat)
        {
            if (!IsManualPlayer(partnerSeat) && _class.Roster.ContainsKey(partnerSeat))
            {
                _world.SetMotion(partnerSeat, new(false));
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
            return _world.Routes.GetRoute(currentRoom, plan.Room).Count > NearbyInviteRouteRoomCount;
        }

        if (action is TogetherForeverAction or MurderAction)
        {
            return false;
        }

        if (action >= 0)
        {
            return true;
        }

        if (actorSeat == GameSession.TeacherSeat)
        {
            return false;
        }

        int teacherRunThresholdOffset = _world.Location(GameSession.TeacherSeat) is { } teacher && teacher.Room == currentRoom ? TeacherWanderRunThresholdOffset : 0;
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

            return _world.PlayerAnimationRate(member);
        }
        // 56C6A0 supplies the same scalar to locomotion and 5589D0 animation advancement.
        float teacher = routine.Seat == GameSession.TeacherSeat ? TeacherAnimationScale : 1;
        float trait = _social.HasTrait(routine.Seat, RainbowAnimationTrait) ? RainbowAnimationScale : 1;
        int? selectedPartner = routine.Plan.Action == StalkFromAfarAction ? routine.OrdinaryLink?.ControllerTarget : routine.Plan.TargetSeat;
        float bonus = selectedPartner is { } partner &&
            (_social.RelationshipLevel(routine.Seat, partner, LocomotionLoveAxis) == LocomotionStrongRelationshipLevel ||
             _social.RelationshipLevel(routine.Seat, partner, LocomotionLikeAxis) == LocomotionStrongRelationshipLevel) ? RelationshipAnimationBonus : 0;
        if (routine.Plan.Action is TogetherForeverAction or MurderAction)
        {
            return (bonus + SpecialAttackAnimationRate) * teacher;
        }

        if (routine.Plan.Action == (int)CampusAction.InviteToEncounter && _world.Location(routine.Seat) is { } location)
        {
            int routeRoomCount = _world.Routes.GetRoute(location.Room, routine.Plan.Room).Count;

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
}
