using AAReborn.Rendering.Characters.Shared.Native;

namespace AAReborn.Rendering.Characters.Shared.Face;

internal sealed unsafe class NativeBlink
{
    private NativeFace.Blink _state;

    public NativeBlink()
    {
        NativeFace.Runtime->InitializeBlink(ref _state, 0);
    }

    public float Update(double delta) => NativeFace.Runtime->UpdateBlink(ref _state, delta);
}