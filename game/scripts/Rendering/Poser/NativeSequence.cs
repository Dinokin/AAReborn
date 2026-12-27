using System.Runtime.InteropServices;
using AAReborn.Poser;
using AAReborn.Rendering.Characters.Mmd;
using AAReborn.Rendering.Characters.Shared.Native;
using AAReborn.Rendering.Poser.Motion;
using Godot;

namespace AAReborn.Rendering.Poser;

internal static unsafe class NativeSequence
{
    internal static readonly Api* Runtime = (Api*)NativeAnimation.Sequence;

    internal static void UpdateProps(ReadOnlySpan<ulong> bindings)
    {
        fixed (ulong* first = bindings)
        {
            Runtime->UpdateProps(first, bindings.Length);
        }
    }

    internal static void Transition(ulong rig, ReadOnlySpan<ObjectJoint> objects, Span<JointPose> previous, float? weight = null)
    {
        fixed (ObjectJoint* joints = objects)
        {
            fixed (JointPose* poses = previous)
            {
                var endpoint = new Endpoint(rig, (nint)joints, (nint)poses, previous.Length);

                if (weight is float fraction)
                    Runtime->Blend(endpoint, fraction);
                else
                    Runtime->Capture(endpoint, 0);
            }
        }
    }

    internal readonly record struct ObjectJoint(ulong Spatial, int Index);
    internal readonly record struct JointPose(Quaternion Rotation, Vector3 Scale, Vector3 Origin);
    internal readonly record struct Endpoint(ulong Rig, nint Joints, nint Previous, int Count);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Api
    {
        internal delegate* unmanaged[Cdecl]<ref Prop, int> BindProp;
        internal delegate* unmanaged[Cdecl]<ulong*, int, void> UpdateProps;
        internal delegate* unmanaged[Cdecl]<in Clip, void> Sample;
        internal delegate* unmanaged[Cdecl]<in Face, ref AvatarPose, void> Expressions;
        internal delegate* unmanaged[Cdecl]<in Endpoint, float, void> Capture;
        internal delegate* unmanaged[Cdecl]<in Endpoint, float, void> Blend;
        internal delegate* unmanaged[Cdecl]<ref CameraState, in CameraRequest, ref Sightlines, void> ClearCamera;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<in Timing, double, float> SourceFrame;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<in Timing, double, double> SourceTime;
        internal delegate* unmanaged[Cdecl]<ulong, Target*, Source*, in Ancestors, void> BindTargets;
        internal delegate* unmanaged[Cdecl]<in ObjectJoint, int, PropJoint*, int, int> CaptureJoints;
        internal delegate* unmanaged[Cdecl]<ulong, PropJoint*, int, void> RestoreJoints;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Sightlines
    {
        internal ulong Camera;
        internal Vector3* Points;
        internal Vector3 Fallback;
        internal int Count, Performers;
        internal Performer* Actors;
        internal int ActorCount;
    }

    internal struct Performer
    {
        internal const int SightlineCount = 7;
        internal ulong Rig, Node, Pivot;
        internal Vector3 Offset, Reference;
        internal NativeMmd.FocusGroup FocusGroup;
        internal int HasReference;
        internal fixed int Bones[SightlineCount];
        internal int Clearance;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CameraState
    {
        internal double Frame, Obstructed;
        internal float Source, Fraction;
    }

    internal struct CameraRequest
    {
        internal ulong Sight, Floor;
        internal double Frame;
        internal Vector3 Focus;
        internal int Selected, Cut;
        internal float Source, Scale;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct Timing(double Start, double Length, double In, double Out)
    {
        internal double Speed { get; }
        internal int Repeat { get; }

        internal Timing(AssignmentTiming timing) : this(timing.Start, timing.Length, timing.In, timing.Out)
        {
            Speed = timing.Speed;
            Repeat = timing.Repeat ? 1 : 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Prop
    {
        internal ulong Pivot, Visual, Shape;
        internal int Moving;
        internal Transform3D Placement;
        internal ulong Binding;
    }

    internal enum Interpolation
    {
        Linear = 0,
        Step = 1,
        Cubic = 2
    }

    internal readonly record struct Curve(int Time, int Sample, int Count, Interpolation Mode);

    internal enum BindResult
    {
        Success = 0,
        InvalidHeight = 1,
        Incompatible = 2
    }

    internal readonly record struct Ancestors(nint Poses, int TargetCount);

    internal struct Source
    {
        internal Transform3D Rest;
        internal int Start, Count, Human, Parent;
        internal BindResult Result;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Target
    {
        internal ulong Spatial;
        internal Transform3D Rest;
        internal Basis Travel;
        internal Vector3 Origin;
        internal Quaternion Orientation;
        internal Quaternion Inverse;
        internal Quaternion Axes;
        internal Vector3 Size;
        internal Vector3 ScaleRatio;
        internal Curve Position;
        internal Curve Rotation;
        internal Curve Scale;
        internal int Index;
    }

    internal struct Clip
    {
        internal float* Times;
        internal Vector4* Samples;
        internal Target* Targets;
        internal ulong Rig;
        internal int Count;
        internal float Seconds;
        internal int Restore;
    }

    internal enum AvatarPreset
    {
        Aa = 0,
        Ih = 1,
        Ou = 2,
        Ee = 3,
        Oh = 4,
        Blink = 5,
        BlinkLeft = 6,
        BlinkRight = 7,
        Happy = 8,
        Angry = 9,
        Sad = 10,
        Relaxed = 11,
        Surprised = 12,
        Neutral = 13
    }

    internal readonly record struct AvatarCurve(Curve Range, AvatarPreset Preset);
    internal readonly record struct AvatarPose(Vector2 Gaze, float Left, float Right, float Openness, int Mouth, int Brow);

    internal struct Face
    {
        internal float* Times;
        internal Vector4* Samples;
        internal AvatarCurve* Curves;
        internal int Count;
        internal float Seconds;
        internal PoserGltfMotion.Channels Channels;
        internal Curve Look;
        internal Vector2 Limit;
    }
}