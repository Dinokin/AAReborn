using System.Runtime.InteropServices;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Mmd;
using AAReborn.Formats.Mmd;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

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

    internal static void Place(Placement[] placements)
    {
        fixed (Placement* first = placements)
        {
            Runtime->Place(first, placements.Length);
        }
    }

    internal static void SampleGroup(Key[] keys, SceneCurve[] curves, double seconds)
    {
        fixed (Key* timeline = keys)
        {
            fixed (SceneCurve* channels = curves)
            {
                Runtime->SampleGroup(timeline, channels, curves.Length, new Timeline(seconds, PoserSequence.TimeTolerance));
            }
        }
    }

    internal static Interval Select(ReadOnlySpan<Key> keys, double seconds, double tolerance)
    {
        Interval interval;

        fixed (Key* samples = keys)
        {
            Runtime->Select(samples, keys.Length, new Timeline(seconds, tolerance), &interval);
        }

        return interval;
    }

    internal static MotionSelection SelectMotions(ReadOnlySpan<MotionTrack> tracks, in MotionRequest request)
    {
        if (tracks.IsEmpty && request.Rig == 0)
            return new MotionSelection(new MotionSample(-1, 0), new MotionSample(-1, 0), new MotionSample(-1, 0), new MotionSample(-1, 0))
            {
                Restore = request.Previous
            };

        MotionSelection selection;

        fixed (MotionTrack* entries = tracks)
        {
            if (Runtime->Motions(entries, tracks.Length, request, &selection) == 0)
                throw new InvalidOperationException("The bound sequence rig changed during playback.");
        }

        return selection;
    }

    internal static void SampleScalars(ReadOnlySpan<ScalarRange> ranges, Span<float> result)
    {
        if (ranges.Length != result.Length)
            throw new ArgumentException(nameof(result));

        fixed (ScalarRange* first = ranges)
        {
            fixed (float* output = result)
            {
                Runtime->Scalars(first, output, ranges.Length);
            }
        }
    }

    internal static PerformerFrames SampleFrames(PoserPerformerTracks tracks, double frame)
    {
        if (tracks.BodyTiming is null && tracks.LipsTiming is null && tracks.ExpressionTiming is null && tracks.GazeTiming is null)
            return new PerformerFrames((float)frame, new MmdFaceMotion.Frames((float)frame, (float)frame, (float)frame));

        var timing = new PerformerTracks(tracks.BodyTiming?.Timing ?? default, tracks.LipsTiming?.Timing ?? default, tracks.ExpressionTiming?.Timing ?? default, tracks.GazeTiming?.Timing ?? default);
        PerformerFrames frames;
        Runtime->Frames(&timing, frame, &frames);

        return frames;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Api
    {
        internal delegate* unmanaged[Cdecl]<ref Prop, int> BindProp;
        internal delegate* unmanaged[Cdecl]<ulong*, int, void> UpdateProps;
        internal delegate* unmanaged[Cdecl]<in Clip, void> Sample;
        internal delegate* unmanaged[Cdecl]<in Face, ref AvatarPose, void> Expressions;
        internal delegate* unmanaged[Cdecl]<Placement*, int, void> Place;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<Key*, int, in Timeline, Interval*, void> Select;
        internal delegate* unmanaged[Cdecl]<ref CameraState, in CameraRequest, ref Sightlines, void> ClearCamera;
        internal delegate* unmanaged[Cdecl]<ScalarRange*, float*, int, void> Scalars;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<in Timing, double, float> SourceFrame;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<in Timing, double, double> SourceTime;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<PerformerTracks*, double, PerformerFrames*, void> Frames;
        internal delegate* unmanaged[Cdecl]<ulong, Target*, Source*, in Ancestors, void> BindTargets;
        internal delegate* unmanaged[Cdecl]<MotionTrack*, int, in MotionRequest, MotionSelection*, int> Motions;
        internal delegate* unmanaged[Cdecl]<FaceState*, FaceInput*, FaceOverride*, int, void> ResolveFace;
        internal delegate* unmanaged[Cdecl]<in LayerTarget, Layer*, int, int> ApplyLayers;
        internal delegate* unmanaged[Cdecl]<Key*, SceneCurve*, int, in Timeline, void> SampleGroup;
        internal delegate* unmanaged[Cdecl]<ulong, Snapshot, int, Transform3D*, int> Poses;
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
        internal VmdMotion.FocusGroup FocusGroup;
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
    internal struct SceneCurve
    {
        internal int Offset, Count;
        internal Interval Sample;
    }

    internal readonly record struct Timeline(double Seconds, double Tolerance);
    internal readonly record struct Key(double Time, float Amount);
    internal readonly record struct Interval(int First, int Last, float Weight, float Amount);

    internal readonly record struct PerformerTracks(Timing Body, Timing Lips, Timing Expression, Timing Gaze);
    internal readonly record struct PerformerFrames(float Body, MmdFaceMotion.Frames Face);

    internal readonly record struct MotionTrack(Timing Timing, MotionChannels Channels, int Encounter);

    internal readonly record struct MotionRequest(double Time, double SceneTime, int FinalFrame, int Previous)
    {
        internal ulong Rig { get; init; }
        internal int BoneCount { get; init; }
    }

    internal readonly record struct MotionSample(int Index, float Time);

    internal readonly record struct MotionSelection(MotionSample Body, MotionSample Lips, MotionSample Expression, MotionSample Gaze)
    {
        internal int Restore { get; init; }
    }

    internal readonly record struct Timing(double Start, double Length, double In, double Out)
    {
        internal double Speed { get; init; }
        internal int Repeat { get; init; }
    }

    internal readonly record struct ScalarRange(float First, float Last, float Weight)
    {
        internal ScalarRange(float constant) : this(constant, constant, 0)
        {
        }
    }

    internal readonly record struct VectorRange(Vector3 First, Vector3 Last, float Weight);

    internal struct Placement
    {
        internal ulong Node;
        internal VectorRange Position;
        internal VectorRange Rotation;
        internal VectorRange Scale;
        internal VectorRange Shear;
        internal int Rotating, Visible;
    }

    internal readonly record struct FaceInput(bool Manual, bool Lips, bool Eyes, bool Brows)
    {
        internal bool Gaze { get; init; }
    }

    internal readonly record struct FaceOverride(SequenceChannel Channel, FaceValue First, Features Last, float Weight);

    internal readonly record struct FaceValue(Features Continuous, int Eyes, int Mouth, int Brow)
    {
        internal int TearMode { get; init; }
        internal float TongueSample { get; init; }
        internal int HasTongueSample { get; init; }

        internal static FaceValue From(in PhotoFaceSettings face)
        {
            CharacterFaceExpression expression = face.Expression;

            return new FaceValue(Features.From(face), expression.Eyes, expression.Mouth, expression.Brow)
            {
                TearMode = expression.TearMode,
                TongueSample = expression.PhotoTongueSample.GetValueOrDefault(),
                HasTongueSample = expression.PhotoTongueSample.HasValue ? 1 : 0
            };
        }

        internal PhotoFaceSettings Apply(in CharacterFaceExpression baseline)
        {
            CharacterFaceExpression expression = baseline with
            {
                Eyes = Eyes,
                Mouth = Mouth,
                Brow = Brow,
                TearMode = TearMode,
                PhotoTongueSample = HasTongueSample != 0 ? TongueSample : null,
                Blush = Continuous.Blush,
                BlushLines = Continuous.Lines,
                PhotoGazeDegrees = Continuous.Gaze
            };

            return new PhotoFaceSettings(expression, Continuous.LeftEye, Continuous.RightEye, Continuous.Mouth, Continuous.Tongue);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct FaceState
    {
        internal FaceValue Pose;
        internal CharacterFaceAnimation.SequenceChannels Channels;
        internal MmdFaceMotion.Overrides Keyed;
        private int _active;
        private int _publish;

        internal bool Resolve(ref PhotoFaceSettings face, FaceInput input, ReadOnlySpan<FaceOverride> overrides)
        {
            if (_active == 0 && input == default && overrides.IsEmpty)
                return false;

            Pose = FaceValue.From(face);

            fixed (FaceState* state = &this)
            {
                fixed (FaceOverride* samples = overrides)
                {
                    Runtime->ResolveFace(state, &input, samples, overrides.Length);
                }
            }

            if (_publish == 0)
                return false;

            face = Pose.Apply(face.Expression);

            return true;
        }
    }

    internal readonly record struct Features(float LeftEye, float RightEye, float Mouth, float Tongue, float Blush, float Lines, Vector2 Gaze)
    {
        internal static Features From(in PhotoFaceSettings face) => new(face.LeftEye, face.RightEye, face.Mouth, face.Tongue, face.Expression.Blush, face.Expression.BlushLines, face.Expression.PhotoGazeDegrees);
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
        internal PoserMotion.Channels Channels;
        internal Curve Look;
        internal Vector2 Limit;
    }

    internal readonly record struct JointRange(int Index, Transform3D From, Transform3D To);

    internal enum Snapshot
    {
        Bind = 0,
        Save = 1,
        Restore = 2,
        ReadUnderlying = 3,
        ReadFull = 4,
        Release = 5
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct LayerTarget
    {
        internal NativeAnimation.HeadBinding Head;
        internal NativeAnimation.HeadPiece* Pieces;
        internal JointRange* Ranges;
        internal ulong Rig;
        internal int PieceCount, BoneCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Layer
    {
        internal int First, Count, IsPose;
        internal float Weight;
        internal float Influence;
        internal int AddFrom;
        internal int AddTo;
    }
}