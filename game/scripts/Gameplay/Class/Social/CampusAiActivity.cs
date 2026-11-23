using AAReborn.Gameplay.Actions;

namespace AAReborn.Gameplay.Class.Social;

internal enum CampusAiState
{
    Unknown = -1,
    Idle = 0,
    LocalRoute = 1,
    RoomTravel = 2,
    ContactPursuit = 3,
    TargetTracking = 4,
    ContactRecipient = 5,
    ContactInitiator = 6,
    Executing = 7,
    LookOnly = 8
}

internal enum CampusObservationMode
{
    None = -1,
    Passive = 0,
    Reactive = 1
}

internal enum IdleGreetingPhase
{
    None = -1,
    Alternative = 0,
    Observation = 1
}

// Transient native controller state. It is never part of a class save.
internal readonly record struct CampusAiActivity(
    int AiState = (int)CampusAiState.Unknown,
    int ActionId = (int)CampusAction.None,
    int? PartnerSeat = null,
    int? ControllerTargetSeat = null,
    int? GestureId = null,
    int LinkedPartnerSeat = -1,
    bool ForcedEncounterAggressor = false,
    bool ForcedEncounterRecipient = false,
    bool IsEncounterActive = false,
    int? StalkFromAfarTargetSeat = null,
    bool? CanBeContacted = null,
    bool PreserveActivity = false,
    bool InteractionLocked = false,
    bool HasGroupEncounterPairContext = false,
    CampusObservationMode ObservationMode = CampusObservationMode.None,
    bool HasEncounterContinuation = false,
    int ContinuationWinnerSeat = -1,
    int ContinuationOtherSeat = -1,
    int? RoomId = null,
    bool IsLunchWithdrawn = false,
    bool ObservationPoseActive = false,
    IdleGreetingPhase IdlePosePhase = IdleGreetingPhase.None,
    bool Startled = false,
    bool IsReturningFromPromisedDate = false,
    int PromisedDateOutcome = -1)
{
    internal static CampusAiActivity Initial
    {
        get
        {
            return new(AiState: (int)CampusAiState.Unknown, ActionId: (int)CampusAction.None, LinkedPartnerSeat: -1);
        }
    }
}

internal sealed partial class CampusSocialState
{
    internal CampusAutonomy? ActiveAutonomy { get; set; }

    internal Func<int, CampusAiActivity>? AiActivitySource
    {
        get; set;
    }

    internal CampusAiActivity AiActivity(int actorSeat)
    {
        return AiActivitySource?.Invoke(actorSeat) ?? CampusAiActivity.Initial;
    }
}
