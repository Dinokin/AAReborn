using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal readonly record struct CampusGroupReply(CampusResponse Response, bool TimedOut);

internal sealed class CampusGroupInvitation(CampusGroupTask task)
{
    private const double ReplySeconds = 10;
    private double _remaining;
    private CampusResponse? _pending;

    internal CampusGroupTask Task { get; } = task;

    internal void BeginReply()
    {
        _remaining = ReplySeconds;
    }

    internal void Choose(CampusResponse response)
    {
        _pending ??= response;
    }

    internal CampusGroupReply? Tick(double delta)
    {
        _remaining -= delta;
        // 5A0720 resolves expiry before a same-frame choice, even with Pardon available.
        if (_remaining <= 0)
            return new(CampusResponse.Refused, true);

        return _pending is { } response ? new(response, false) : null;
    }
}
