using AAReborn.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private readonly record struct SampledOptics(Color LightColor, bool CastShadows, float Intensity, float LightRange, float Fov, float FocusDistance, float BlurStrength)
    {
        internal static SampledOptics From(PoserItem item) => new(item.LightColor, item.CastShadows, item.Intensity, item.LightRange, item.Fov, item.FocusDistance, item.BlurStrength);
    }
}