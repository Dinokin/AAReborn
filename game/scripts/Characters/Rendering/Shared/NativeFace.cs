using System.Runtime.InteropServices;
using AAReborn.Formats.Original.Models;
using Godot;
using static AAReborn.Formats.Original.CharacterGazeFormat;

namespace AAReborn.Characters.Rendering.Shared;

internal static unsafe class NativeFace
{
    internal static readonly Api* Runtime = (Api*)NativeAnimation.Face;

    internal static float PreviewBlink(ref float clock, double delta) => Runtime->PreviewBlink(ref clock, (float)delta);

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

    internal static void CopyGeometry(XxVertex[] vertices, Vector3[] positions, Vector3[] normals)
    {
        if (vertices.Length < positions.Length || normals.Length != positions.Length)
            throw new InvalidDataException("Mismatched vertex channels.");

        fixed (XxVertex* source = vertices)
        {
            fixed (Vector3* points = positions, directions = normals)
            {
                var geometry = new Geometry
                {
                    Vertices = source,
                    Positions = points,
                    Normals = directions
                };

                Runtime->CopyGeometry(geometry, positions.Length);
            }
        }
    }

    internal static PaletteBinding BindPalette(MeshInstance3D instance, ArrayMesh mesh, List<int> slots)
    {
        var binding = new PaletteBinding(instance.GetInstanceId(), mesh.GetInstanceId());

        fixed (int* sources = CollectionsMarshal.AsSpan(slots))
        {
            Runtime->BindPalette(binding, sources, slots.Count);
        }

        return binding;
    }

    internal static void SetWeights(MeshInstance3D mesh, int offset, ReadOnlySpan<float> weights)
    {
        fixed (float* samples = weights)
        {
            Runtime->Weights(mesh.GetInstanceId(), offset, samples, weights.Length);
        }
    }

    internal static void UpdateTransforms(Span<DrawTransform> transforms)
    {
        fixed (DrawTransform* start = transforms)
        {
            Runtime->UpdateTransforms(start, transforms.Length);
        }
    }

    internal static void SyncCasters(ShadowPair[] pairs)
    {
        fixed (ShadowPair* first = pairs)
        {
            Runtime->SyncCasters(first, pairs.Length);
        }
    }

    internal static void CopyWeights(MeshInstance3D source, MeshInstance3D destination)
    {
        Runtime->CopyWeights(source.GetInstanceId(), destination.GetInstanceId());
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

    internal static ExpressionSelection SelectChannels(in CharacterFaceExpression expression, int style)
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
            Timed = expression.TimedMouthStart.HasValue ? 1 : 0
        };

        ExpressionSelection selection;
        Runtime->SelectChannels(source, &selection);

        return selection;
    }

    internal static PhotoMouth ResolveMouth(float mouth, float tongue, float? sample)
    {
        PhotoMouth result;
        float authored = sample.GetValueOrDefault();
        Runtime->PhotoMouth(mouth, tongue, sample.HasValue ? &authored : null, &result);

        return result;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Api
    {
        internal delegate* unmanaged[Cdecl]<ref Clock, Controller*, in GazeInput, Transform3D*, void> Neck;
        internal delegate* unmanaged[Cdecl]<ref Clock, Controller*, in GazeInput, Transform3D*, void> Eyes;
        internal delegate* unmanaged[Cdecl]<ref Blink, int, void> InitializeBlink;
        internal delegate* unmanaged[Cdecl]<ref Blink, double, float> UpdateBlink;
        internal delegate* unmanaged[Cdecl]<uint> InitializeMouth;
        internal delegate* unmanaged[Cdecl]<ref Mouth, double, in Width, float> UpdateMouth;
        internal delegate* unmanaged[Cdecl]<ref Shimmer, double, float> UpdateShimmer;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<ref CharacterExpressionTransition, int, int, int, void> Select;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<ref CharacterExpressionTransition, double, in MouthTiming, void> AdvanceExpression;
        internal delegate* unmanaged[Cdecl]<float, float, float, float> Coordinate;
        internal delegate* unmanaged[Cdecl]<KeyValuePair<int, Vector3>*, int, in Brow, void> ApplyBrow;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<ref WeightState, in WeightRequest, float*, int> MorphWeights;
        internal delegate* unmanaged[Cdecl]<in Vector3, float*, float*, float*, void> PhotoWeights;
        internal delegate* unmanaged[Cdecl]<Key*, float*, float*, void> Accumulate;
        internal delegate* unmanaged[Cdecl]<ref Transform3D, in Transform3D, in Transform3D, in Vector3, void> Target;
        internal delegate* unmanaged[Cdecl]<ulong, in Eyes, CharacterConversationGaze.EyePoses*, in Vector2, void> ApplyEyes;
        internal delegate* unmanaged[Cdecl]<ref Tongue, in Basis, in Basis, Vector3*, void> BindTongue;
        internal delegate* unmanaged[Cdecl]<ref Tongue, in MouthInput, MouthExpression*, float> TongueFrame;
        internal delegate* unmanaged[Cdecl]<ref Tongue, ulong, int, float, void> TongueWidth;
        internal delegate* unmanaged[Cdecl]<ref Tongue, in TongueBatch, void> ApplyTongue;
        internal delegate* unmanaged[Cdecl]<ref float, float, float> PreviewBlink;
        internal delegate* unmanaged[Cdecl]<ulong, int, float*, int, void> Weights;
        internal delegate* unmanaged[Cdecl]<PaletteBinding*, int, float*, int, void> Palette;
        internal delegate* unmanaged[Cdecl]<ulong, ulong, void> CopyWeights;
        internal delegate* unmanaged[Cdecl]<float*, CharacterFaceAnimation.SequenceChannels*, void> Mask;
        internal delegate* unmanaged[Cdecl]<in ShapeMesh, in Mapping, void> Interpolate;
        internal delegate* unmanaged[Cdecl]<in ShapeMesh, Vector3*, CharacterFaceAnimation.Side, int> Compose;
        internal delegate* unmanaged[Cdecl]<XxVertex*, in Mapping, in ShapeMesh, void> Vertices;
        internal delegate* unmanaged[Cdecl]<ref Transform3D, Adjustment*, int, void> Adjust;
        internal delegate* unmanaged[Cdecl]<ref Transform3D, int, int, void> ScaleEye;
        internal delegate* unmanaged[Cdecl]<in Geometry, int, void> CopyGeometry;
        internal delegate* unmanaged[Cdecl]<in SurfaceInput, void> PrepareSurface;
        internal delegate* unmanaged[Cdecl]<XxVertex*, FigureSection*, int, int, void> FitSection;
        internal delegate* unmanaged[Cdecl]<float*, float, float, Vector2*, void> SampleTimes;
        internal delegate* unmanaged[Cdecl]<in PaletteBinding, int*, int, void> BindPalette;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<double, float> SeekShimmer;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<int*, int, in ExpressionRequest, Key*, void> ResolveExpression;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<in ExpressionSource, ExpressionSelection*, void> SelectChannels;
        internal delegate* unmanaged[Cdecl]<AppearanceKey*, int, in Appearance, AppearanceSelection*, void> SelectAppearance;
        internal delegate* unmanaged[Cdecl]<CharacterFaceEffects.Overlay*, int, in CharacterFaceEffects.Appearance, void> ApplyEffects;
        internal delegate* unmanaged[Cdecl]<CharacterFaceEffects.Overlay*, int, in CharacterFaceEffects.MotionEffects.EffectInput, ref CharacterFaceEffects.MotionEffects.EffectState, void> MotionEffects;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<int, float, float, float> BrowTime;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<float, float, float*, PhotoMouth*, void> PhotoMouth;
        internal delegate* unmanaged[Cdecl]<ShadowPair*, int, void> SyncCasters;
        internal delegate* unmanaged[Cdecl]<DrawBatch*, DrawCursor, DrawCursor> SubmitDraws;
        internal delegate* unmanaged[Cdecl]<DrawTransform*, int, void> UpdateTransforms;
    }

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

    [StructLayout(LayoutKind.Sequential)]
    internal struct Geometry
    {
        internal XxVertex* Vertices;
        internal Vector3* Positions, Normals;
        internal Transform3D Frame;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SurfaceInput
    {
        internal Geometry Open, Closed;
        internal Vector2* Uvs;
        internal int* Joints;
        internal float* Weights;
        internal int* Slots;
        internal Transform3D* Bones, Blink;
        internal int Count, Fallback;
    }

    internal readonly record struct FigureSection(nint Indices, nint Normals, nint Uvs);

    internal readonly record struct PaletteBinding(ulong Instance, ulong Geometry);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct ShadowPair(ulong Source, ulong Caster);

    internal readonly record struct DrawSurface(ulong Color, ulong Outline, ulong Material);
    internal readonly record struct DrawSource(ulong Instance, ulong Mesh, ulong Skin, ulong Caster);
    internal readonly record struct DrawCommand(DrawSource Source, int First, int Count, float Depth, int Shapes);
    internal readonly record struct DrawCursor(int Frame, int Offset);

    internal enum DrawGroup
    {
        Early,
        Stencil,
        Camera
    }

    internal readonly record struct DrawKey(DrawGroup Group, int Priority, float Distance);

    internal readonly record struct DrawBounds(ulong Rig, int Bone, int Key, Transform3D World, Vector3 Minimum, Vector3 Maximum);

    internal struct DrawTransform
    {
        internal ulong Instance;
        internal int Parent, Visible;
        internal Transform3D World;
    }

    internal struct DrawBatch
    {
        internal DrawCommand* Commands;
        internal DrawSurface* Surfaces;
        internal DrawKey* Keys;
        internal int* Order;
        internal DrawBounds* Bounds;
        internal int Count;
        internal int BoundsCount;
        internal Vector3 Eye;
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

    internal readonly record struct MouthTiming(float Start, float Frame, float Cycle);

    internal readonly record struct Brow(ulong Rig, int Bone, float Openness, float Maximum)
    {
        internal int Expression { get; init; }
    }

    internal readonly record struct Eyes(int Right, int RightIris, int Left, int LeftIris);
    internal readonly record struct AppearanceKey(int Time, int Available);

    internal struct Appearance
    {
        internal CharacterMorphMode Mode;
        internal int Style, Eyes, Mouth, Brow, Restore;
        internal float EyeOpening, EyeLimit, MouthOpening, MouthLimit, MouthMinimum;
    }

    internal readonly record struct AppearanceSelection(int First, int Last, float Blend, int Closed);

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
        private SamplingMode _mode;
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
        internal int Timed;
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
        private MouthInput _mouth;
    }

    internal readonly record struct TongueJoint(int Track, int Root, Transform3D Rest);
    internal readonly record struct TongueBatch(ulong Rig, nint Joints, nint Samples, Transform3D Head, int Count, int WidthBone);

    internal readonly record struct PhotoMouth(float Openness, float Extension);

    internal readonly record struct MouthExpression(float Maximum, float Minimum, float Start, int Index, int Timed);
    internal readonly record struct MouthInput(float Openness, float Weight, float Drop, int Keyed);
}