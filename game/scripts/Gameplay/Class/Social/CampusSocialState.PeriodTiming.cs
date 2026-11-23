using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int MillisecondsPerSecond = 1000;
    private CampusPeriod? _timingPeriod;
    private int? _queuedPeriodElapsed;

    internal bool HasQueuedPeriodElapsed => _queuedPeriodElapsed.HasValue;

    internal void BeginPeriodTiming(CampusPeriod? period)
    {
        // Period preparation and clock start can both report the same transition.
        if (period.HasValue && _timingPeriod == period)
            return;

        _timingPeriod = period;
        _queuedPeriodElapsed = null;
    }

    internal void QueuePeriodElapsed(int milliseconds)
    {
        _queuedPeriodElapsed = milliseconds;
    }

    internal double? TakePeriodElapsed(CampusPeriod period)
    {
        if (_timingPeriod != period || _queuedPeriodElapsed is not { } milliseconds)
            return null;

        _queuedPeriodElapsed = null;

        return milliseconds / (double)MillisecondsPerSecond;
    }
}
