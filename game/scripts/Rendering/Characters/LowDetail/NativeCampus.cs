using System.Runtime.InteropServices;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Rendering.Characters.LowDetail;

internal static unsafe class NativeCampus
{
    internal static readonly Api* Runtime = (Api*)NativeApi.Campus;

    internal static void AddFrames(ulong rig, ReadOnlySpan<Bone> frames)
    {
        fixed (Bone* batch = frames)
        {
            if (Runtime->BindFrames(rig, batch, frames.Length) < 0)
                throw new InvalidOperationException("Invalid campus bone hierarchy.");
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Bone
    {
        internal Transform3D Local;
        internal int Parent, Identity, ScaleHeight;
        internal float Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Api
    {
        internal delegate* unmanaged[Cdecl]<in CampusHairPhysics.Hair, int> Initialize;
        internal delegate* unmanaged[Cdecl]<ulong, in CampusMotion.Binding, int, int> BindMotion;
        internal delegate* unmanaged[Cdecl]<ulong, Bone*, int, int> BindFrames;
        internal delegate* unmanaged[Cdecl]<ulong, in NativeCampusDetail.Binding, int, ulong, int> BindDetail;
        internal delegate* unmanaged[Cdecl]<CampusMotion.FrameRequest*, int, uint, int> Submit;
        internal delegate* unmanaged[Cdecl]<CampusMotion.FrameRequest*, int, uint, void> AdvanceClocks;
        internal delegate* unmanaged[Cdecl]<CampusMotion.FrameRequest*, int, int> ApplyPoses;
        internal delegate* unmanaged[Cdecl]<NativeCampusDetail.Frame*, int, int> DetailBatch;
    }
}