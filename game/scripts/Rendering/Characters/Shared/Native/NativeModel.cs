using System.Runtime.InteropServices;
using AAReborn.Characters.Appearance;
using Godot;

namespace AAReborn.Rendering.Characters.Shared.Native;

internal static unsafe partial class NativeModel
{
    private static readonly Api* Runtime = (Api*)NativeApi.Model;

    internal static Transform3D FitHead(Transform3D neck, byte size, byte length, Transform3D? rest = null)
    {
        Transform3D basis = rest.GetValueOrDefault();
        Runtime->FitHead(ref neck, size, length, rest.HasValue ? &basis : null);

        return neck;
    }

    internal static Vector3 FitWaist(int figure, int size)
    {
        Vector3 scale;
        Runtime->FitWaist(figure, size, &scale);

        return scale;
    }

    internal static CharacterModel.RibbonFit FitRibbons(int figure, byte size, byte height)
    {
        CharacterModel.RibbonFit rotations;
        Runtime->FitRibbons(figure, size, height, &rotations);

        return rotations;
    }

    internal static void FitChest(Span<ChestRange> ranges, int size)
    {
        fixed (ChestRange* entries = ranges)
        {
            Runtime->FitChest(entries, ranges.Length, size);
        }
    }

    internal static void BindSkin(Skin? skin, Span<SkinBind> bindings, int? frameBone)
    {
        fixed (SkinBind* entries = bindings)
        {
            int joint = frameBone.GetValueOrDefault();
            Runtime->BindSkin(skin?.GetInstanceId() ?? 0, entries, bindings.Length, frameBone.HasValue ? &joint : null);
        }
    }

    internal static AauSrt AdjustSlider(AauSrt target, in AauSrt adjustment, AauSliderOperation operation)
    {
        if (Runtime->AdjustSlider(&target, adjustment, operation) == 0)
            throw new ArgumentOutOfRangeException(nameof(operation));

        return target;
    }

    internal static Transform3D ComposeSlider(in AauSrt slider, bool frame)
    {
        Transform3D transform;
        Runtime->ComposeSlider(slider, frame ? 1 : 0, &transform);

        return transform;
    }

    internal static SliderResult PreviewSlider(in SliderPreview input)
    {
        SliderResult result;
        Runtime->PreviewSlider(input, &result);

        return result;
    }

    internal static void BindRest(Skin skin, ReadOnlySpan<RestBind> bindings)
    {
        fixed (RestBind* entries = bindings)
        {
            Runtime->BindRest(skin.GetInstanceId(), entries, bindings.Length);
        }
    }

    internal static Transform3D Inverse(Transform3D frame)
    {
        Runtime->Inverse(ref frame);

        return frame;
    }

    internal static void ComposeHierarchy(Span<ModelFrame> frames)
    {
        fixed (ModelFrame* start = frames)
        {
            Runtime->ComposeHierarchy(start, frames.Length);
        }
    }

    internal static void SliderModifiers(ReadOnlySpan<SliderChange> changes, Span<SliderTarget> targets, bool frame)
    {
        fixed (SliderChange* input = changes)
        {
            fixed (SliderTarget* output = targets)
            {
                if (Runtime->SliderModifiers(input, changes.Length, output, new SliderLayout(targets.Length, frame ? 1 : 0)) == 0)
                    throw new InvalidOperationException("Invalid slider adjustment.");
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct ChestRange(Transform3D First, Transform3D Last, int Present);

    internal readonly record struct ModelFrame(Transform3D Pose, int Parent);
    internal readonly record struct SliderChange(AauSrt Adjustment, int Target, AauSliderOperation Operation);
    internal readonly record struct SliderTarget(AauSrt Combined, Transform3D Pose = default);
    private readonly record struct SliderLayout(int Count, int Frame);

    [StructLayout(LayoutKind.Sequential)]
    internal struct SkinBind
    {
        internal Transform3D Bind, Modifier, Open, Closed;
        internal int Joint, Modified, HasOpen, HasClosed;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct SliderPreview(AauSrt Baseline, AauSrt Factors, AauSrt Delta, Basis Offset)
    {
        internal int Frame { get; init; }
    }

    internal readonly record struct SliderResult(Transform3D Modifier, Vector3 Translation);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct RestBind(Transform3D Pose, int Joint);

    [StructLayout(LayoutKind.Sequential)]
    private struct Api
    {
        internal delegate* unmanaged[Cdecl]<ref Transform3D, int, int, Transform3D*, void> FitHead;
        internal delegate* unmanaged[Cdecl]<int, int, Vector3*, void> FitWaist;
        internal delegate* unmanaged[Cdecl]<int, int, int, CharacterModel.RibbonFit*, void> FitRibbons;
        internal delegate* unmanaged[Cdecl]<ChestRange*, int, int, void> FitChest;
        internal delegate* unmanaged[Cdecl]<ulong, SkinBind*, int, int*, void> BindSkin;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<ref Transform3D, void> Inverse;
        internal delegate* unmanaged[Cdecl]<ModelFrame*, int, void> ComposeHierarchy;
        internal delegate* unmanaged[Cdecl]<ulong, RestBind*, int, void> BindRest;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<AauSrt*, in AauSrt, AauSliderOperation, int> AdjustSlider;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<in AauSrt, int, Transform3D*, void> ComposeSlider;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<in SliderPreview, SliderResult*, void> PreviewSlider;
        internal delegate* unmanaged[Cdecl]<SliderChange*, int, SliderTarget*, SliderLayout, int> SliderModifiers;
        internal delegate* unmanaged[Cdecl]<ref Transform3D, Adjustment*, int, void> Adjust;
        internal delegate* unmanaged[Cdecl]<HairScale*, int, int, void> ScaleHair;
        internal delegate* unmanaged[Cdecl]<ref Transform3D, int, int, void> ScaleEye;
    }
}