using Godot;
using Array = Godot.Collections.Array;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed partial class JoltHair
{
    private void Restore()
    {
        foreach (Replacement replacement in _replacements)
        {
            if (GodotObject.IsInstanceValid(replacement.Node) && replacement.Node.Mesh == replacement.Dynamic)
                replacement.Node.Mesh = replacement.Original;
        }

        _replacements.Clear();
    }

    private void Replace(ref Source source)
    {
        var node = (MeshInstance3D)GodotObject.InstanceFromId(source.Node)!;
        var mesh = (ArrayMesh)node.Mesh;
        ArrayMesh replacement = CopyMesh(mesh);
        _replacements.Add(new Replacement(node, mesh, replacement));
        source.Destination = replacement.GetInstanceId();
        node.Mesh = replacement;
    }

    internal static ArrayMesh CopyMesh(ArrayMesh original)
    {
        var mesh = new ArrayMesh();

        for (var surface = 0; surface < original.GetSurfaceCount(); surface++)
        {
            using Array arrays = original.SurfaceGetArrays(surface);
            Mesh.ArrayFormat flags = original.SurfaceGetFormat(surface) & Mesh.ArrayFormat.FlagUse8BoneWeights;
            mesh.AddSurfaceFromArrays(original.SurfaceGetPrimitiveType(surface), arrays, flags: flags | Mesh.ArrayFormat.FlagUseDynamicUpdate);
            mesh.SurfaceSetMaterial(surface, original.SurfaceGetMaterial(surface));
        }

        return mesh;
    }

    private readonly record struct Replacement(MeshInstance3D Node, ArrayMesh Original, ArrayMesh Dynamic);
}