using AAReborn.Formats;
using Godot;

namespace AAReborn.Rendering.Poser;

internal static class PoserGlbObject
{
    internal static Node3D? Import(byte[] bytes, string? source = null, Func<string, string>? resolveDependency = null, Action<GltfState, Node3D>? onImport = null)
    {
        ReadOnlySpan<byte> document = GlbFormat.ReadDocument(bytes, resolveDependency is null ? null : SetDependencyOrigin);

        if (document.IsEmpty)
            return null;

        using var importer = new GltfDocument();

        using var state = new GltfState
        {
            HandleBinaryImageMode = GltfState.HandleBinaryImageModeEnum.EmbedAsUncompressed,
            CreateAnimations = false
        };

        // Godot takes the base directory of this argument when resolving relative buffer and image URIs.
        if (importer.AppendFromBuffer(document, source?.Replace('\\', '/') ?? "", state, 0) != Error.Ok)
            return null;

        if (importer.GenerateScene(state) is not { } imported)
            return null;

        var hasMesh = false;
        Node3D root = KeepVisuals(imported);

        if (hasMesh)
            try
            {
                onImport?.Invoke(state, root);

                return root;
            }
            catch
            {
                root.Free();

                throw;
            }

        root.Free();

        return null;

        void SetDependencyOrigin(string relative)
        {
            source = resolveDependency!(relative);
        }

        Node3D KeepVisuals(Node node)
        {
            if (node.GetType() != typeof(Node3D) && node is not (MeshInstance3D or Skeleton3D or BoneAttachment3D))
            {
                var pivot = new Node3D
                {
                    Name = node.Name
                };

                if (node is Node3D spatial)
                {
                    pivot.Transform = spatial.Transform;
                    pivot.Visible = spatial.Visible;
                }

                node.ReplaceBy(pivot);
                node.Free();
                node = pivot;
            }

            if (node is MeshInstance3D { Mesh: { } mesh } && mesh.GetSurfaceCount() != 0)
                hasMesh = true;

            for (int index = 0, count = node.GetChildCount(); index < count; index++)
                KeepVisuals(node.GetChild(index));

            return (Node3D)node;
        }
    }
}