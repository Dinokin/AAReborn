namespace AAReborn.Characters.Rendering.Shared;

internal sealed unsafe class CharacterExpressionTransition
{
    private NativeFace.Transition _transition;

    public void Select(int expressionIndex, double animationMilliseconds)
    {
        NativeFace.Runtime->Select(ref _transition, expressionIndex, animationMilliseconds);
    }

    public SampledChannel Sample(double animationMilliseconds)
    {
        return new SampledChannel(_transition.Previous, NativeFace.Runtime->Progress(ref _transition, animationMilliseconds));
    }

    internal readonly record struct SampledChannel(int PreviousExpressionIndex, float Progress);
}