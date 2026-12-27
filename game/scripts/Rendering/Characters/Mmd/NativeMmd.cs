using System.Runtime.InteropServices;
using AAReborn.Formats.Mmd;
using AAReborn.Rendering.Characters.Shared.Native;
using AAReborn.Rendering.Poser;
using Godot;

namespace AAReborn.Rendering.Characters.Mmd;

internal static unsafe class NativeMmd
{
    internal static readonly Api* Runtime = (Api*)NativeApi.Mmd;

    internal enum FocusGroup
    {
        Automatic,
        Manual
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CameraPlacement
    {
        internal Transform3D Placement;
        internal Vector3 Offset;
        internal Vector3 Current;
        internal Vector3 Rest;
        internal float Scale;
        internal int Count;
        internal int ActorCount;
        internal FocusGroup Group;
        internal NativeSequence.Performer* Actors;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ArmFit
    {
        internal Quaternion Upper;
        internal Quaternion Forearm;
        internal Quaternion Hand;
        internal Quaternion Skin;
        internal Vector3 Target;
        internal Vector3 Spread;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct EyeBinding(ulong Rig, nint Eyes, nint Irises, int EyeCount, int IrisCount);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Api
    {
        internal delegate* unmanaged[Cdecl]<in VmdMotion.TrackView, in VmdMotion.TrackView, int> SameMorph;
        internal delegate* unmanaged[Cdecl]<in VmdMotion.TrackView, in VmdMotion.TrackView, int> SameIk;
        internal delegate* unmanaged[Cdecl]<VmdMotion.TrackView*, double, float, int> Cut;
        internal delegate* unmanaged[Cdecl]<void*, float, void> Body;
        internal delegate* unmanaged[Cdecl]<void*, float, void*, void> Face;
        internal delegate* unmanaged[Cdecl]<ulong, in VmdMotion.TrackView, float, ref CameraPlacement, void> Orbit;
        internal delegate* unmanaged[Cdecl]<ulong, void*, int, int> Joints;
        internal delegate* unmanaged[Cdecl]<ulong, int, int, int, float> Scale;
        internal delegate* unmanaged[Cdecl]<void*, in Vector3, void*, int, void> Calibrate;
        internal delegate* unmanaged[Cdecl]<ulong, void*, int, ref ArmFit, int> Arm;
        internal delegate* unmanaged[Cdecl]<ulong, void*, int> Leg;
        internal delegate* unmanaged[Cdecl]<in EyeBinding, in NativeFace.EyeAngles, NativeFace.EyeRotations*, void> BindEyes;
        internal delegate* unmanaged[Cdecl]<ulong, void*, int, void*, int> ReleaseFace;
        internal delegate* unmanaged[Cdecl]<ulong, void*, int, ref NativeFace.EyeAngles, void> ReadGaze;
    }
}