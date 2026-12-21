using System.Runtime.InteropServices;

namespace AAReborn.Characters.Rendering.Shared;

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct CharacterExpressionTransition
{
    private NativeFace.Transition _eyes, _mouth, _brow;
    private double _milliseconds;
    internal float EyeWeight, MouthWeight, BrowWeight, MouthSample;

    internal CharacterFaceExpression Select(in CharacterFaceExpression expression)
    {
        NativeFace.Runtime->Select(ref this, expression.Eyes, expression.Mouth, expression.Brow);

        return expression with
        {
            PreviousEyes = _eyes.Previous,
            PreviousMouth = _mouth.Previous,
            PreviousBrow = _brow.Previous
        };
    }

    internal void Advance(double delta, in NativeFace.MouthTiming timing)
    {
        NativeFace.Runtime->AdvanceExpression(ref this, delta, timing);
    }
}