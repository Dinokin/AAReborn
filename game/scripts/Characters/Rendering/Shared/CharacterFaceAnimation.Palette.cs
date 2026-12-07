using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed partial class CharacterFaceAnimation
{
    internal readonly record struct Shape(CharacterMorphChannel Channel, int Expression, float Openness, float? RightOpenness = null);
    private readonly record struct PaletteBinding(MeshInstance3D Mesh, int Slot);

    internal Shape[]? Palette { private get; init; }
    private List<PaletteBinding>?[]? _paletteBindings;
    private float[]? _paletteWeights;

    internal bool HasShape(int slot)
    {
        return _paletteBindings?[slot] is not null;
    }

    internal void FinishPalette()
    {
        _sourceSurfacesByMesh.Clear();
        _tracksByMesh.Clear();
    }

    private void AttachPalette(SkinnedSurface surface, Shape[] palette)
    {
        var layout = surface.Ordinary;
        if (layout.Groups.Length == 0)
            return;

        _paletteBindings ??= new List<PaletteBinding>?[palette.Length];
        _paletteWeights ??= new float[palette.Length];
        var neutral = new MorphTarget(surface.Positions, surface.Normals, layout.VertexOwners, surface.Source.MorphNormals);
        foreach (var group in layout.Groups)
        {
            float openness = group.Channel == CharacterMorphChannel.Mouth ? 0 : MaximumOpenness;
            SampleShape(group, new(group.Channel, 0, openness), neutral);
        }

        // Normalized GPU weights add each absolute XA target's difference from this same fitted neutral face.
        var mesh = new ArrayMesh { BlendShapeMode = Mesh.BlendShapeMode.Normalized };
        var shapes = new Godot.Collections.Array<Godot.Collections.Array>();
        var target = new MorphTarget(new Vector3[neutral.Positions.Length], new Vector3[neutral.Normals.Length], layout.VertexOwners, surface.Source.MorphNormals);
        for (int slot = 0; slot < palette.Length; slot++)
        {
            var shape = palette[slot];
            foreach (var group in layout.Groups)
            {
                if (group.Channel != shape.Channel)
                    continue;

                neutral.Positions.CopyTo(target.Positions, 0);
                neutral.Normals.CopyTo(target.Normals, 0);
                SampleShape(group, shape, target);
                if (shape.RightOpenness is { } right && right != shape.Openness)
                {
                    var rightEye = new MorphTarget((Vector3[])neutral.Positions.Clone(), (Vector3[])neutral.Normals.Clone(), layout.VertexOwners, surface.Source.MorphNormals);
                    SampleShape(group, shape with { Openness = right }, rightEye);
                    for (int vertex = 0; vertex < target.Positions.Length; vertex++)
                    {
                        if (surface.Positions[vertex].X >= 0)
                            continue;
                        target.Positions[vertex] = rightEye.Positions[vertex];
                        target.Normals[vertex] = rightEye.Normals[vertex];
                    }
                }
                if (neutral.Positions.AsSpan().SequenceEqual(target.Positions) && neutral.Normals.AsSpan().SequenceEqual(target.Normals))
                    break;

                (_paletteBindings[slot] ??= []).Add(new(surface.Instance, shapes.Count));
                mesh.AddBlendShape($"NativePose{slot}");
                using var arrays = new Godot.Collections.Array();
                arrays.Resize((int)Mesh.ArrayType.Max);
                arrays[(int)Mesh.ArrayType.Vertex] = target.Positions;
                arrays[(int)Mesh.ArrayType.Normal] = target.Normals;
                shapes.Add(arrays);
                break;
            }
        }

        using var baseArrays = surface.Arrays;
        baseArrays[(int)Mesh.ArrayType.Vertex] = neutral.Positions;
        baseArrays[(int)Mesh.ArrayType.Normal] = neutral.Normals;
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, baseArrays, shapes);
        mesh.SurfaceSetMaterial(0, surface.Original.SurfaceGetMaterial(0));
        surface.Instance.Mesh = mesh;
    }

    private void SampleShape(ChannelTracks group, Shape shape, MorphTarget target)
    {
        int expression = shape.Channel == CharacterMorphChannel.Brows ? _browStyle * BrowExpressionsPerStyle + shape.Expression : shape.Expression;
        float time = expression * ChannelSampleCount + Coordinate(shape.Openness);
        foreach (var track in group.Tracks)
            if (Interval(track, expression, time) is { } interval)
                WriteInterval(track, interval, target);
    }

    internal void ApplyPalette(ReadOnlySpan<float> weights)
    {
        if (_paletteBindings is null || _paletteWeights is null)
            return;

        for (int slot = 0; slot < weights.Length; slot++)
        {
            if (_paletteWeights[slot] == weights[slot])
                continue;

            _paletteWeights[slot] = weights[slot];
            if (_paletteBindings[slot] is { } bindings)
                foreach (var binding in bindings)
                    binding.Mesh.SetBlendShapeValue(binding.Slot, weights[slot]);
        }
    }
}
