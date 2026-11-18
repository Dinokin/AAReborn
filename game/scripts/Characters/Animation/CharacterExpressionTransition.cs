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
        int PreviousExpressionIndex,
        int CurrentExpressionIndex,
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

    private int _previousExpressionIndex;
    private int _currentExpressionIndex;
    private double _begin;
    private double _transitionEndMilliseconds;
    private bool _complete = true;

    public int DurationMilliseconds
    {
        get;
        set;
    } = DefaultDurationMilliseconds;
    public int CurrentExpressionIndex
    {
        get
        {
            return _currentExpressionIndex;
        }
    }

    public CharacterExpressionTransition(int initialIndex = 0)
    {
        _previousExpressionIndex = _currentExpressionIndex = initialIndex;
    }

    public bool Select(int expressionIndex, double animationMilliseconds, bool immediate = false)
    {
        if (expressionIndex == _currentExpressionIndex)
        {
            return false;
        }

        if (!immediate)
        {
            _previousExpressionIndex = _currentExpressionIndex;
        }

        _currentExpressionIndex = expressionIndex;
        _begin = animationMilliseconds;
        _transitionEndMilliseconds = animationMilliseconds + Math.Max(DurationMilliseconds, 0);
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
                _previousExpressionIndex,
                _currentExpressionIndex,
                1,
                ChannelState.Idle);
        }

        if (animationMilliseconds >= _transitionEndMilliseconds)
        {
            _complete = true;

            return new(
                _previousExpressionIndex,
                _currentExpressionIndex,
                1,
                ChannelState.Finishing);
        }
        double elapsed = animationMilliseconds - _begin;
        double duration = _transitionEndMilliseconds - _begin;
        float fraction = duration == 0 || elapsed == 0 ? 0 : (float)(elapsed / duration);

        return new(
            _previousExpressionIndex,
            _currentExpressionIndex,
            fraction,
            ChannelState.Blending);
    }
}
