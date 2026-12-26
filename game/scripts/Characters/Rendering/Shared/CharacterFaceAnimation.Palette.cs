using System.Runtime.InteropServices;
using AAReborn.Characters.Rendering.Mmd;
using Godot;
using Godot.Collections;
using Array = Godot.Collections.Array;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed partial class CharacterFaceAnimation
{
    private readonly List<NativeFace.PaletteBinding> _paletteBindings = [];
    private readonly List<int> _paletteSlots = [];
    private bool[]? _boundShapes;
    private MmdFaceMotion.AuthoredShapes? _paletteFace;
    private bool _usingPalette;

    internal bool HasShape(int slot) => _boundShapes?[slot] == true;

    internal void PreparePalette(MmdFaceMotion.AuthoredShapes face)
    {
        if (_paletteFace == face)
            return;

        _sourceSurfacesByMesh.Clear();
        _tracksByMesh.Clear();
        _paletteBindings.Clear();
        _paletteSlots.Clear();
        Shape[] palette = MmdFaceMotion.Palette(face);

        if (_boundShapes is null)
            _boundShapes = new bool[palette.Length];
        else
            System.Array.Clear(_boundShapes);

        foreach (SkinnedSurface surface in _skinnedSurfaces)
            AttachPalette(surface, palette);

        _paletteFace = face;
        _usingPalette = false;
    }

    internal void UsePalette(bool active)
    {
        if (_usingPalette == active)
            return;

        foreach (SkinnedSurface surface in _skinnedSurfaces)
        {
            if (surface.PaletteMesh is not null)
                surface.Instance.Mesh = active ? surface.PaletteMesh : surface.PhotoMesh;
        }

        _usingPalette = active;
        _weights = default;
    }

    private MorphTarget NeutralShape(SkinnedSurface surface)
    {
        MorphLayout layout = surface.Ordinary;
        var neutral = new MorphTarget([.. surface.Positions], [.. surface.Normals], layout.VertexOwners, surface.Source.MorphNormals);

        foreach (ChannelTracks group in layout.Groups)
        {
            float openness = group.Channel == CharacterMorphChannel.Mouth ? 0 : MaximumOpenness;
            SampleShape(group, new Shape(group.Channel, 0, openness), neutral);
        }

        return neutral;
    }

    private void AttachPalette(SkinnedSurface surface, Shape[] palette)
    {
        MorphLayout layout = surface.Ordinary;

        if (layout.Groups.Length == 0)
            return;

        int firstSlot = _paletteSlots.Count;
        MorphTarget neutral = NeutralShape(surface);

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

                _boundShapes![slot] = true;
                _paletteSlots.Add(slot);
                mesh.AddBlendShape($"NativePose{slot}");
                AppendShape(shapes, output);

                break;
            }
        }

        using Array baseArrays = surface.Arrays.Duplicate();
        baseArrays[(int)Mesh.ArrayType.Vertex] = neutral.Positions;
        baseArrays[(int)Mesh.ArrayType.Normal] = neutral.Normals;
        AddAdjustmentShapes(surface, mesh, shapes, new ShapeBuffers(neutral, sampled, target));
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, baseArrays, shapes);
        shapes.Clear();
        mesh.SurfaceSetMaterial(0, surface.Original.SurfaceGetMaterial(0));
        surface.PaletteMesh = mesh;
        _paletteBindings.Add(new NativeFace.PaletteBinding(surface.Instance.GetInstanceId(), mesh.GetInstanceId(), firstSlot, _paletteSlots.Count - firstSlot));
    }

    private static void AppendShape(Array<Array> shapes, MorphTarget output)
    {
        using var arrays = new Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = output.Positions;
        arrays[(int)Mesh.ArrayType.Normal] = output.Normals;
        shapes.Add(arrays);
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

    internal unsafe void ApplyPalette(ReadOnlySpan<float> weights)
    {
        UsePalette(true);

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