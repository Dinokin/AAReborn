using System.Runtime.InteropServices;
using AAReborn.Characters.Rendering.HighDetail;
using Godot;
using Godot.Collections;
using Array = Godot.Collections.Array;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed partial class CharacterFaceAnimation
{
    private const int MouthOffset = ChannelBlendShapeCount;
    private const int BrowOffset = MouthOffset + ChannelSampleCount;
    private const int SequenceWeightCount = BrowOffset + ChannelBlendShapeCount;
    private readonly List<NativeFace.PaletteBinding> _paletteBindings = [];
    private readonly List<int> _paletteSlots = [];
    private bool[]? _boundShapes;
    private List<SkinnedSurface>? _paletteSurfaces;
    private MeshExpression? _sequenceSelection;

    internal Shape[]? Palette { private get; init; }

    internal bool HasShape(int slot) => _boundShapes?[slot] == true;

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

        _boundShapes ??= new bool[palette.Length];
        int firstSlot = _paletteSlots.Count;
        var neutral = new MorphTarget(surface.Positions, surface.Normals, layout.VertexOwners, surface.Source.MorphNormals);

        foreach (ChannelTracks group in layout.Groups)
        {
            float openness = group.Channel == CharacterMorphChannel.Mouth ? 0 : MaximumOpenness;
            SampleShape(group, new Shape(group.Channel, 0, openness), neutral);
        }

        // Normalized GPU weights add each absolute XA target's difference from this same fitted neutral face.
        var mesh = new ArrayMesh
        {
            BlendShapeMode = Mesh.BlendShapeMode.Normalized
        };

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

                Shape sampling = shape with
                {
                    Side = Side.Both,
                    Amount = 1
                };

                if (sampling != sampledShape)
                {
                    neutral.Positions.CopyTo(sampled.Positions, 0);
                    neutral.Normals.CopyTo(sampled.Normals, 0);
                    SampleShape(group, sampling, sampled);
                    sampledShape = sampling;
                }

                MorphTarget output = shape.Side == Side.Both && shape.Amount == 1 ? sampled : target;

                if (!ComposeShape(shape, surface.Positions, neutral, sampled, output))
                    break;

                _boundShapes[slot] = true;
                _paletteSlots.Add(slot);
                mesh.AddBlendShape($"NativePose{slot}");
                using var arrays = new Array();
                arrays.Resize((int)Mesh.ArrayType.Max);
                arrays[(int)Mesh.ArrayType.Vertex] = output.Positions;
                arrays[(int)Mesh.ArrayType.Normal] = output.Normals;
                shapes.Add(arrays);

                break;
            }
        }

        if (_sequenceSelection is { } selection)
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

        Array baseArrays = surface.Arrays;
        baseArrays[(int)Mesh.ArrayType.Vertex] = neutral.Positions;
        baseArrays[(int)Mesh.ArrayType.Normal] = neutral.Normals;
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, baseArrays, shapes);
        shapes.Clear();
        mesh.SurfaceSetMaterial(0, surface.Original.SurfaceGetMaterial(0));
        surface.Instance.Mesh = mesh;
        _paletteBindings.Add(new NativeFace.PaletteBinding(surface.Instance.GetInstanceId(), mesh.GetInstanceId(), firstSlot, _paletteSlots.Count - firstSlot));

        void AddSamples(ChannelTracks group, PhotoSide side, int offset)
        {
            // AttachPalette has already fitted the surface arrays to the same neutral as the MMD targets.
            int first = palette.Length + offset;

            for (int slot = first; slot < first + ChannelSampleCount; slot++)
            {
                _boundShapes[slot] = true;
                _paletteSlots.Add(slot);
                mesh.AddBlendShape($"PhotoPose{slot}");
            }

            CompileSeries(new ShapeSeries(surface, layout, shapes, side), group.Tracks, ChannelSampleCount, default);
        }
    }

    private static unsafe bool ComposeShape(Shape shape, Vector3[] fitted, MorphTarget neutral, MorphTarget sampled, MorphTarget target)
    {
        fixed (Vector3* surface = fitted, positions = target.Positions, normals = target.Normals)
        {
            fixed (Vector3* start = neutral.Positions, end = sampled.Positions, startNormals = neutral.Normals, endNormals = sampled.Normals)
            {
                var mesh = new NativeFace.ShapeMesh
                {
                    Positions = positions,
                    Normals = normals,
                    Count = fitted.Length,
                    First = start,
                    Last = end,
                    FirstNormals = startNormals,
                    LastNormals = endNormals,
                    Amount = shape.Amount
                };

                return NativeFace.Runtime->Compose(mesh, surface, shape.Side) != 0;
            }
        }
    }

    private unsafe void SampleShape(ChannelTracks group, Shape shape, MorphTarget target)
    {
        var channel = new ChannelExpression(shape.Expression, 0, MaximumOpenness, 0);

        var request = new NativeFace.ExpressionRequest(channel, shape.Openness, NativeFace.ExpressionMode.Palette, shape.Channel)
        {
            Style = _browStyle
        };

        foreach (MorphTrack track in group.Tracks)
        {
            if (track.Times.Length == 0)
                continue;

            fixed (int* times = track.Times)
            {
                fixed (NativeFace.MorphSource* keys = track.Sources)
                {
                    var sampling = new NativeFace.ChannelSampling
                    {
                        Times = times,
                        Keys = keys,
                        Request = request,
                        Count = track.Times.Length,
                        Length = 1
                    };

                    SampleShapes(track, target, default, sampling);
                }
            }
        }
    }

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

            _paletteBindings.Clear();
            _paletteSlots.Clear();

            if (_boundShapes?.Length != count)
                _boundShapes = new bool[count];
            else
                System.Array.Clear(_boundShapes);

            foreach (SkinnedSurface surface in _paletteSurfaces)
                AttachPalette(surface, Palette);
        }

        Span<float> weights = stackalloc float[motion.Length + SequenceWeightCount];
        motion.CopyTo(weights);

        fixed (int* slots = CollectionsMarshal.AsSpan(_paletteSlots))
        {
            fixed (float* eyeTimes = _eyeSamples, mouthTimes = _mouthSamples, samples = weights)
            {
                fixed (NativeFace.PaletteBinding* bindings = CollectionsMarshal.AsSpan(_paletteBindings))
                {
                    var input = new NativeFace.PhotoPalette((nint)eyeTimes, (nint)mouthTimes, new Vector3(face.LeftEye, face.RightEye, face.Mouth), channels, motion.Length);
                    NativeFace.Runtime->PhotoPaletteWeights(&input, new NativeFace.PaletteBatch((nint)bindings, (nint)slots, _paletteBindings.Count), samples);
                }
            }
        }
    }

    internal unsafe void ApplyPalette(ReadOnlySpan<float> weights)
    {
        fixed (int* slots = CollectionsMarshal.AsSpan(_paletteSlots))
        {
            fixed (NativeFace.PaletteBinding* bindings = CollectionsMarshal.AsSpan(_paletteBindings))
            {
                fixed (float* samples = weights)
                {
                    NativeFace.Runtime->Palette(new NativeFace.PaletteBatch((nint)bindings, (nint)slots, _paletteBindings.Count), samples, weights.Length);
                }
            }
        }
    }

    internal readonly record struct SequenceChannels(bool LeftEye, bool RightEye, bool Mouth, bool Brows);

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
}