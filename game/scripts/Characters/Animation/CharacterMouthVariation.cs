// AA2Play 0x511490 / 0x50DBB0: horizontal tongue/mouth joint variation.
internal sealed class CharacterMouthVariation
{
    private readonly Func<int> _random;
    private uint _elapsed;
    private int _interval;
    private float _previous = 1;
    private float _target = 1;

    internal CharacterMouthVariation(Func<int>? random = null)
    {
        // Explicit samples allow isolated tests; runtime shares the native CRT stream.
        _random = random ?? CampusRandom.Shared.Draw;
        _interval = Next() % 101 + 100;
    }

    internal float Sample(
        int deltaMilliseconds,
        float maximum = 1.2f,
        float minimum = 0.8f,
        bool enabled = true)
    {
        bool changed = false;
        if (enabled)
        {
            _elapsed = unchecked(_elapsed + (uint)Math.Max(0, deltaMilliseconds));
            if (_elapsed >= _interval)
            {
                _elapsed = 0; // Native discards overshoot and schedules at most one target per call.
                _interval = Next() % 101 + 100;
                _previous = _target;
                if (float.IsFinite(maximum) && float.IsFinite(minimum))
                {
                    // x87 multiply then truncation; tenths, not hundredths.
                    int low = (int)((double)minimum * 10);
                    int high = (int)((double)maximum * 10);
                    _target = high >= low && (long)high - low < int.MaxValue
                        ? (Next() % (high - low + 1) + low) * 0.1f : 1;
                }
                else
                {
                    _target = 1;
                }

                changed = true;
            }
        }
        float progress = changed ? 0 : Math.Min(_elapsed, 50) * 0.02f;

        return (_target - _previous) * progress + _previous;
    }

    private int Next()
    {
        return _random() & 0x7fffffff;
    }
}
