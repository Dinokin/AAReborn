internal enum CampusAiState
{
    Unknown = -1,
    Idle = 0,
    LocalRoute = 1,
    RoomTravel = 2,
    ContactPursuit = 3,
    NativeTask4 = 4,
    ContactRecipient = 5,
    ContactInitiator = 6,
    Executing = 7,
    LookOnly = 8
}

// Transient native controller state. It is never part of a class save.
internal readonly record struct CampusAiActivity(
    int State = (int)CampusAiState.Unknown,
    int Action = (int)CampusAction.None,
    int? PartnerSeat = null,
    int? ControllerTargetSeat = null,
    int? Motion = null,
    int Activity68 = -1,
    bool Flag2D = false,
    bool Flag2E = false,
    bool F79 = false,
    int? Operation107TargetSeat = null,
    bool? CanBeContacted = null,
    bool Flag14 = false,
    bool Flag16 = false,
    bool Flag32 = false,
    int Activity64 = -1,
    bool Flag33 = false,
    int Activity34 = -1,
    int Activity35 = -1,
    int? Room = null,
    bool Flag31 = false,
    bool Flag20 = false,
    int Activity6C = -1,
    bool Startled = false,
    bool Flag28 = false,
    int Activity50 = -1)
{
    internal static CampusAiActivity Initial
    {
        get
        {
            return new(State: (int)CampusAiState.Unknown, Action: (int)CampusAction.None, Activity68: -1);
        }
    }
}

internal sealed partial class CampusSocialState
{
    internal Func<int, CampusAiActivity>? AiActivitySource
    {
        get; set;
    }

    internal CampusAiActivity AiActivity(int seat)
    {
        return AiActivitySource?.Invoke(seat) ?? CampusAiActivity.Initial;
    }
}
