using AAReborn.Rendering.Characters.Shared.Native;

namespace AAReborn.Rendering.Characters.Shared.Face;

internal sealed unsafe class EyeHighlightShimmer
{
    private const uint InitialClock = 25;

    private NativeFace.Shimmer _state = new()
    {
        Clock = InitialClock
    };

    internal ref NativeFace.Shimmer State => ref _state;

    internal void Restart()
    {
        _state.Clock = InitialClock;
    }

    internal float Apply(double seconds, ulong rig, NativeFace.HighlightMode mode) => NativeFace.Runtime->UpdateShimmer(ref _state, seconds, rig, mode);
}