using AAReborn.Gameplay.Actions.Activities;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using Godot;

namespace AAReborn.Gameplay.Actions;

internal sealed record CampusAutonomyCheckpoint
{
    internal double Clock { get; init; }
    internal CampusPeriod? Period { get; init; }
    internal float MovementScale { get; init; } = 1;
    internal bool AutoPlayerActive { get; init; }
    internal bool SpecialAttackPending { get; init; }
    internal CampusPeriod? WithdrawalPeriod { get; init; }
    internal int? DoorFollower { get; init; }
    internal SpecialDoorTrip? DoorTrip { get; init; }
    internal CampusAutonomy.PromisedDateActivity? PromisedDate { get; init; }
    internal CampusGatheringCheckpoint[] Gatherings { get; init; } = [];
    internal CampusRoutineCheckpoint[] Routines { get; init; } = [];
    internal CampusPublicContactCheckpoint[] PublicContacts { get; init; } = [];
    internal CampusGroupApproachCheckpoint[] EncounterApproaches { get; init; } = [];
    internal IReadOnlyDictionary<int, double> Ready { get; init; } = new Dictionary<int, double>();
    internal IReadOnlyDictionary<int, int> IdleSecondaryMilliseconds { get; init; } = new Dictionary<int, int>();
    internal IReadOnlyDictionary<int, CampusAutonomy.IdleGreetingPose> IdleGreetingPoses { get; init; } = new Dictionary<int, CampusAutonomy.IdleGreetingPose>();
    internal IReadOnlyDictionary<int, Transform3D> SkipClassPoses { get; init; } = new Dictionary<int, Transform3D>();
    internal int[] LunchWithdrawn { get; init; } = [];
    internal int[] ManualInteractionSeats { get; init; } = [];
    internal IReadOnlyDictionary<int, byte> CommandDeferrals { get; init; } = new Dictionary<int, byte>();
    internal IReadOnlyDictionary<int, int> SpecialDoorPartners { get; init; } = new Dictionary<int, int>();
    internal int[] GreetingStartled { get; init; } = [];
    internal int[] PublicContactIdle { get; init; } = [];
    internal IReadOnlyDictionary<int, CampusAutonomy.EncounterRoleFlags> EncounterRoleFlags { get; init; } = new Dictionary<int, CampusAutonomy.EncounterRoleFlags>();
    internal IReadOnlyDictionary<int, CampusAutonomy.EncounterContinuation> EncounterContinuations { get; init; } = new Dictionary<int, CampusAutonomy.EncounterContinuation>();
    internal int[] EncounterReactionActors { get; init; } = [];
    internal IReadOnlyDictionary<int, double> EncounterObservationTime { get; init; } = new Dictionary<int, double>();
    internal IReadOnlyDictionary<int, double> EncounterParticipantElapsed { get; init; } = new Dictionary<int, double>();
    internal IReadOnlyDictionary<int, int[]> PerceivedSeats { get; init; } = new Dictionary<int, int[]>();
    internal int[] PlanningOrder { get; init; } = [];
    internal NpcPlanner.PlanningCheckpoint? Planning { get; init; }
    internal IReadOnlyDictionary<int, byte> PlannerRetries { get; init; } = new Dictionary<int, byte>();
    internal NpcReactionCheckpoint Reactions { get; init; } = new([], []);
}

internal sealed record CampusRoutineCheckpoint(int Seat, NpcPlan Plan, bool Running)
{
    internal bool Active { get; init; }
    internal int? GatheringIndex { get; init; }
    internal CampusAutonomy.OrdinaryLinkState? OrdinaryLink { get; init; }
    internal CampusAutonomy.LookOnlyTurn? GroupProposalTurn { get; init; }
    internal float AnimationRate { get; init; } = 1;
    internal bool MotionAdvanced { get; init; }
    internal bool MotionPending { get; init; }
    internal bool SummonsEndsMovement { get; init; }
    internal int? ContactTarget { get; init; }
    internal Vector3[] Points { get; init; } = [];
    internal int MotionActionId { get; init; }
    internal CampusAutonomy.RoutineStage Stage { get; init; }
    internal int NextRoom { get; init; }
    internal string? ExitFrame { get; init; }
    internal double Until { get; init; }
    internal double LocalDeadline { get; init; }
    internal int ApproachFollowMilliseconds { get; init; }
    internal int ApproachWaitMilliseconds { get; init; }
    internal bool PublicPursuitInitialized { get; init; }
    internal int PublicPursuitLimitMilliseconds { get; init; }
    internal double PublicPursuitElapsedMilliseconds { get; init; }
    internal bool ObservingFight { get; init; }
    internal bool PublicReactionEscape { get; init; }
    internal bool RoomReaction { get; init; }
    internal bool Accepted { get; init; }
    internal CampusSocialOutcome? EncounterOutcome { get; init; }
    internal bool TravelOnly { get; init; }
    internal bool AutomaticPartingDeparture { get; init; }
    internal bool FollowingPlayer { get; init; }
    internal int LastFollowerRoom { get; init; }
    internal double FollowElapsed { get; init; }
    internal CampusAutonomy.PublicFightObservation? FightObservation { get; init; }
    internal double? RecoveryUntil { get; init; }
}

internal sealed record CampusGatheringCheckpoint(int ActionId, int Initiator, int DestinationRoom, int[] Invitees)
{
    internal CampusGroupTask? Group { get; init; }
    internal bool Failed { get; init; }
    internal bool ManualPlayerFollowsInitiator { get; init; }
    internal bool ManualSpecialDoorTrip { get; init; }
    internal CampusDeferredCommand? DeferredFollowCommand { get; init; }
    internal bool FollowRoomWalkStarted { get; init; }
    internal bool WaitingForChoice { get; init; }
    internal int? PlayerChoice { get; init; }
    internal double GroupSpeechUntil { get; init; }
    internal bool GroupReplyStarted { get; init; }
    internal bool WaitingToGather { get; init; }
    internal bool GroupTravelComplete { get; init; }
    internal bool WaitingForPlayerGroupProposal { get; init; }
    internal double? PlayerGroupCallUntil { get; init; }
    internal int? GroupReplySeat { get; init; }
    internal double? PlayerGroupTravelDeadline { get; init; }
    internal double VisitUntil { get; init; }
    internal CampusAutonomy.TemporaryVisitPose[]? VisitReturnPoses { get; init; }
    internal CampusEncounterGatheringCheckpoint? EncounterGroup { get; init; }
    internal CampusOutingCheckpoint? Outing { get; init; }
    internal CampusAutonomy.NpcGatherPhase? GatherPhase { get; init; }
}

internal sealed record CampusOutingCheckpoint(double StartedAt, int[] StationLegs, CampusAutonomy.NpcOutingPhase Phase)
{
    internal bool ReadinessLatched { get; init; }
    internal bool HomeDeparted { get; init; }
    internal double Until { get; init; }
}

internal sealed record CampusEncounterGatheringCheckpoint(CampusAutonomy.EncounterGroupRoute Route, CampusAutonomy.EncounterGroupPhase Phase, CampusEncounterRequest[] Encounters)
{
    internal CampusGroupTask? UpdatedTask { get; init; }
    internal int? ReplySeat { get; init; }
    internal CampusAutonomy.LookOnlyTurn? LeaderTurn { get; init; }
    internal double FacingUntil { get; init; }
    internal bool Holding { get; init; }
}

internal sealed record CampusPublicContactCheckpoint(int InitiatorRoutine, int Recipient, int RecipientPreviousActionId, int RecipientPreviousAiState)
{
    internal int? PendingMover { get; init; }
    internal bool RecipientInitialized { get; init; }
    internal double WaitMilliseconds { get; init; }
    internal float TurnProgress { get; init; }
    internal float TurnRate { get; init; }
    internal Quaternion TurnFrom { get; init; }
    internal Quaternion TurnTo { get; init; }
}

internal sealed record CampusGroupApproachCheckpoint(CampusEncounterRequest Request, int InitiatorRoutine, int? RecipientRoutine, bool PlayerMovementStarted);