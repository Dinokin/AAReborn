using AAReborn.Rendering.Characters.Shared.Native;

namespace AAReborn.Rendering.Characters.Shared.Face;

internal sealed unsafe class CharacterMouthVariation
{
    private NativeFace.Mouth _state = new()
    {
        Interval = NativeFace.Runtime->InitializeMouth(),
        Previous = 1,
        Target = 1
    };

    internal float Apply(double delta, ref NativeFace.Shimmer light, ref NativeFace.ExpressionInput input) => NativeFace.Runtime->UpdateMouth(ref _state, delta, ref light, ref input);
}