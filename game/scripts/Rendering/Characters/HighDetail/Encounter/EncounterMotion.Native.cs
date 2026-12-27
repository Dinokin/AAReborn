using System.Runtime.InteropServices;
using AAReborn.Formats.Original;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;
using LoopClock = AAReborn.Rendering.Characters.Shared.Native.NativePlayback.LoopClock;

namespace AAReborn.Rendering.Characters.HighDetail.Encounter;

internal sealed partial class EncounterMotion
{
    private static unsafe EncounterApi* Runtime => (EncounterApi*)NativeAnimation.Encounter;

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
        internal NativeAnimation.HeadPiece* Head;
        internal int PieceCount;
    }

    private readonly record struct Bindings(nint Tracks, int Count);
    private readonly record struct Baseline(ulong Rig, nint Poses, int Count);

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct EncounterApi
    {
        internal delegate* unmanaged[Cdecl]<in Clip, double, float> Frame;
        internal delegate* unmanaged[Cdecl]<TransformKeyframe*, KeyRange*, in Clip, Transform3D*, int, void> Initial;
        internal delegate* unmanaged[Cdecl]<FitRequest*, int, ulong, void> Fit;
        internal delegate* unmanaged[Cdecl]<PoseRequest*, int> Apply;
        internal delegate* unmanaged[Cdecl]<ref LoopClock, in Clip, double, void> Advance;
        internal delegate* unmanaged[Cdecl]<in Baseline, Bindings*, int, void> ResetTracks;
        internal delegate* unmanaged[Cdecl]<in Bindings, in Bindings, int*, int, int> BindFade;
        internal delegate* unmanaged[Cdecl]<byte*, TransformKeyframe*, CharacterPose.KeyBlock*, int, void> DecodeKeys;
    }

    internal readonly record struct TransformKeyframe(int Frame, Quaternion Rotation, Vector3 Position, Vector3 Scale);
}