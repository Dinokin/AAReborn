using AAReborn.Audio;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Content.Original;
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
    private const int NoRoutineRoom = -1;
    private const int NativeFirstGroupAction = 53;
    private const int NativeLastGroupAction = 60;
    private const int NativeLastGroupTrainingAction = 55;
    private const int NativeFriendIntroductionAction = 61;
    private const int FriendIntroductionAnnouncementRow = 47;
    private const int PrepareForPeriodAction = 105;
    private const int SoloIntelligenceTrainingAction = 108;
    private const int SoloStrengthTrainingAction = 109;
    private const int SoloClubTrainingAction = 110;
    private const int TogetherForeverAction = 81;
    private const int MurderAction = 82;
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
    private readonly CampusAutonomyCallbacks _callbacks;

    private readonly ClassData _class;
    private readonly CampusConversationActions _conversations;
    private readonly Func<int> _draw;
    private readonly List<Gathering> _gatherings = [];
    private readonly CampusLowTalk _lowTalk;
    private readonly List<CampusVoicePlayback> _publicVoices = [];
    private readonly Dictionary<int, Routine> _routines = [];
    private readonly CampusSocialState _social;
    private readonly Dictionary<int, int> _specialDoorPartners = [];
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

    internal Func<int, NpcPlan, bool>? PlayerPrompt { get; set; }
    internal Action<int>? PlayerConversationApproaching { get; set; }

    private CampusGroupContext GroupContext => new(_class, _social, _draw, Clock)
    {
        Reachable = _world.Routes.HasExit
    };

    internal event Action<int>? SpeechStopped;
    internal event Action<int, int, IReadOnlyList<int>, bool, int?>? PlayerActivityFinished;
    internal event Action<int, int, Func<int?>, Action>? PlayerActivityResultRequested;
    internal event Action<int, Func<int?>, Action>? AutomaticDateReturnRequested;
    internal event Action<int, int, int>? PlayerEffortRequested;
    internal event Action<IReadOnlyList<CampusEncounterRequest>>? EncountersReady;

    internal bool CanStartPlayerActivity(int partner)
    {
        return _social.ActorAt(partner)?.IsNpcInteractionLocked != true && !IsLunchWithdrawn(partner) && !ReadAiActivity(partner).HasGroupEncounterPairContext && !IsPublicSlapRecovering(partner) && ContactForSeat(partner) is null && !IsPublicContactIdlePending(partner) && !_gatherings.Any(gathering => gathering.Includes(partner) || gathering.Includes(_class.PlayerSeat));
    }

    internal bool IsLunchWithdrawn(int seat) => _lunchWithdrawn.Contains(seat);

    private void FacePublicPair(Routine routine, int targetSeat, CampusActorLocation actor, CampusActorLocation partner)
    {
        int initiatorSeat = routine.Seat;
        int initiatorRoom = actor.Room;
        Transform3D initiatorFacingPose = Face(actor.Pose, partner.Pose.Origin);
        _world.Move(initiatorSeat, initiatorRoom, initiatorFacingPose);
        int recipientRoom = partner.Room;
        Transform3D recipientFacingPose = Face(partner.Pose, actor.Pose.Origin);
        _world.Move(targetSeat, recipientRoom, recipientFacingPose);

        _world.SetMotion(routine.Seat, new CampusActorMotion(false)
        {
            Action = routine.Plan.Action,
            Partner = targetSeat
        });

        _world.SetMotion(targetSeat, new CampusActorMotion(false)
        {
            Action = routine.Plan.Action,
            Partner = routine.Seat
        });
    }

    private Routine? ActiveConversation(int participantSeat)
    {
        foreach (Routine routine in _routines.Values)
        {
            if (routine is { Stage: RoutineStage.Acting, Plan.TargetSeat: { } partner } && (routine.Seat == participantSeat || partner == participantSeat || (routine.Plan.Action is >= FirstNativeInterruptionAction and <= LastNativeInterruptionAction && routine.Plan.AboutSeat == participantSeat)))
                return routine;
        }

        return null;
    }

    internal bool HasConversationPartner(int participantSeat) => ActiveConversation(participantSeat) is not null;

    internal bool IsChangingRooms(int actorSeat) => _routines.TryGetValue(actorSeat, out Routine? routine) && routine.Stage is RoutineStage.Door or RoutineStage.RoomEntry;

    internal void CompleteInterruption(int participantSeat, int partner)
    {
        if (ActiveConversation(participantSeat) is { } routine && (routine.Seat == partner || routine.Plan.TargetSeat == partner))
            Finish(routine);
    }

    internal void ReleasePlayerPrompt(int actorSeat)
    {
        if (_routines.TryGetValue(actorSeat, out Routine? routine) && routine.Stage == RoutineStage.PlayerPrompt)
        {
            if (routine.Plan.Action == (int)CampusAction.GoodbyeKiss)
                CompletePublicAffection(routine);
            else
                Finish(routine);
        }
    }

    internal void StartPlayerActivity(CampusSocialOutcome outcome, int destination, CampusDeferredCommand? deferredFollowCommand = null)
    {
        int player = _class.PlayerSeat;
        int partner = outcome.InitiatorSeat == player ? outcome.RecipientSeat : outcome.InitiatorSeat;
        InterruptForPlayer(partner);
        int[] invitees = [outcome.RecipientSeat];

        var gathering = new Gathering(outcome.Action, outcome.InitiatorSeat, destination, invitees, null)
        {
            ManualSpecialDoorTrip = outcome.Action == (int)CampusAction.SpecialDoorEncounter,
            DeferredFollowCommand = deferredFollowCommand
        };

        if (ManualPlayerFollowsInvitation(outcome))
            RegisterManualFollower(gathering);

        StartGathering(gathering);
    }

    private void RegisterManualFollower(Gathering gathering)
    {
        CampusActorLocation location = _callbacks.PlayerLocation();
        _world.SetAutoPlayer(true, location);
        gathering.ManualPlayerFollowsInitiator = true;
    }

    internal void ChooseEffort(int choice)
    {
        Gathering? gathering = _gatherings.FirstOrDefault(task => task.Includes(_class.PlayerSeat) && task.WaitingForChoice);

        if (gathering is not null)
            gathering.PlayerChoice = choice;
    }

    internal void CancelPlayerActivity()
    {
        Gathering? gathering = _gatherings.FirstOrDefault(task => task.Includes(_class.PlayerSeat));

        if (gathering is null)
            return;

        foreach (int participantSeat in gathering.Seats)
        {
            if (_routines.TryGetValue(participantSeat, out Routine? routine))
                Finish(routine);
        }

        RemoveCancelledGathering(gathering);
        PlayerActivityFinished?.Invoke(gathering.ActionId, gathering.Initiator, gathering.Invitees, false, null);
    }

    private void RemoveCancelledGathering(Gathering gathering)
    {
        _gatherings.Remove(gathering);
        _npcOutings.Remove(gathering);
        _npcGathers.Remove(gathering);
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
            _ => NoRoutineRoom
        };
    }

    internal void Reset(bool retainAutomaticDate = false)
    {
        ClearPlanning();
        Gathering? returningDate = retainAutomaticDate ? _gatherings.Find(static gathering => gathering is { ActionId: PromisedDateAction, PresentingResult: true }) : null;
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

    private void FillReservedSeats(HashSet<int> busy)
    {
        busy.Clear();

        busy.UnionWith(_manualInteractionSeats);
        busy.UnionWith(_encounterParticipants);

        foreach (int seat in _class.Roster.Keys)
        {
            if (_social.ActorAt(seat)?.NpcStatusOverride is { } status && status != CampusAiState.Idle)
                busy.Add(seat);
        }

        foreach (Routine routine in _routines.Values)
        {
            busy.Add(routine.Seat);

            if (routine is { FollowingPlayer: false, ObservingFight: false } && !IsOrdinaryLink(routine) && routine.Plan.TargetSeat is { } targetSeat)
                busy.Add(targetSeat);

            if (routine.Plan.Action is >= FirstNativeInterruptionAction and <= LastNativeInterruptionAction && routine.Plan.AboutSeat is { } thirdSeat)
                busy.Add(thirdSeat);
        }

        foreach (Gathering gathering in _gatherings)
        {
            if (gathering.Includes(_class.PlayerSeat))
            {
                busy.Add(_class.PlayerSeat);

                break;
            }
        }
    }

    internal int? ModuleDestination(int seat) => _routines.TryGetValue(seat, out Routine? routine) ? routine.Plan.Room : null;

    internal bool RequestModuleRoutineCancellation(CampusSocialState.Actor actor)
    {
        if (!_routines.TryGetValue(actor.Seat, out Routine? routine))
            return false;

        // DEVIATION: the original clears the NPC status immediately; defer cleanup so a room-entry trigger cannot tear down a routine while it is moving.
        routine.ModuleCancellation = actor.CharacterId;

        return true;
    }

    private bool FinishModuleCancellation(Routine routine)
    {
        if (routine.ModuleCancellation is not { } character)
            return false;

        routine.ModuleCancellation = null;

        if (_routines.GetValueOrDefault(routine.Seat) != routine)
            return true;

        if (_social.ActorAt(routine.Seat)?.CharacterId != character)
            return false;

        Finish(routine);

        return true;
    }

    private bool ExecutePlan(NpcPlan plan, PlanExecution execution, bool retryRoute = true)
    {
        (NpcCandidate actor, CampusPeriod period, List<NpcCandidate> candidates, HashSet<int> busy) = execution;
        int actorSeat = actor.Seat;
        int actorRoom = actor.Room;

        if (plan.TargetSeat == actorSeat)
            return false;

        if (plan.Action == EncounterGroupAction)
        {
            BeginEncounterGroup(actorSeat, actorRoom, busy);

            return false;
        }

        if (CampusGroupRules.Supports(plan.Action))
        {
            int player = _class.PlayerSeat;
            bool canAskPlayer = OpenIncomingGroup is not null && CanAskPlayerToJoinGroup?.Invoke(plan.Action, actorRoom) == true && !GameSession.EffectiveAutoPlayer && !CampusSocialRules.AdditionalFlag("disable_npc_to_pc_action");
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
        Routine[] routines = _routines.Values.ToArray();

        foreach (Routine routine in routines)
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

                if (routine.Plan.Action is >= SoloIntelligenceTrainingAction and <= SoloClubTrainingAction)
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

    private void CompleteDeparture(Routine routine, Transform3D pose)
    {
        _world.Move(routine.Seat, routine.Plan.Room, pose);

        if (FinishModuleCancellation(routine))
            return;

        if (routine.Gathering is not null)
            WaitAtDestination(routine);
        else
            Finish(routine);
    }

    private bool ContinueDoorMovement(Routine routine, CampusActorLocation location)
    {
        if (_world.Routes.Crossing(location.Room, routine.NextRoom, routine.ExitFrame!) is { } spawn)
        {
            _world.Move(routine.Seat, routine.NextRoom, spawn);

            if (FinishModuleCancellation(routine))
                return true;

            if (routine.NextRoom == routine.Plan.Room)
            {
                routine.PublicReactionEscape = false;

                if (routine is { TravelOnly: true, Plan.Action: (int)CampusAction.GoAway })
                {
                    // 5A8670 releases GetOut on room entry, while 574B80 queues independent local movement.
                    routine.TravelOnly = false;

                    routine.Plan = routine.Plan with
                    {
                        Action = (int)CampusAction.None
                    };

                    routine.MotionActionId = (int)CampusAction.None;
                }
            }

            // 574F83 leaves state 4 tracking its target after the doorway crossing.
            if (routine.TracksLeader)
            {
                routine.Stage = RoutineStage.Following;

                return true;
            }

            // 574B80 requests local1 immediately at the final room.
            if (routine.NextRoom == routine.Plan.Room && routine.Plan.TargetSeat is null && !routine.TravelOnly && (UsesActivityRoomPlacement(routine.Gathering) || (routine.Gathering is null && routine.Plan.Action is (int)CampusAction.None or PrepareForPeriodAction or >= SoloIntelligenceTrainingAction and <= SoloClubTrainingAction)))
            {
                if (PrepareLocalLeg(routine, routine.NextRoom, spawn.Origin))
                    return true;

                if (UsesActivityRoomPlacement(routine.Gathering))
                    WaitAtDestination(routine);
                else
                    EndMovement(routine);

                return true;
            }

            if (PrepareLeg(routine))
            {
                //574B80 returns to572A40 in the same task pass, after perception
                //was sampled without the arriving actor in the destination room.
                if (routine.Stage == RoutineStage.Approach && UsesPublicContactPursuit(routine) && routine.Plan.TargetSeat is { } targetSeat && _world.Location(routine.Seat) is { } entered && TryTargetLocation(targetSeat, out CampusActorLocation recipient) && HasReachedContactTarget(routine, entered, recipient))
                    return BeginContactOrActivity(routine);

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

            _world.SetMotion(observerSeat, new CampusActorMotion(false)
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
                EndMovement(routine);

            return true;
        }

        return false;
    }

    private void AdvanceMotion(Routine routine, float delta)
    {
        if (FinishModuleCancellation(routine))
            return;

        if (routine.TracksLeader)
        {
            AdvanceFollowerMotion(routine);

            return;
        }

        if (AdvanceOrdinaryLinkMotion(routine))
            return;

        if (routine.Stage is not (RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Approach or RoutineStage.Local or RoutineStage.Departing) || _world.Location(routine.Seat) is not { } location)
            return;

        // 559330 tests live target contact inside controller advancement.
        // Stop geometry now; dialogue/effects still belong to the shuffled handler.
        routine.ContactTarget = null;
        float contactBudget = float.PositiveInfinity;

        if (routine is { Stage: RoutineStage.Approach, Plan.TargetSeat: { } targetSeat } && TryTargetLocation(targetSeat, out CampusActorLocation partner) && partner.Room == location.Room)
        {
            float distance = FlatDistance(location.Pose.Origin, partner.Pose.Origin);
            contactBudget = distance <= ConversationSpacing + PublicReactionSpacingTolerance ? 0 : distance - ConversationSpacing;

            if (contactBudget <= 0)
            {
                routine.ContactTarget = targetSeat;
            }
            else if (!routine.ObservingFight)
            {
                Vector3[] points = ApproachPath(location.Room, location.Pose.Origin, partner.Pose.Origin, ConversationSpacing);
                routine.Points.Clear();

                foreach (Vector3 point in points)
                    routine.EnqueueWaypoint(point);
            }
        }

        if (contactBudget <= 0)
        {
            routine.MotionPending = false;
            routine.MotionAdvanced = true;

            return;
        }

        RosterMember member = _class.Roster[routine.Seat];
        float speed = _world.MovementSpeed(member, routine.Running, routine.AnimationRate);
        float movementDistance = Math.Min(delta * speed, contactBudget);
        routine.MotionPending = Move(routine, location.Room, location.Pose, movementDistance);
        CampusActorLocation moved = _world.Location(routine.Seat).GetValueOrDefault();

        if (routine is { Stage: RoutineStage.Approach, Plan.TargetSeat: { } reached } && TryTargetLocation(reached, out CampusActorLocation recipient) && HasReachedContactTarget(routine, moved, recipient))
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

    private bool Move(Routine routine, int room, Transform3D pose, float budget)
    {
        _world.Routes.UpdatePath(room, pose.Origin, routine.Points, routine.PathGoal);

        while (routine.Points.TryPeek(out Vector3 point))
        {
            float segmentLength = FlatDistance(pose.Origin, point);

            if (segmentLength > MovementFacingTolerance)
                pose = Face(pose, point);

            if (budget < segmentLength)
            {
                float progress = budget / segmentLength;
                Vector3 position = pose.Origin.Lerp(point, progress);

                if (_world.Routes.FloorHeight(room, position) is { } height)
                    position.Y = height;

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
        bool started = StartPlannedActivity(routine);

        if (started && routine is { Stage: RoutineStage.Acting, Plan.TargetSeat: { } recipient } && _social.Modules?.HasListeners(AauEventId.ConversationEnded) == true)
        {
            int? third = routine.Plan.Action is >= FirstNativeInterruptionAction and <= LastNativeInterruptionAction ? routine.Plan.AboutSeat : null;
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
        NpcPlan plan = routine.Plan;

        if (!IsPairedActivity(plan.Action) || plan.TargetSeat is not { } partnerSeat || _world.Location(routine.Seat) is not { } actor)
            return false;

        // NPC-only WithNonChat actions use 59CCE0 for the destination and 5ACF80 for arrival.
        int destination = PairDestination(plan.Action, routine.Seat, actor.Room);
        int[] invitees = [partnerSeat];
        var gathering = new Gathering(plan.Action, routine.Seat, destination, invitees, null);
        StartGathering(gathering);

        return true;
    }

    private static bool IsPairedActivity(int action) => action is >= (int)CampusAction.ChatDailyLife and <= (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.RequestMassage or >= (int)CampusAction.SkipClass and <= (int)CampusAction.SkipClassSurpriseEncounter or (int)CampusAction.LewdReward or (int)CampusAction.SpecialDoorEncounter or PromisedDateAction;

    private bool TryTargetLocation(int targetSeat, out CampusActorLocation location)
    {
        if (!IsManualPlayer(targetSeat) || ManualPlayerFollowingActivity)
            return _world.Locations.TryGetValue(targetSeat, out location);

        location = _callbacks.PlayerLocation();

        return true;
    }

    private void PlayPublicVoiceCue(int speakerSeat, int room, CampusLowTalk.PublicVoiceCue cue)
    {
        if (_callbacks.PlayPublicVoice is { } play && CampusLowTalk.PublicVoice(_class.Roster[speakerSeat].Personality, cue, _callbacks.ReadMember) is { } voice && play(speakerSeat, room, voice) is { } playback && !playback.Remaining(Clock).HasValue && !_publicVoices.Contains(playback))
            _publicVoices.Add(playback);
    }

    private bool TryStartTimedSpeech(Routine routine, CampusSpeechLine line)
    {
        PendingRoutineVoice? pending = routine.PendingVoice;

        if (pending is null || pending.Line != line || pending.Variant != routine.VoiceVariant)
        {
            routine.PendingVoice = null;
            int room = _world.Location(line.SpeakerSeat)?.Room ?? NoRoutineRoom;

            var cue = new CampusSpeechCue(line.SpeakerSeat, room, line.Voice(routine.VoiceVariant), line.AboutSeat)
            {
                ExchangeItemNames = line.ExchangeItemNames,
                MeetingRoom = routine.Plan.Action == (int)CampusAction.MeetLater ? (CampusRoom?)routine.Plan.OrderRoom : null
            };

            if (_callbacks.PrepareSpeech?.Invoke(cue) is { } playback)
            {
                routine.PendingVoice = new PendingRoutineVoice(line, routine.VoiceVariant, playback);
                playback.IsPendingForOwner = IsPending;

                bool IsPending() => _routines.GetValueOrDefault(routine.Seat) == routine && routine.PendingVoice?.Playback == playback;
            }
        }

        double? duration = routine.PendingVoice is { } waiting ? waiting.Playback.Remaining(Clock) : 0;

        if (!duration.HasValue)
        {
            routine.Until = Clock;

            return true;
        }

        routine.PendingVoice = null;
        routine.VoiceVariant++;

        if (duration.Value <= 0)
            return false;

        routine.Until = Clock + duration.Value;

        return true;
    }

    private void PlayNextLine(Routine routine)
    {
        bool phaseCompleted = routine.Speech.Count == 0;
        var playing = false;

        while (routine.Speech.TryPeek(out CampusSpeechLine line))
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

            if (routine.PendingVoice is { } pending)
                pending.Playback.WhenStarted(StartRefusalGesture);
            else
                StartRefusalGesture();
        }

        if (!playing)
            routine.Until = Clock + ConversationEndDelay;

        void StartRefusalGesture()
        {
            BeginPublicAffectionGesture(routine, (int)CampusResponse.Refused);
        }
    }

    private void EndModuleConversation(Routine routine)
    {
        if (routine.ActiveModuleConversation is not { } conversation)
            return;

        routine.ActiveModuleConversation = null;

        if (routine.EncounterOutcome is { Response: (int)CampusResponse.Accepted } outcome)
            _social.Modules?.EndConversationPair(routine.Seat, conversation.Recipient, conversation.Action, outcome);
        else
            _social.Modules?.EndConversationPair(routine.Seat, conversation.Recipient, conversation.Action);

        if (conversation.Third is { } third)
            _social.Modules?.EndConversation(third, -1, conversation.Action);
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

    private bool ShouldRun(int actorSeat, int currentRoom, NpcPlan plan)
    {
        int action = plan.Action;

        if (plan.Room is AutomaticMaleHomeRoom or AutomaticFemaleHomeRoom && !plan.TargetSeat.HasValue)
            return currentRoom != (int)CampusRoom.Station;

        if (action == (int)CampusAction.InviteToEncounter)
            return _world.Routes.GetRoute(currentRoom, plan.Room).Count > NearbyInviteRouteRoomCount;

        if (action is TogetherForeverAction or MurderAction)
            return false;

        if (action >= 0)
            return true;

        if (actorSeat == GameSession.TeacherSeat)
            return false;

        int teacherRunThresholdOffset = _world.Location(GameSession.TeacherSeat) is { } teacher && teacher.Room == currentRoom ? TeacherWanderRunThresholdOffset : 0;
        int roll = _draw() % WanderRunRollChoices;

        // AA2Play 0x575e10 mood and teacher adjustment for action -1.
        return _social.MoodAxis(actorSeat) switch
        {
            RunningEnergeticMood or RunningArousedMood => roll < EnergeticOrArousedRunThreshold - teacherRunThresholdOffset,
            RunningEmbarrassedMood => roll < EmbarrassedRunThreshold - teacherRunThresholdOffset,
            RunningJealousMood => roll < JealousRunThreshold - teacherRunThresholdOffset,
            RunningAngryMood => roll < AngryRunThreshold - teacherRunThresholdOffset,
            RunningSeriousMood or RunningNormalMood => roll > SeriousOrNormalRunThreshold - teacherRunThresholdOffset,
            RunningSadMood or RunningRelaxedMood => false,
            _ => false
        };
    }

    private float AnimationRate(Routine routine)
    {
        // 56C6A0's PC-identity branch precedes all NPC action/mood/teacher
        // logic, including while auto-PC uses the shared planner.
        if (routine.Seat == _class.PlayerSeat)
            return _world.PlayerAnimationRate(_social);

        // 56C6A0 supplies the same scalar to locomotion and 5589D0 animation advancement.
        float teacher = routine.Seat == GameSession.TeacherSeat ? TeacherAnimationScale : 1;
        float trait = _social.HasTrait(routine.Seat, CampusWorld.RainbowMovementTrait) ? CampusWorld.RainbowMovementRate : 1;
        int? selectedPartner = routine.Plan.Action == StalkFromAfarAction ? routine.OrdinaryLink?.ControllerTarget : routine.Plan.TargetSeat;
        float bonus = selectedPartner is { } partner && (_social.RelationshipLevel(routine.Seat, partner, LocomotionLoveAxis) == LocomotionStrongRelationshipLevel || _social.RelationshipLevel(routine.Seat, partner, LocomotionLikeAxis) == LocomotionStrongRelationshipLevel) ? RelationshipAnimationBonus : 0;

        if (routine.Plan.Action is TogetherForeverAction or MurderAction)
            return (bonus + SpecialAttackAnimationRate) * teacher;

        if (routine.Plan.Action == (int)CampusAction.InviteToEncounter && _world.Location(routine.Seat) is { } location)
        {
            int routeRoomCount = _world.Routes.GetRoute(location.Room, routine.Plan.Room).Count;

            float rate = routeRoomCount switch
            {
                > NearbyInviteRouteRoomCount => DistantInviteAnimationRate,
                NearbyInviteRouteRoomCount => NearbyInviteAnimationRate,
                1 => SingleRoomInviteAnimationRate,
                _ => 1
            };

            return (bonus + rate) * teacher * trait;
        }

        if (routine.Plan.Action != (int)CampusAction.None)
            return (bonus + 1) * teacher * trait;

        if (routine.ObservingFight || routine.PublicReactionEscape || _encounterReactionActors.Contains(routine.Seat))
            return (bonus + ObservationAnimationRate) * teacher * trait;

        _ = _draw(); // 56C8CE consumes a draw even though its result is overwritten.
        int wanderMoodAxis = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? RunningArousedMood : _social.MoodAxis(routine.Seat);
        ReadOnlySpan<float> moodSpeed = [EnergeticWanderAnimationRate, EmbarrassedWanderAnimationRate, JealousWanderAnimationRate, AngryWanderAnimationRate, SadWanderAnimationRate, RelaxedWanderAnimationRate, 1, SeriousWanderAnimationRate, NormalWanderAnimationRate];

        return (bonus + ((uint)wanderMoodAxis < moodSpeed.Length ? moodSpeed[wanderMoodAxis] : 1)) * teacher * trait;
    }

    private float MovementScaleFor(int actorSeat) => actorSeat == _class.PlayerSeat ? 1 : _movementScale;

    private static float FlatDistance(Vector3 from, Vector3 to)
    {
        float deltaX = to.X - from.X;
        float deltaZ = to.Z - from.Z;
        var horizontalOffset = new Vector2(deltaX, deltaZ);

        return horizontalOffset.Length();
    }

    private static Transform3D Face(Transform3D pose, Vector3 targetPosition)
    {
        Vector3 targetOffset = targetPosition - pose.Origin;

        if (targetOffset.X != 0 || targetOffset.Z != 0)
        {
            Vector3 axis = Vector3.Up;
            float angle = Mathf.Atan2(targetOffset.X, targetOffset.Z);
            var facing = new Basis(axis, angle);
            Vector3 origin = pose.Origin;

            return new Transform3D(facing, origin);
        }

        return pose;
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

    internal sealed record TemporaryVisitPose(int Seat, Transform3D Pose);

    private sealed record Gathering(int ActionId, int Initiator, int DestinationRoom, IReadOnlyList<int> Invitees, CampusGroupTask? Group)
    {
        internal CampusDeferredCommand? DeferredFollowCommand;
        internal EncounterGroupState? EncounterGroup;

        internal bool Failed;
        internal bool FollowRoomWalkStarted;
        internal double GroupDialogueUntil;
        internal int? GroupReplySeat;
        internal bool GroupReplyStarted;
        internal double GroupSpeechUntil;
        internal bool GroupTravelComplete;
        internal bool ManualPlayerFollowsInitiator;
        internal bool ManualSpecialDoorTrip;
        internal CampusVoicePlayback? PendingVoice;
        internal int? PlayerChoice;
        internal double? PlayerGroupCallUntil;
        internal double? PlayerGroupTravelDeadline;
        internal bool PresentingResult;
        internal Action<double>? StartVoice;
        internal TemporaryVisitPose[]? VisitReturnPoses;
        internal double VisitUntil;
        internal bool WaitingForChoice;
        internal bool WaitingForPlayerGroupProposal;
        internal bool WaitingToGather;

        internal Gathering(CampusGroupTask group) : this(group.ActionId, group.Initiator, group.DestinationRoom, group.Participants, group)
        {
        }

        internal IEnumerable<int> Seats => Invitees.Prepend(Initiator);

        internal int Partner(int participantSeat) => Group is not null ? NoActivitySeat : participantSeat == Initiator ? Invitees[0] : Initiator;

        internal bool Includes(int participantSeat) => participantSeat == Initiator || Invitees.Contains(participantSeat);
    }

    private sealed record ActiveTalk(int Recipient, int Action, int? Third);
    private sealed record PendingRoutineVoice(CampusSpeechLine Line, int Variant, CampusVoicePlayback Playback);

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