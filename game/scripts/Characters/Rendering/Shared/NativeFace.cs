using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AAReborn.Gameplay.AI;
using Godot;
using static AAReborn.Formats.Original.CharacterGazeFormat;

namespace AAReborn.Characters.Rendering.Shared;

internal static unsafe class NativeFace
{
    internal static readonly Api* Runtime = (Api*)NativeAnimation.Face;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    internal static int Draw() => CampusRandom.Draw();

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static float PauseDraw() => Random.Shared.NextSingle();

    internal static float PreviewBlink(ref float clock, double delta) => Runtime->PreviewBlink(ref clock, (float)delta, &PauseDraw);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Api
    {
        internal delegate* unmanaged[Cdecl]<ref Clock, Controller*, in GazeInput, Transform3D*, void> Neck;
        internal delegate* unmanaged[Cdecl]<ref Clock, Controller*, in GazeInput, Transform3D*, void> Eyes;
        internal delegate* unmanaged[Cdecl]<ref Blink, int, delegate* unmanaged[Cdecl]<int>, void> InitializeBlink;
        internal delegate* unmanaged[Cdecl]<ref Blink, double, delegate* unmanaged[Cdecl]<int>, float> UpdateBlink;
        internal delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<int>, uint> InitializeMouth;
        internal delegate* unmanaged[Cdecl]<ref Mouth, double, in Width, delegate* unmanaged[Cdecl]<int>, float> UpdateMouth;
        internal delegate* unmanaged[Cdecl]<ref Shimmer, double, float> UpdateShimmer;
        internal delegate* unmanaged[Cdecl]<ref Transition, int, double, void> Select;
        internal delegate* unmanaged[Cdecl]<ref Transition, double, float> Progress;
        internal delegate* unmanaged[Cdecl]<float, float, float, float> Coordinate;
        internal delegate* unmanaged[Cdecl]<KeyValuePair<int, Vector3>*, int, ref Brow, void> SampleBrow;
        internal delegate* unmanaged[Cdecl]<in Morph, float*, float*, float*, void> MorphWeights;
        internal delegate* unmanaged[Cdecl]<in Vector3, float*, float*, float*, void> PhotoWeights;
        internal delegate* unmanaged[Cdecl]<Key*, float*, float*, void> Accumulate;
        internal delegate* unmanaged[Cdecl]<ref Transform3D, in Transform3D, in Transform3D, in Vector3, void> Target;
        internal delegate* unmanaged[Cdecl]<ref Transform3D, in Vector2, void> Editor;
        internal delegate* unmanaged[Cdecl]<ref Tongue, in Basis, in Basis, Vector3*, void> BindTongue;
        internal delegate* unmanaged[Cdecl]<in MouthPose, float> TongueFrame;
        internal delegate* unmanaged[Cdecl]<ref Tongue, ref Transform3D, MouthPose*, void> TonguePose;
        internal delegate* unmanaged[Cdecl]<ref Tongue, in MouthPose, in TongueBatch, void> ApplyTongue;
        internal delegate* unmanaged[Cdecl]<ref float, float, delegate* unmanaged[Cdecl]<float>, float> PreviewBlink;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Clock
    {
        internal double Fraction;
        internal uint Duration, Delay, Elapsed, DelayElapsed;
        internal int Active, Away, Region, Initialized;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Controller
    {
        internal Transform3D Current, Previous, Cached, Damped;
        internal int Side;
    }

    internal readonly record struct Limits(GazeAlgorithm Algorithm, float YawNegative, float YawPositive, float PitchNegative, float PitchPositive, uint Duration, uint Delay, float Gain, float Tolerance, uint EnterDuration, uint EnterDelay, uint ReturnDuration, uint ReturnDelay)
    {
        internal Limits(Parameters source) : this(source.Algorithm, source.YawNegative, source.YawPositive, source.PitchNegative, source.PitchPositive, source.Duration, source.Delay, source.Gain, source.Tolerance, source.EnterDuration, source.EnterDelay, source.ReturnDuration, source.ReturnDelay)
        {
        }
    }

    internal readonly record struct GazeInput(double Delta, Limits Selected, Limits Previous, Vector3 Target, float Convergence, float Openness, int Changed);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Blink
    {
        internal double Clock;
        internal int Due, Duration, Repeat, Phase;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Mouth
    {
        internal double Fraction;
        internal uint Elapsed, Interval;
        internal float Previous, Target;
    }

    internal readonly record struct Width(float Maximum, float Minimum, float Openness);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Shimmer
    {
        internal double Fraction;
        internal uint Clock;
        internal int Phase;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Transition
    {
        internal double Begin, End;
        internal int Previous, Current, Active;
    }

    internal record struct Brow(float Openness, float Maximum, int Expression, Vector3 Position);
    internal readonly record struct Morph(float Eyes, float Mouth, float EyeBlend, float MouthBlend, float BrowBlend);
    internal readonly record struct Key(int First, int Last, float Fraction);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Tongue
    {
        internal Basis RotationAxes, TranslationAxes;
        internal Vector3 ForwardTravel, DownwardTravel, ExtensionTravel;
        internal Transform3D Base, Motion;
        internal float Extension, Width;
        internal int HasMotion;
    }

    internal readonly record struct TongueJoint(int Track, int Root, Transform3D Rest);
    internal readonly record struct TongueBatch(ulong Rig, nint Joints, nint Samples, Transform3D Head, int Count, int WidthBone);

    internal readonly record struct MouthPose(float Openness, float Maximum, float Minimum, float Weight, float Drop, int Expression, int Timed, int Keyed);
}