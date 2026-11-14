// Native expression indices have independent linear clocks. This deliberately
// retains indices rather than a pose snapshot: interrupting a transition uses
// its last target as the next previous index (60F0A0/60F110/60F180).
internal sealed class CharacterExpressionTransition
{
    internal const int DefaultDurationMilliseconds = 150; // 60CE90: XX+250/+26C/+288 = 0x96.
    internal enum ChannelState : byte
    {
        Idle = 0, Finishing = 1, Blending = 2
    }
    internal readonly record struct SampledChannel(
        int Previous,
        int Current,
        float Progress,
        ChannelState State)
    {
        public bool IsBlending
        {
            get
            {
                return State == ChannelState.Blending;
            }
        }
    }

    private int _previous;
    private int _current;
    private double _begin;
    private double _end;
    private bool _complete = true;

    public int DurationMilliseconds
    {
        get;
        set;
    } = DefaultDurationMilliseconds;
    public int Current
    {
        get
        {
            return _current;
        }
    }

    public CharacterExpressionTransition(int initialIndex = 0)
    {
        _previous = _current = initialIndex;
    }

    public bool Select(int index, double animationMilliseconds, bool immediate = false)
    {
        if (index == _current)
        {
            return false;
        }

        if (!immediate)
        {
            _previous = _current;
        }

        _current = index;
        _begin = animationMilliseconds;
        _end = animationMilliseconds + Math.Max(DurationMilliseconds, 0);
        _complete = immediate;

        return true;
    }

    // Supply the animation clock, which pauses with playback. Do not use a
    // separate wall clock or ease this fraction: native 60F1D0 uses a quotient.
    public SampledChannel Sample(double animationMilliseconds)
    {
        if (_complete)
        {
            return new(
                _previous,
                _current,
                1,
                ChannelState.Idle);
        }

        if (animationMilliseconds >= _end)
        {
            _complete = true;

            return new(
                _previous,
                _current,
                1,
                ChannelState.Finishing);
        }
        double elapsed = animationMilliseconds - _begin;
        double duration = _end - _begin;
        float fraction = duration == 0 || elapsed == 0 ? 0 : (float)(elapsed / duration);

        return new(
            _previous,
            _current,
            fraction,
            ChannelState.Blending);
    }
}
