namespace AAReborn.Characters.Rendering.Shared;

internal sealed unsafe class CharacterMouthVariation
{
    private NativeFace.Mouth _state = new() { Interval = NativeFace.Runtime->InitializeMouth(&NativeFace.Draw), Previous = 1, Target = 1 };

    internal float Sample(double delta, float maximum, float minimum, float openness) => NativeFace.Runtime->UpdateMouth(ref _state, delta, new NativeFace.Width(maximum, minimum, openness), &NativeFace.Draw);
}