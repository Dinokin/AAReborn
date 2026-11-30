using AAReborn.Gameplay.AI;

namespace AAReborn.Characters.Rendering.Shared;

// AA2Play 0x511490 / 0x50DBB0: horizontal tongue/mouth joint variation.
internal sealed class CharacterMouthVariation
{
    private const int MinimumIntervalMilliseconds = 100;
    private const int IntervalRange = 101;
    private const int TransitionMilliseconds = 50;
    private const float TransitionRate = 0.02f;
    private const int CoordinateScale = 10;
    private const float CoordinateUnit = 0.1f;
    private const int NonnegativeRandomMask = 0x7fffffff;
    private const float DefaultMaximum = 1.2f;
    private const float DefaultMinimum = 0.8f;

    private readonly Func<int> _random;
    private uint _elapsed;
    private int _interval;
    private float _previousWidthScale = 1;
    private float _targetWidthScale = 1;

    internal CharacterMouthVariation(Func<int>? random = null)
    {
        // Explicit samples allow isolated tests.
        _random = random ?? CampusRandom.DrawPresentation;
        _interval = NextRandomSample() % IntervalRange + MinimumIntervalMilliseconds;
    }

    internal float Sample(
        int deltaMilliseconds,
        float maximumWidthScale = DefaultMaximum,
        float minimumWidthScale = DefaultMinimum,
        bool enabled = true)
    {
        bool changed = false;
        if (enabled)
        {
            _elapsed = unchecked(_elapsed + (uint)Math.Max(0, deltaMilliseconds));
            if (_elapsed >= _interval)
            {
                _elapsed = 0; // Native discards overshoot and schedules at most one target per call.
                _interval = NextRandomSample() % IntervalRange + MinimumIntervalMilliseconds;
                _previousWidthScale = _targetWidthScale;
                if (float.IsFinite(maximumWidthScale) && float.IsFinite(minimumWidthScale))
                {
                    // x87 multiply then truncation; tenths, not hundredths.
                    int low = (int)((double)minimumWidthScale * CoordinateScale);
                    int high = (int)((double)maximumWidthScale * CoordinateScale);
                    _targetWidthScale = high >= low && (long)high - low < int.MaxValue
                        ? (NextRandomSample() % (high - low + 1) + low) * CoordinateUnit : 1;
                }
                else
                {
                    _targetWidthScale = 1;
                }

                changed = true;
            }
        }
        float progress = changed ? 0 : Math.Min(_elapsed, TransitionMilliseconds) * TransitionRate;

        return (_targetWidthScale - _previousWidthScale) * progress + _previousWidthScale;
    }

    private int NextRandomSample()
    {
        return _random() & NonnegativeRandomMask;
    }
}
