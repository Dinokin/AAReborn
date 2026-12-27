using System.Runtime.InteropServices;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;
using LoopClock = AAReborn.Rendering.Characters.Shared.Native.NativePlayback.LoopClock;

namespace AAReborn.Rendering.Characters.HighDetail.Encounter;

internal sealed partial class EncounterMotion
{
    private static readonly unsafe EncounterApi* Runtime = (EncounterApi*)NativeApi.Encounter;

    private readonly record struct FitRequest(int Index, Transform3D Unscaled, Transform3D Baseline, int Bone = -1);

    internal readonly record struct Clip(float Duration, float Start, float End, int Cycles, int Reverse);
    private readonly record struct Playback(double Elapsed, Clip Main, Clip First, Clip Second, float Variation, float Axis, float OverrideFrame);
    internal readonly record struct KeyRange(int Offset, int Count, int Ordered);
    private readonly record struct RotationArc(float Magnitude, float Angle, float Sine);
    private readonly record struct BoundTrack(KeyRange Keys, int Bone, int Upper, int Fit, RotationArc Arc = default);

    private readonly record struct Layer(nint Tracks, nint Keys, int Count, nint Fits = 0);
    private readonly record struct FadeSource(nint Tracks, nint Keys, int Matches, nint Fits);

    private unsafe struct PoseRequest
    {
        internal ulong Rig;
        internal Playback Timing;
        internal Layer Main;
        internal Layer First;
        internal Layer Second;
        internal FadeSource Outgoing;
        internal int* OutgoingByBone;
        internal int MapSize;
        internal Clip Previous;
        internal float FadeStart;
        internal float FadeSeconds;
        internal float MouthOrigin;
        internal int Reset;
        internal int Neck;
        internal int Anatomy;
        internal int Pelvis;
        internal Transform3D NeckInverse;
        internal Transform3D FromPelvis;
        internal float RelativeFrame;
        internal NativeRig.HeadPiece* Head;
        internal int PieceCount;
    }

    private readonly record struct Bindings(nint Tracks, int Count);
    private readonly record struct Baseline(ulong Rig, nint Poses, int Count);

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct EncounterApi
    {
        internal delegate* unmanaged[Cdecl]<in Clip, double, float> Frame;
        internal delegate* unmanaged[Cdecl]<NativeAnimation.TransformKeyframe*, KeyRange*, in Clip, Transform3D*, int, void> Initial;
        internal delegate* unmanaged[Cdecl]<FitRequest*, int, ulong, void> Fit;
        internal delegate* unmanaged[Cdecl]<PoseRequest*, int> Apply;
        internal delegate* unmanaged[Cdecl]<ref LoopClock, in Clip, double, void> Advance;
        internal delegate* unmanaged[Cdecl]<in Baseline, Bindings*, int, void> ResetTracks;
        internal delegate* unmanaged[Cdecl]<in Bindings, in Bindings, int*, int, int> BindFade;
        internal delegate* unmanaged[Cdecl]<ref EncounterClock, double, EncounterPhase, ref EncounterTick, void> Encounter;
        internal delegate* unmanaged[Cdecl]<ref PositionClockState, double, ulong, in VariationInput, void> SamplePosition;
    }

    internal enum EncounterPhase
    {
        Plain = 0,
        Loop = 1,
        Completion = 2,
        Recovery = 3
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PositionClockState
    {
        private EncounterClock _committed;
        private ulong _randomState;
        private long _step;
        internal float Weight;
        internal float Axis;
        private int _second;
        internal readonly bool Second => _second != 0;

        internal unsafe void Sample(double seconds, ulong seed, in VariationInput input)
        {
            Runtime->SamplePosition(ref this, seconds, seed, in input);
        }
    }

    internal readonly record struct VariationInput(Vector2 Durations, EncounterPhase Phase, float MinimumSpeed = EncounterClock.MinimumSpeed, float SpeedRange = EncounterClock.MaximumSpeed - EncounterClock.MinimumSpeed);

    [StructLayout(LayoutKind.Sequential)]
    internal struct LoopAxis
    {
        internal double Remaining;
        internal float CurrentCoordinate;
        private float _rate;
        private float _target;
    }

    internal readonly record struct RoleTick(LoopClock Clock, float Duration, int Cycles);

    [StructLayout(LayoutKind.Sequential)]
    internal struct EncounterTick
    {
        internal Vector2 Durations;
        internal RoleTick First;
        internal RoleTick Second;
        internal int Count;
        internal float MinimumSpeed, SpeedRange;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct EncounterClock
    {
        internal const float MinimumSpeed = .5f;
        internal const float MaximumSpeed = 3.5f;

        internal double Elapsed;
        private double _cooldown;
        internal LoopAxis Amplitude;
        internal LoopAxis Direction;
        internal LoopAxis Ending;
        internal float Speed;
        private float _impulse;
        internal float Weight;
        private int _changed;
        private int _second;

        internal readonly bool Second => _second != 0;

        internal void ResetVariation()
        {
            Amplitude = default;
            Direction = default;
            _impulse = 0;
            _cooldown = 0;
            _changed = 0;
        }

        internal void ChangeSpeed(float difference)
        {
            float speed = Math.Clamp(Speed + difference, MinimumSpeed, MaximumSpeed);
            _impulse += Math.Max(0, speed - Speed);
            _changed = 1;
            Speed = speed;
        }

        internal unsafe void Advance(double seconds, EncounterPhase phase, ref EncounterTick tick)
        {
            tick.MinimumSpeed = MinimumSpeed;
            tick.SpeedRange = MaximumSpeed - MinimumSpeed;
            Runtime->Encounter(ref this, seconds, phase, ref tick);
        }
    }
}