// AA2Play 0x511490 / 0x50DBB0: horizontal tongue/mouth joint variation.
internal sealed class CharacterMouthVariation
{
    private const int MinimumIntervalMilliseconds = 100;
    private const int IntervalRange = 101;
    private const int TransitionMilliseconds = 50;
    private const float TransitionRate = 0.02f;
    private const int CoordinateScale = 10;
    private const float CoordinateUnit = 0.1f;
    private const int RandomMask = 0x7fffffff;
    private const float DefaultMaximum = 1.2f;
    private const float DefaultMinimum = 0.8f;

    private readonly Func<int> _random;
    private uint _elapsed;
    private int _interval;
    private float _previous = 1;
    private float _target = 1;

    internal CharacterMouthVariation(Func<int>? random = null)
    {
        // Explicit samples allow isolated tests; runtime shares the native CRT stream.
        _random = random ?? CampusRandom.Shared.Draw;
        _interval = Next() % IntervalRange + MinimumIntervalMilliseconds;
    }

    internal float Sample(
        int deltaMilliseconds,
        float maximum = DefaultMaximum,
        float minimum = DefaultMinimum,
        bool enabled = true)
    {
        bool changed = false;
        if (enabled)
        {
            _elapsed = unchecked(_elapsed + (uint)Math.Max(0, deltaMilliseconds));
            if (_elapsed >= _interval)
            {
                _elapsed = 0; // Native discards overshoot and schedules at most one target per call.
                _interval = Next() % IntervalRange + MinimumIntervalMilliseconds;
                _previous = _target;
                if (float.IsFinite(maximum) && float.IsFinite(minimum))
                {
                    // x87 multiply then truncation; tenths, not hundredths.
                    int low = (int)((double)minimum * CoordinateScale);
                    int high = (int)((double)maximum * CoordinateScale);
                    _target = high >= low && (long)high - low < int.MaxValue
                        ? (Next() % (high - low + 1) + low) * CoordinateUnit : 1;
                }
                else
                {
                    _target = 1;
                }

                changed = true;
            }
        }
        float progress = changed ? 0 : Math.Min(_elapsed, TransitionMilliseconds) * TransitionRate;

        return (_target - _previous) * progress + _previous;
    }

    private int Next()
    {
        return _random() & RandomMask;
    }
}
