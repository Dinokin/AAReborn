namespace AAReborn.Characters.Rendering.Shared;

// Native expression indices have independent linear clocks. This deliberately
// retains indices rather than a pose snapshot: interrupting a transition uses
// its last target as the next previous index (60F0A0/60F110/60F180).
internal sealed class CharacterExpressionTransition
{
    internal const int DefaultDurationMilliseconds = 150; // 60CE90: XX+250/+26C/+288 = 0x96.
    private double _begin;
    private bool _complete = true;
    private int _currentExpressionIndex;

    private int _previousExpressionIndex;
    private double _transitionEndMilliseconds;

    public void Select(int expressionIndex, double animationMilliseconds)
    {
        if (expressionIndex == _currentExpressionIndex)
            return;

        _previousExpressionIndex = _currentExpressionIndex;
        _currentExpressionIndex = expressionIndex;
        _begin = animationMilliseconds;
        _transitionEndMilliseconds = animationMilliseconds + DefaultDurationMilliseconds;
        _complete = false;
    }

    // Supply the animation clock, which pauses with playback. Do not use a
    // separate wall clock or ease this fraction: native 60F1D0 uses a quotient.
    public SampledChannel Sample(double animationMilliseconds)
    {
        if (_complete)
            return new SampledChannel(_previousExpressionIndex, 1);

        if (animationMilliseconds >= _transitionEndMilliseconds)
        {
            _complete = true;

            return new SampledChannel(_previousExpressionIndex, 1);
        }

        double elapsed = animationMilliseconds - _begin;
        double duration = _transitionEndMilliseconds - _begin;
        float fraction = duration == 0 || elapsed == 0 ? 0 : (float)(elapsed / duration);

        return new SampledChannel(_previousExpressionIndex, fraction);
    }

    internal enum ChannelState : byte
    {
        Idle = 0,
        Finishing = 1,
        Blending = 2
    }

    internal readonly record struct SampledChannel(int PreviousExpressionIndex, float Progress);
}