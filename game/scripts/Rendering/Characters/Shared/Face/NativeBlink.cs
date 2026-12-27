namespace AAReborn.Rendering.Characters.Shared;

internal sealed unsafe class NativeBlink
{
    private NativeFace.Blink _state;

    public NativeBlink()
    {
        NativeFace.Runtime->InitializeBlink(ref _state, 0);
    }

    public float Update(double delta) => NativeFace.Runtime->UpdateBlink(ref _state, delta);
}