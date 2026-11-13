// Transient native controller state. It is never part of a class save.
internal readonly record struct CampusAiActivity(
    int State = -1,
    int Action = -1,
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
    bool Flag16 = false)
{
    internal static CampusAiActivity Initial
    {
        get
        {
            return new(State: -1, Action: -1, Activity68: -1);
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
