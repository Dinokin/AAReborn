using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.Shared.Face;
using Godot;
using Godot.NativeInterop;
using static AAReborn.Formats.Original.Models.CharacterGazeFormat;

namespace AAReborn.Rendering.Characters.Shared.Native;

internal static unsafe partial class NativeFace
{
    internal const int DirectWeights = -1;
    internal static readonly Api* Runtime = (Api*)NativeAnimation.Face;

    internal static void PreviewBlink(ref float clock, double delta, ulong[] meshes)
    {
        fixed (ulong* bindings = meshes)
        {
            Runtime->PreviewBlink(ref clock, (float)delta, bindings, meshes.Length);
        }
    }

    internal static void WriteVertices(XxVertex[] vertices, VertexMap map, MorphVectors first, MorphVectors last)
    {
        fixed (XxVertex* output = vertices)
        {
            fixed (ushort* mesh = map.Mesh, indices = map.Morph)
            {
                fixed (Vector3* start = first.Positions, end = last.Positions, startNormals = first.Normals, endNormals = last.Normals)
                {
                    var mapping = new Mapping
                    {
                        Vertices = mesh,
                        Indices = indices,
                        Count = map.Mesh.Length,
                        Limit = Math.Min(first.Positions.Length, last.Positions.Length)
                    };

                    var samples = new ShapeMesh
                    {
                        Count = vertices.Length,
                        First = start,
                        Last = end,
                        Amount = map.Blend,
                        FirstNormals = map.Normals ? startNormals : null,
                        LastNormals = endNormals
                    };

                    Runtime->Vertices(output, mapping, samples);
                }
            }
        }
    }

    internal static void Adjust(ref Transform3D local, ReadOnlySpan<Adjustment> adjustments)
    {
        fixed (Adjustment* changes = adjustments)
        {
            Runtime->Adjust(ref local, changes, adjustments.Length);
        }
    }

    internal static AppearanceSelection SelectAppearance(Span<AppearanceKey> keys, in Appearance appearance)
    {
        keys.Sort(static (left, right) => left.Time.CompareTo(right.Time));
        AppearanceSelection selection;

        fixed (AppearanceKey* samples = keys)
        {
            Runtime->SelectAppearance(samples, keys.Length, appearance, &selection);
        }

        return selection;
    }

    internal static ExpressionSelection SelectChannels(in CharacterFaceExpression expression, int style, float[]? eyes, float[]? mouth)
    {
        var source = new ExpressionSource
        {
            Eyes = expression.Eyes,
            PreviousEyes = expression.PreviousEyes,
            Mouth = expression.Mouth,
            PreviousMouth = expression.PreviousMouth,
            Brow = expression.Brow,
            PreviousBrow = expression.PreviousBrow,
            Style = style,
            EyeLimit = expression.EyeOpenness,
            MouthLimit = expression.MouthOpenness,
            MouthMinimum = expression.MouthMinimum,
            Start = expression.TimedMouthStart.GetValueOrDefault(),
            Cycle = expression.TimedMouthStart.HasValue ? CharacterFaceAnimation.TimedMouthCycleFrames : 0
        };

        ExpressionSelection selection;

        fixed (float* eyeTimes = eyes, mouthTimes = mouth)
        {
            Runtime->SelectChannels(source, &selection, eyeTimes, mouthTimes);
        }

        return selection;
    }

    internal static PhotoMouth ResolveMouth(float mouth, float tongue, float? sample)
    {
        PhotoMouth result;
        float authored = sample.GetValueOrDefault();
        Runtime->PhotoMouth(mouth, tongue, sample.HasValue ? &authored : null, &result);

        return result;
    }

    internal enum FaceJointKind
    {
        LeftBrow = 0,
        RightBrow = 1,
        LeftIris = 2,
        RightIris = 3,
        Mouth = 4,
        Tongue = 5
    }

    internal readonly record struct JawMotion(Quaternion Rotation, Vector3 Travel);

    [StructLayout(LayoutKind.Sequential)]
    internal record struct FaceRigs(ulong Face, ulong Tongue, Vector3 Extension, JawMotion Jaw)
    {
        internal ulong Lips;
        private float _baseOpening;
        private int _openingSampled;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct FaceJoint(int bone, FaceJointKind kind)
    {
        internal int Bone = bone;
        internal FaceJointKind Kind = kind;
        private Quaternion _rotation;
        private Vector3 _scale, _origin;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Api
    {
        internal delegate* unmanaged[Cdecl]<ref Clock, Controller*, ref GazeInput, in EyeRig, int> Eyes;
        internal delegate* unmanaged[Cdecl]<ref Blink, int, void> InitializeBlink;
        internal delegate* unmanaged[Cdecl]<ref Blink, double, float> UpdateBlink;
        internal delegate* unmanaged[Cdecl]<uint> InitializeMouth;
        internal delegate* unmanaged[Cdecl]<ref Mouth, double, ref Shimmer, ref ExpressionInput, float> UpdateMouth;
        internal delegate* unmanaged[Cdecl]<ref Shimmer, double, ulong, HighlightMode, float> UpdateShimmer;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<ref CharacterExpressionTransition, int, int, int, void> Select;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<ref CharacterExpressionTransition, double, in MouthTiming, void> AdvanceExpression;
        internal delegate* unmanaged[Cdecl]<in ChannelSampling, Key*, ShapeMesh*, Mapping*, void> SampleChannel;
        internal delegate* unmanaged[Cdecl]<KeyValuePair<int, Vector3>*, int, in Brow, void> ApplyBrow;
        internal delegate* unmanaged[Cdecl]<ref WeightState, ref WeightRequest, in WeightBatch, in FaceFrame, void> MorphWeights;
        internal delegate* unmanaged[Cdecl]<ulong, in Eyes, EyeAngles*, EyePreview*, void> ApplyEyes;
        internal delegate* unmanaged[Cdecl]<ref Tongue, in TongueBinding, in Basis, void> BindTongue;
        internal delegate* unmanaged[Cdecl]<ref Tongue, in MouthInput, MouthExpression*, TongueBatch*, void> ApplyTongue;
        internal delegate* unmanaged[Cdecl]<ref float, float, ulong*, int, void> PreviewBlink;
        internal delegate* unmanaged[Cdecl]<in PaletteBatch, float*, int, void> Palette;
        internal delegate* unmanaged[Cdecl]<ulong, ulong, void> CopyWeights;
        internal delegate* unmanaged[Cdecl]<in ShapeMesh, Vector3*, CharacterFaceAnimation.Side, int> Compose;
        internal delegate* unmanaged[Cdecl]<XxVertex*, in Mapping, in ShapeMesh, void> Vertices;
        internal delegate* unmanaged[Cdecl]<ref Transform3D, Adjustment*, int, void> Adjust;
        internal delegate* unmanaged[Cdecl]<HairScale*, int, int, void> ScaleHair;
        internal delegate* unmanaged[Cdecl]<ref Transform3D, int, int, void> ScaleEye;
        internal delegate* unmanaged[Cdecl]<in Geometry, int, void> CopyGeometry;
        internal delegate* unmanaged[Cdecl]<in SurfaceInput, void> PrepareSurface;
        internal delegate* unmanaged[Cdecl]<XxVertex*, FigureSection*, int, int, void> FitSection;
        internal delegate* unmanaged[Cdecl]<in ChannelSampling, ref Mapping, in VertexSeries, void> SampleVertices;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<in ExpressionSource, ExpressionSelection*, float*, float*, void> SelectChannels;
        internal delegate* unmanaged[Cdecl]<AppearanceKey*, int, in Appearance, AppearanceSelection*, void> SelectAppearance;
        internal delegate* unmanaged[Cdecl]<MaterialUpdate*, int, in MaterialParameters, void> SubmitMaterials;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<int, float, float, float> BrowTime;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<float, float, float*, PhotoMouth*, void> PhotoMouth;
        internal delegate* unmanaged[Cdecl]<ShadowPair*, int, void> SyncCasters;
        internal delegate* unmanaged[Cdecl]<DrawBatch*, DrawCursor, DrawCursor> SubmitDraws;
        internal delegate* unmanaged[Cdecl]<DrawTransform*, int, DrawBounds*, in DrawView, int> UpdateTransforms;
        internal delegate* unmanaged[Cdecl]<ulong, ulong, ImageBuffer> GetImageBuffer;
        internal delegate* unmanaged[Cdecl]<in SurfaceInput, in MeshTarget, void> AddSurface;
        internal delegate* unmanaged[Cdecl]<ref PositionFace, double, ulong, in ExpressionInput, void> SamplePositionFace;
        internal delegate* unmanaged[Cdecl]<ref FaceRigs, FaceJoint*, int, float*, void> AdjustFaceJoints;
        internal delegate* unmanaged[Cdecl]<in ShapeMesh, in AdjustmentBasis, AdjustmentResult> AdjustmentShape;
        internal delegate* unmanaged[Cdecl]<ulong, in godot_variant, Vector3*, in LipGap, void> BindLipGap;
        internal delegate* unmanaged[Cdecl]<in NativePlayback.Track, NativePlayback.Key*, float, JawMotion> BindJaw;
        internal delegate* unmanaged[Cdecl]<ShapeUpdate*, int, void> AdjustShapes;
        internal delegate* unmanaged[Cdecl]<ProjectionTarget*, int, in ProjectionParameters, Transform3D*, int> SubmitProjections;
        internal delegate* unmanaged[Cdecl]<ulong, in Eyes, in EyeTarget, void> AimEyes;
    }

    [StructLayout(LayoutKind.Sequential, Size = 88)]
    internal struct EyePreview
    {
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct ShapeUpdate(ulong Instance, int FromEnd, float Weight);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct AdjustmentBasis(nint Positions, nint Normals, CharacterFaceAnimation.Side Side, int Corner)
    {
        internal int MeasureLips { get; init; }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct LipGap(int Lower, int Upper, float InverseRange);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct AdjustmentResult(int Changed, LipGap Lips);

    [StructLayout(LayoutKind.Sequential)]
    internal struct ShapeMesh
    {
        internal Vector3* Positions, Normals, First, Last, FirstNormals, LastNormals;
        internal int Count;
        internal float Amount;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Mapping
    {
        internal ushort* Vertices, Indices;
        internal CharacterMorphChannel* Owners;
        internal Vector3* Fitted;
        internal int Count, Limit;
        internal CharacterMorphChannel Channel;
        internal CharacterFaceAnimation.Side Side;
    }

    internal readonly record struct MorphVertex(Vector3 Position, Vector3 Normal);

    internal readonly record struct VertexSeries(nint Output, int Count, int Normals);

    internal readonly record struct MorphSource(nint Positions, int Count);

    internal struct ChannelSampling
    {
        internal int* Times;
        internal MorphSource* Keys;
        internal float* Openness;
        internal ExpressionRequest Request;
        internal int Count, First, Length;
    }

    internal readonly ref struct MorphVectors(ReadOnlySpan<Vector3> positions, ReadOnlySpan<Vector3> normals)
    {
        internal readonly ReadOnlySpan<Vector3> Positions = positions;
        internal readonly ReadOnlySpan<Vector3> Normals = normals;

        internal MorphVectors(BinaryReader reader, XaAppearance.MorphKey key) : this(XaAppearance.MorphVectors(reader, key, false), XaAppearance.MorphVectors(reader, key, true))
        {
        }
    }

    internal readonly record struct VertexMap(ushort[] Mesh, ushort[] Morph, bool Normals, float Blend);

    [Flags]
    internal enum AdjustmentMode
    {
        Move = 1,
        Rotate = 2,
        Scale = 4
    }


    internal readonly record struct Adjustment(XaAppearance.BoneKey First, XaAppearance.BoneKey Last, int Percent, AdjustmentMode Mode);

    internal readonly record struct PaletteBinding(ulong Instance, ulong Geometry, int Offset, int Count);

    internal readonly record struct PaletteBatch(nint Bindings, nint Slots, int Count);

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

    internal enum HighlightMode
    {
        Clear = 0,
        Advance = 1,
        Seek = 2,
        Hold = 3
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PositionFace
    {
        private Blink _eyes;
        private Mouth _lips;
        private ulong _randomState;
        internal float Openness, Width;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ExpressionInput
    {
        internal ulong Rig;
        internal Width Limits;
        internal float EyeScale, Highlight;
        internal HighlightMode Mode;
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

    internal readonly record struct MouthTiming(float Start, float Frame, float Cycle);

    internal readonly record struct Brow(ulong Rig, int Bone, float Openness, float Maximum)
    {
        internal int Expression { get; init; }
    }

    internal struct EyeRig(ulong rig, ulong model, Eyes joints, int center)
    {
        internal ulong Rig = rig, Model = model;
        internal Eyes Joints = joints;
        internal int Center = center, Camera;
        internal Transform3D* Base, Offset;
    }

    internal readonly record struct EyeAngles(Vector2 Left, Vector2 Right);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct EyeTarget(Vector3 Point, Vector2 Limits, EyeAngles Manual);

    internal readonly record struct EyeRotations(Basis Left, Basis Right);
    internal readonly record struct Eyes(int Right, int RightIris, int Left, int LeftIris);
    internal readonly record struct AppearanceKey(int Time, int Available);

    internal struct Appearance
    {
        internal CharacterMorphMode Mode;
        internal int Style, Eyes, Mouth, Brow;
        internal float EyeOpening, EyeLimit, MouthOpening, MouthLimit, MouthMinimum;
    }

    internal readonly record struct AppearanceSelection(int First, int Last, float Blend, int Closed)
    {
        internal float EyeCoordinate { get; init; }
    }

    internal enum SamplingMode
    {
        Unset = 0,
        Playback = 1,
        Photo = 2
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct WeightState
    {
        private Morph _last;
        internal SamplingMode Mode;
    }

    internal readonly record struct WeightBinding(ulong Mesh, int Offset, int Source, int Count, int Tracks);

    internal readonly record struct FaceTick(double Delta, MouthTiming Timing, float Eyes);

    internal struct FaceFrame
    {
        internal Brow Brow;
        internal KeyValuePair<int, Vector3>* Keys;
        internal CharacterExpressionTransition* Transition;
        internal double Delta;
        internal MouthTiming Timing;
        internal int KeyCount;
    }

    internal readonly record struct WeightBatch(nint Bindings, nint Tracks, nint Scratch, int Count);

    [InlineArray(CharacterFaceAnimation.ChannelBlendShapeCount)]
    internal struct KeySamples
    {
        private Key _first;
    }

    internal struct WeightTrack
    {
        internal int ChannelOffset;
        internal KeySamples Samples;
    }

    internal readonly record struct WeightRequest(Morph Openness, SamplingMode Mode, nint Eyes, nint Mouth);

    internal enum ExpressionMode
    {
        Current = 0,
        Previous = 1,
        Static = 2,
        Palette = 3,
        Timed = 4
    }

    internal readonly record struct ExpressionRequest(CharacterFaceAnimation.ChannelExpression Channel, float Coordinate, ExpressionMode Mode, CharacterMorphChannel Kind)
    {
        internal int Style { get; init; }
    }

    internal struct ExpressionSource
    {
        internal int Eyes, PreviousEyes, Mouth, PreviousMouth, Brow, PreviousBrow, Style;
        internal float EyeLimit, MouthLimit, MouthMinimum, Start;
        internal float Cycle;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ExpressionSelection
    {
        internal CharacterFaceAnimation.ChannelExpression Eyes, Mouth, Brows;
    }

    internal readonly record struct Morph(float Eyes, float Mouth, float EyeBlend, float MouthBlend, float BrowBlend)
    {
        internal float RightEye { get; init; }
    }

    internal readonly record struct Key(int First, int Last, float Fraction);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Tongue
    {
        internal Basis RotationAxes, TranslationAxes;
        internal Vector3 ForwardTravel, DownwardTravel, ExtensionTravel;
        internal Transform3D Base, Motion;
        internal float Extension, Width;
        internal int HasMotion;
        private MouthExpression _expression;
        internal MouthInput Mouth;
    }

    internal readonly record struct TongueBinding(ulong Rig, nint Joints, int WidthBone, int Tip);
    internal readonly record struct TongueJoint(int Track, int Root, Transform3D Rest);

    internal enum TongueMode
    {
        Playback = 0,
        Photo = 1,
        Authored = 2
    }

    internal readonly record struct TongueBatch(ulong Rig, nint Joints, int Count, int WidthBone)
    {
        internal NativePlayback.Appearance Motion { get; init; }
        internal Transform3D Head { get; init; }
        internal TongueMode Mode { get; init; }
        internal float Sample { get; init; }
    }

    internal readonly record struct PhotoMouth(float Openness, float Extension);

    internal readonly record struct MouthExpression(float Maximum, float Minimum, float Start, int Index, int Timed);
    internal readonly record struct MouthInput(float Openness, float Weight, float Drop, int Keyed);
}