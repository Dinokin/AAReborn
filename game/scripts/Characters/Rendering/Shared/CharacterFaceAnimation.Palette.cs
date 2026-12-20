using AAReborn.Characters.Rendering.HighDetail;
using Godot;
using Godot.Collections;
using Array = Godot.Collections.Array;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed partial class CharacterFaceAnimation
{
    private List<PaletteBinding>?[]? _paletteBindings;
    private float[]? _paletteWeights;
    private List<SkinnedSurface>? _paletteSurfaces;
    private MeshExpression? _sequenceSelection;
    private const int MouthOffset = ChannelBlendShapeCount;
    private const int BrowOffset = MouthOffset + ChannelSampleCount;
    private const int SequenceWeightCount = BrowOffset + ChannelBlendShapeCount;

    internal Shape[]? Palette { private get; init; }

    internal bool HasShape(int slot) => _paletteBindings?[slot] is not null;

    internal void FinishPalette()
    {
        _sourceSurfacesByMesh.Clear();
        _tracksByMesh.Clear();
    }

    private void AttachPalette(SkinnedSurface surface, Shape[] palette)
    {
        MorphLayout layout = surface.Ordinary;

        if (layout.Groups.Length == 0)
            return;

        if (_sequenceSelection is null)
            (_paletteSurfaces ??= []).Add(surface);

        _paletteBindings ??= new List<PaletteBinding>?[palette.Length];
        _paletteWeights ??= new float[palette.Length];
        var neutral = new MorphTarget(surface.Positions, surface.Normals, layout.VertexOwners, surface.Source.MorphNormals);

        foreach (ChannelTracks group in layout.Groups)
        {
            float openness = group.Channel == CharacterMorphChannel.Mouth ? 0 : MaximumOpenness;
            SampleShape(group, new Shape(group.Channel, 0, openness), neutral);
        }

        // Normalized GPU weights add each absolute XA target's difference from this same fitted neutral face.
        var mesh = new ArrayMesh { BlendShapeMode = Mesh.BlendShapeMode.Normalized };
        var shapes = new Array<Array>();
        var target = new MorphTarget(new Vector3[neutral.Positions.Length], new Vector3[neutral.Normals.Length], layout.VertexOwners, surface.Source.MorphNormals);
        var sampled = new MorphTarget(new Vector3[neutral.Positions.Length], new Vector3[neutral.Normals.Length], layout.VertexOwners, surface.Source.MorphNormals);
        Shape? sampledShape = null;

        for (var slot = 0; slot < palette.Length; slot++)
        {
            Shape shape = palette[slot];

            foreach (ChannelTracks group in layout.Groups)
            {
                if (group.Channel != shape.Channel)
                    continue;

                Shape sampling = shape with { Side = Side.Both, Amount = 1 };

                if (sampling != sampledShape)
                {
                    neutral.Positions.CopyTo(sampled.Positions, 0);
                    neutral.Normals.CopyTo(sampled.Normals, 0);
                    SampleShape(group, sampling, sampled);
                    sampledShape = sampling;
                }

                if (!ComposeShape(shape, surface.Positions, neutral, sampled, target))
                    break;

                (_paletteBindings[slot] ??= []).Add(new PaletteBinding(surface.Instance, shapes.Count));
                mesh.AddBlendShape($"NativePose{slot}");
                using var arrays = new Array();
                arrays.Resize((int)Mesh.ArrayType.Max);
                arrays[(int)Mesh.ArrayType.Vertex] = target.Positions;
                arrays[(int)Mesh.ArrayType.Normal] = target.Normals;
                shapes.Add(arrays);

                break;
            }
        }

        if (_sequenceSelection is { } selection)
        {
            foreach (ChannelTracks group in layout.Groups)
            {
                switch (group.Channel)
                {
                    case CharacterMorphChannel.Eyes:
                        if (selection.Eyes != default)
                        {
                            AddSamples(group, PhotoSide.Left, 0);
                            AddSamples(group, PhotoSide.Right, ChannelSampleCount);
                        }
                        break;
                    case CharacterMorphChannel.Mouth:
                        if (selection.Mouth != default)
                            AddSamples(group, PhotoSide.Both, MouthOffset);
                        break;
                    case CharacterMorphChannel.Brows:
                        if (selection.Brows != default)
                        {
                            AddSamples(group, PhotoSide.Left, BrowOffset);
                            AddSamples(group, PhotoSide.Right, BrowOffset + ChannelSampleCount);
                        }
                        break;
                    case CharacterMorphChannel.None:
                    default:
                        throw new ArgumentOutOfRangeException(nameof(group.Channel));
                }
            }
        }

        Array baseArrays = surface.Arrays;
        baseArrays[(int)Mesh.ArrayType.Vertex] = neutral.Positions;
        baseArrays[(int)Mesh.ArrayType.Normal] = neutral.Normals;
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, baseArrays, shapes);
        shapes.Clear();
        mesh.SurfaceSetMaterial(0, surface.Original.SurfaceGetMaterial(0));
        surface.Instance.Mesh = mesh;

        void AddSamples(ChannelTracks group, PhotoSide side, int offset)
        {
            // AttachPalette has already fitted the surface arrays to the same neutral as the MMD targets.
            Array<Array> samples = CompileChannel(surface, layout, group, side);
            int slot = palette.Length + offset;

            foreach (Array sample in samples)
            {
                (_paletteBindings[slot] ??= []).Add(new PaletteBinding(surface.Instance, shapes.Count));
                mesh.AddBlendShape($"PhotoPose{slot}");
                shapes.Add(sample);
                slot++;
            }
        }
    }

    private static bool ComposeShape(Shape shape, Vector3[] fitted, MorphTarget neutral, MorphTarget sampled, MorphTarget target)
    {
        var changed = false;

        for (var vertex = 0; vertex < fitted.Length; vertex++)
        {
            float amount = shape.Side switch
            {
                Side.Both => shape.Amount,
                Side.Left => fitted[vertex].X >= 0 ? shape.Amount : 0,
                Side.Right => fitted[vertex].X < 0 ? shape.Amount : 0,
                _ => throw new ArgumentOutOfRangeException(nameof(shape))
            };

            Vector3 position = amount switch
            {
                0 => neutral.Positions[vertex],
                1 => sampled.Positions[vertex],
                _ => neutral.Positions[vertex].Lerp(sampled.Positions[vertex], amount)
            };

            Vector3 normal = amount switch
            {
                0 => neutral.Normals[vertex],
                1 => sampled.Normals[vertex],
                _ => neutral.Normals[vertex].Lerp(sampled.Normals[vertex], amount).Normalized()
            };

            target.Positions[vertex] = position;
            target.Normals[vertex] = normal;
            changed |= position != neutral.Positions[vertex] || normal != neutral.Normals[vertex];
        }

        return changed;
    }

    private void SampleShape(ChannelTracks group, Shape shape, MorphTarget target)
    {
        int expression = shape.Channel == CharacterMorphChannel.Brows ? _browStyle * BrowExpressionsPerStyle + shape.Expression : shape.Expression;
        float time = expression * ChannelSampleCount + Coordinate(shape.Openness);

        foreach (MorphTrack track in group.Tracks)
        {
            if (Interval(track, expression, time) is { } interval)
                WriteInterval(track, interval, target);
        }
    }

    internal readonly record struct SequenceChannels(bool LeftEye, bool RightEye, bool Mouth, bool Brows);

    internal unsafe void ApplySequencePalette(ReadOnlySpan<float> motion, PhotoFaceSettings face, SequenceChannels channels)
    {
        if (channels == default || Palette is null || _paletteSurfaces is null)
        {
            ApplyPalette(motion);

            return;
        }

        SelectSamples(face.Expression);
        var selection = new MeshExpression(channels.LeftEye || channels.RightEye ? ChannelPose(CharacterMorphChannel.Eyes) : default, channels.Mouth ? ChannelPose(CharacterMorphChannel.Mouth) : default, channels.Brows ? ChannelPose(CharacterMorphChannel.Brows) : default, false);

        if (_sequenceSelection != selection)
        {
            _sequenceSelection = selection;
            int count = Palette.Length + SequenceWeightCount;

            if (_paletteBindings!.Length != count)
            {
                _paletteBindings = new List<PaletteBinding>?[count];
                _paletteWeights = new float[count];
            }
            else
            {
                foreach (List<PaletteBinding>? bindings in _paletteBindings)
                    bindings?.Clear();
            }

            System.Array.Fill(_paletteWeights!, float.NaN);

            foreach (SkinnedSurface surface in _paletteSurfaces)
                AttachPalette(surface, Palette);
        }

        Span<float> weights = stackalloc float[motion.Length + SequenceWeightCount];
        motion.CopyTo(weights);
        Span<float> photo = weights[motion.Length..];

        fixed (float* eyeTimes = _eyeSamples, mouthTimes = _mouthSamples, samples = photo)
        {
            NativeFace.Runtime->PhotoWeights(new Vector3(face.LeftEye, face.RightEye, face.Mouth), eyeTimes, mouthTimes, samples);
        }

        if (channels.Brows)
            photo[..ChannelBlendShapeCount].CopyTo(photo[BrowOffset..]);
        else
            photo[BrowOffset..].Clear();

        if (!channels.LeftEye)
            photo[..ChannelSampleCount].Clear();

        if (!channels.RightEye)
            photo[ChannelSampleCount..MouthOffset].Clear();

        if (!channels.Mouth)
            photo[MouthOffset..BrowOffset].Clear();

        ApplyPalette(weights);
    }

    internal void ApplyPalette(ReadOnlySpan<float> weights)
    {
        if (_paletteBindings is null || _paletteWeights is null)
            return;

        for (var slot = 0; slot < _paletteWeights.Length; slot++)
        {
            float weight = slot < weights.Length ? weights[slot] : 0;

            if (_paletteWeights[slot] == weight)
                continue;

            _paletteWeights[slot] = weight;

            if (_paletteBindings[slot] is { } bindings)
                foreach (PaletteBinding binding in bindings)
                    binding.Mesh.SetBlendShapeValue(binding.Slot, weight);
        }
    }

    internal enum Side
    {
        Both,
        Left,
        Right
    }

    internal readonly record struct Shape(CharacterMorphChannel Channel, int Expression, float Openness, Side Side = Side.Both)
    {
        internal float Amount { get; init; } = 1;
    }

    private readonly record struct PaletteBinding(MeshInstance3D Mesh, int Slot);
}