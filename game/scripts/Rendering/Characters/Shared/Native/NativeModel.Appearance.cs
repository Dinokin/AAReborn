using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Rendering.Characters.Shared.Native;

internal static unsafe partial class NativeModel
{
    internal static void Adjust(ref Transform3D local, ReadOnlySpan<Adjustment> adjustments)
    {
        fixed (Adjustment* changes = adjustments)
        {
            Runtime->Adjust(ref local, changes, adjustments.Length);
        }
    }

    internal static void ScaleHair(Span<HairScale> tracks, byte percent)
    {
        fixed (HairScale* start = tracks)
        {
            Runtime->ScaleHair(start, tracks.Length, percent);
        }
    }

    internal static void ScaleEye(ref Transform3D local, int width, int height)
    {
        Runtime->ScaleEye(ref local, width, height);
    }

    [Flags]
    internal enum AdjustmentMode
    {
        Move = 1,
        Rotate = 2,
        Scale = 4
    }

    internal readonly record struct Adjustment(XaAppearance.BoneKey First, XaAppearance.BoneKey Last, int Percent, AdjustmentMode Mode);

    internal readonly record struct HairScale(Transform3D Rest, Vector3 First, Vector3 Last, Transform3D Pose = default);
}