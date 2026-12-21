using System.Runtime.InteropServices;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Mmd;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal static unsafe class NativeSequence
{
    internal static readonly Api* Runtime = (Api*)NativeAnimation.Sequence;

    internal static void Place(Placement[] placements)
    {
        fixed (Placement* first = placements)
        {
            Runtime->Place(first, placements.Length);
        }
    }

    internal static Features BlendFace(in Features first, in Features last, float weight)
    {
        Features result = default;
        Runtime->BlendFace(first, last, weight, ref result);

        return result;
    }

    internal static bool SampleGroup(Key[] keys, SceneCurve[] curves, double seconds)
    {
        fixed (Key* timeline = keys)
        {
            fixed (SceneCurve* channels = curves)
            {
                return Runtime->SampleGroup(timeline, channels, curves.Length, new Timeline(seconds, PoserSequence.TimeTolerance)) != 0;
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

    internal static MotionSelection SelectMotions(ReadOnlySpan<MotionTrack> tracks, double time, bool final, int previous = -1)
    {
        MotionSelection selection;

        fixed (MotionTrack* entries = tracks)
        {
            Runtime->Motions(entries, tracks.Length, new MotionRequest(time, final ? 1 : 0, previous), &selection);
        }

        return selection;
    }

    internal static void AdvanceStars(ref double phase, double delta)
    {
        Runtime->Stars(ref phase, delta);
    }

    internal static void ApplyAmbient(ulong environment, ReadOnlySpan<AmbientLight> lights, float defaultEnergy)
    {
        fixed (AmbientLight* entries = lights)
        {
            Runtime->Ambient(environment, entries, lights.Length, defaultEnergy);
        }
    }

    internal static void RestoreCamera(Camera3D camera, Camera3D? editor, bool clearLens = true)
    {
        Runtime->RestoreCamera(camera.GetInstanceId(), editor?.GetInstanceId() ?? 0, clearLens ? 1 : 0);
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

    [StructLayout(LayoutKind.Sequential)]
    internal struct Api
    {
        internal delegate* unmanaged[Cdecl]<ref Prop, int> BindProp;
        internal delegate* unmanaged[Cdecl]<ulong, void> UpdateProp;
        internal delegate* unmanaged[Cdecl]<in Clip, void> Sample;
        internal delegate* unmanaged[Cdecl]<in Layer, void> Blend;
        internal delegate* unmanaged[Cdecl]<in Face, ref AvatarPose, void> Expressions;
        internal delegate* unmanaged[Cdecl]<Placement*, int, void> Place;
        internal delegate* unmanaged[Cdecl]<in Features, in Features, float, ref Features, void> BlendFace;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<Key*, int, in Timeline, Interval*, void> Select;
        internal delegate* unmanaged[Cdecl]<ref Sightlines, in Performer, void> Collect;
        internal delegate* unmanaged[Cdecl]<ref CameraState, in CameraRequest, in Sightlines, void> ClearCamera;
        internal delegate* unmanaged[Cdecl]<ScalarRange*, float*, int, void> Scalars;
        internal delegate* unmanaged[Cdecl]<ulong, in Light, int, void> Illuminate;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<in Timing, double, int, int> Contains;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<in Timing, double, double> SampleTime;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<in Timing, double, float> SourceFrame;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<ref Clock, double, double, void> Seek;
        internal delegate* unmanaged[Cdecl]<ref Clock, in Music, Timing*, int> SyncMusic;
        internal delegate* unmanaged[Cdecl]<ref Clock, in Tick, Event> Advance;
        internal delegate* unmanaged[Cdecl]<ref Target, in Source, BindResult> BindTarget;
        internal delegate* unmanaged[Cdecl]<MotionTrack*, int, in MotionRequest, MotionSelection*, void> Motions;
        internal delegate* unmanaged[Cdecl]<ulong, ulong, in Lens, void> ApplyLens;
        internal delegate* unmanaged[Cdecl]<ulong, ulong, int, void> RestoreCamera;
        internal delegate* unmanaged[Cdecl]<FaceState*, FaceInput*, FaceOverride*, int, void> ResolveFace;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<PerformanceState*, TrackEnd*, int, void> Duration;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<PerformanceState*, PerformanceAction, double, int, int> Perform;
        internal delegate* unmanaged[Cdecl]<ulong, AmbientLight*, int, float, void> Ambient;
        internal delegate* unmanaged[Cdecl]<ulong, in SkySettings, void> Background;
        internal delegate* unmanaged[Cdecl]<Celestial*, void> CelestialLight;
        internal delegate* unmanaged[Cdecl]<ref double, double, void> Stars;
        internal delegate* unmanaged[Cdecl]<in LayerTarget, ref Layer, int> ApplyLayer;
        internal delegate* unmanaged[Cdecl]<Key*, SceneCurve*, int, in Timeline, int> SampleGroup;
        internal delegate* unmanaged[Cdecl]<double, double, ClipSpan*, int, double> SequenceEnd;
        internal delegate* unmanaged[Cdecl]<ref Clock, in PlaybackLength, double*, int, Event> UpdateDuration;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<in Clock, double, double, double> Resume;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<in Clock, int> MotionActive;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Sightlines
    {
        internal ulong Camera;
        internal Vector3* Points;
        internal Vector3 Fallback;
        internal int Count, Performers;
    }

    internal readonly record struct Performer(ulong Rig, Transform3D World, nint Bones, int Count);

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

    internal enum Event
    {
        Advance = 0,
        Seek = 1,
        Resync = 2,
        Finish = 3,
        Music = 4,
        ResyncFinish = 5,
        ResyncMusic = 6
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Clock
    {
        internal double Frame;
        private double _boundary, _origin, _rate, _latency, _audioSpeed, _motionEnd;
        internal double End;
        internal readonly bool MotionActive => Runtime->MotionActive(this) != 0;
    }

    internal enum PerformanceAction
    {
        Bind = 0,
        Seek = 1,
        Finish = 2,
        Physics = 3,
        Running = 4,
        Body = 5
    }

    internal readonly record struct ClipSpan(double Start, double Length);
    internal readonly record struct PlaybackLength(TrackEnd Camera, double Sequence, double Audio, int Playing);
    internal readonly record struct TrackEnd(double Duration, int LastFrame);

    [StructLayout(LayoutKind.Sequential)]
    internal struct PerformanceState
    {
        internal double End;
        internal bool Holding, Running, PendingHold, NeedsReset, BeforeBody;

        internal void SetDuration(ReadOnlySpan<TrackEnd> tracks)
        {
            fixed (PerformanceState* state = &this)
            {
                fixed (TrackEnd* entries = tracks)
                {
                    Runtime->Duration(state, entries, tracks.Length);
                }
            }
        }

        internal bool Step(PerformanceAction action, double frame, bool enabled = false)
        {
            fixed (PerformanceState* state = &this)
            {
                return Runtime->Perform(state, action, frame, enabled ? 1 : 0) != 0;
            }
        }
    }

    internal readonly record struct MotionTrack(Timing Timing, MotionChannels Channels);
    internal readonly record struct MotionRequest(double Time, int FinalFrame, int Previous);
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

    internal readonly record struct Music(ulong Player, double Length, double Speed, int Enabled);

    internal readonly record struct Tick(ulong Player, double Delta, double Speed, double Last)
    {
        internal double Start { get; init; }
        internal double End { get; init; }
        internal int Loop { get; init; }
    }

    internal readonly record struct ScalarRange(float First, float Last, float Weight)
    {
        internal ScalarRange(float constant) : this(constant, constant, 0)
        {
        }
    }

    internal readonly record struct AmbientLight(ulong Pivot, Color Tint, float Intensity);
    internal readonly record struct SkySettings(float Brightness, float Rotation, float Bloom);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Celestial
    {
        internal ulong Sky, Light, Density, Flare;
        internal float Azimuth, Elevation, Diameter, Cover, Strength, Rotation, Brightness, Twinkle, LensFlare;
        internal bool Night, Shadows, UpdateDisc, UpdateTwinkle;
    }

    internal readonly record struct Lens(float Fov, float Focus, float Blur);

    internal readonly record struct Light(Color Color, float Intensity, float Range, float Fov)
    {
        internal int Shadows { get; init; }
    }

    internal readonly record struct VectorRange(Vector3 First, Vector3 Last, float Weight);

    internal struct Placement
    {
        internal ulong Node;
        internal VectorRange Position;
        internal VectorRange Rotation;
        internal VectorRange Scale;
        internal VectorRange Shear;
        internal int Rotating;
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

    internal readonly record struct Source(ulong Rig, Transform3D Rest, nint Parents, int Count)
    {
        internal int Human { get; init; }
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

    internal struct LayerTarget
    {
        internal ulong Rig;
        internal Transform3D* FullPose;
        internal int Count, IsPose, FullPoseActive;
    }

    internal struct Layer
    {
        internal JointRange* Ranges;
        internal Transform3D* Basis;
        internal CharacterSkeleton.JointPose* Output;
        internal int Count;
        internal float Weight;
        internal float Influence;
        internal int AddFrom;
        internal int AddTo;
    }
}