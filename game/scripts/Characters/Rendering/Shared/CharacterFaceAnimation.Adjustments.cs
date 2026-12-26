using Godot;
using Godot.Collections;
using Array = Godot.Collections.Array;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed partial class CharacterFaceAnimation
{
    internal static readonly Shape Squint = new(CharacterMorphChannel.Eyes, 3, 3);
    internal static readonly Shape OpenVowel = new(CharacterMorphChannel.Mouth, 5, 8);
    internal static readonly Shape Smile = new(CharacterMorphChannel.Mouth, 1, 0);

    private int _availableAdjustments;
    private SkinnedSurface? _lips;
    private NativeFace.LipGap _lipGap;

    internal ulong LipInstance => _lips?.Instance.GetInstanceId() ?? 0;

    internal bool Supports(FaceAdjustment field) => (_availableAdjustments & (1 << (int)field)) != 0;

    internal void AdjustShapes(ReadOnlySpan<float> before, ReadOnlySpan<float> after)
    {
        foreach (SkinnedSurface surface in _skinnedSurfaces)
        {
            if (surface.Adjustments is not { } adjustments)
                continue;

            int first = -1;

            for (var index = 0; index < adjustments.Fields.Count; index++)
            {
                var field = (int)adjustments.Fields[index];

                if (before[field] == after[field])
                    continue;

                if (first < 0)
                {
                    first = surface.Instance.GetBlendShapeCount() - adjustments.Fields.Count;

                    if (first < 0)
                        break;
                }

                // Reversing a full squint pulls the lashes away from the lid.
                const float widening = .15f;
                float weight = after[field];

                if (weight < 0 && adjustments.Fields[index] is FaceAdjustment.SquintLeft or FaceAdjustment.SquintRight)
                    weight *= widening;

                surface.Instance.SetBlendShapeValue(first + index, weight);
            }
        }
    }

    private unsafe void AddAdjustmentShapes(SkinnedSurface surface, ArrayMesh mesh, Array<Array> shapes, ShapeBuffers? palette = null)
    {
        if (!PoserEditing)
            return;

        if (surface.Adjustments is null)
        {
            CharacterMorphChannel[] channels = surface.Ordinary.Channels;

            if (!channels.Contains(CharacterMorphChannel.Mouth) && !channels.Contains(CharacterMorphChannel.Eyes))
                return;

            surface.Adjustments = CompileAdjustments(surface, null);
        }

        AdjustmentShapes adjustments = palette.HasValue ? CompileAdjustments(surface, palette) : surface.Adjustments;

        if (surface == _lips)
        {
            using var native = Godot.NativeInterop.VariantUtils.CreateFromArray(shapes);

            fixed (Vector3* basis = palette?.Neutral.Positions ?? surface.Positions)
            {
                NativeFace.Runtime->BindLipGap(mesh.GetInstanceId(), native, basis, _lipGap);
            }
        }

        foreach (FaceAdjustment field in adjustments.Fields)
            mesh.AddBlendShape($"Adjust{field}");

        shapes.AddRange(adjustments.Targets);

        if (palette.HasValue)
            adjustments.Targets.Clear();
    }

    private AdjustmentShapes CompileAdjustments(SkinnedSurface surface, ShapeBuffers? palette)
    {
        var adjustments = new AdjustmentShapes();
        MorphTarget neutral = palette?.Neutral ?? NeutralShape(surface);

        MorphTarget basis = palette?.Neutral ??
            neutral with
            {
                Positions = surface.Positions,
                Normals = surface.Normals
            };

        MorphTarget sampled = palette?.Sampled ?? Scratch();
        MorphTarget output = palette?.Output ?? Scratch();

        foreach (ChannelTracks group in surface.Ordinary.Groups)
        {
            switch (group.Channel)
            {
                case CharacterMorphChannel.Eyes:
                    Sample(group, Squint);
                    Add(FaceAdjustment.SquintLeft, Side.Left);
                    Add(FaceAdjustment.SquintRight, Side.Right);

                    break;
                case CharacterMorphChannel.Mouth:
                    Sample(group, OpenVowel);
                    Add(FaceAdjustment.MouthOpening, Side.Both);
                    Sample(group, Smile);
                    Add(FaceAdjustment.CornerLeft, Side.Left);
                    Add(FaceAdjustment.CornerRight, Side.Right);

                    break;
                case CharacterMorphChannel.Brows:
                case CharacterMorphChannel.None:
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(group.Channel));
            }
        }

        return adjustments;

        MorphTarget Scratch() => neutral with
        {
            Positions = new Vector3[neutral.Positions.Length],
            Normals = new Vector3[neutral.Normals.Length]
        };

        void Sample(ChannelTracks group, Shape shape)
        {
            neutral.Positions.CopyTo(sampled.Positions, 0);
            neutral.Normals.CopyTo(sampled.Normals, 0);
            SampleShape(group, shape, sampled);
        }

        unsafe void Add(FaceAdjustment field, Side side)
        {
            fixed (Vector3* fitted = basis.Positions, normals = basis.Normals, positions = output.Positions, targetNormals = output.Normals)
            {
                fixed (Vector3* start = neutral.Positions, end = sampled.Positions, startNormals = neutral.Normals, endNormals = sampled.Normals)
                {
                    var target = new NativeFace.ShapeMesh
                    {
                        Positions = positions,
                        Normals = targetNormals,
                        Count = basis.Positions.Length,
                        First = start,
                        Last = end,
                        FirstNormals = startNormals,
                        LastNormals = endNormals
                    };

                    bool measureLips = field == FaceAdjustment.MouthOpening && _lips is null && (surface.FrameName.EndsWith("_O_kao", StringComparison.Ordinal) || surface.FrameName.EndsWith("_O_kutibil", StringComparison.Ordinal));
                    var binding = new NativeFace.AdjustmentBasis((nint)fitted, (nint)normals, side, field is FaceAdjustment.CornerLeft or FaceAdjustment.CornerRight ? 1 : 0)
                    {
                        MeasureLips = measureLips ? 1 : 0
                    };

                    NativeFace.AdjustmentResult result = NativeFace.Runtime->AdjustmentShape(target, binding);

                    if (result.Changed == 0)
                        return;

                    if (result.Lips.InverseRange > 0)
                    {
                        _lips = surface;
                        _lipGap = result.Lips;
                    }
                }
            }

            _availableAdjustments |= 1 << (int)field;
            adjustments.Fields.Add(field);
            AppendShape(adjustments.Targets, output);
        }
    }

    private readonly record struct ShapeBuffers(MorphTarget Neutral, MorphTarget Sampled, MorphTarget Output);

    private sealed class AdjustmentShapes
    {
        internal readonly List<FaceAdjustment> Fields = [];
        internal readonly Array<Array> Targets = [];
    }
}