using AAReborn.Formats;
using Godot;
using Godot.Collections;

namespace AAReborn.Rendering.Poser.Objects;

internal static class PoserGlbObject
{
    private static readonly StringName SourceJoint = "poser_source_joint";

    internal static string JointName(string? name, int index) => string.IsNullOrEmpty(name) ? $"__gltf_node_{index}" : name;

    private static void PreserveJointNames(GltfState state, Node3D root)
    {
        Array<GltfNode> nodes = state.GetNodes();
        Array<GltfSkeleton> skeletons = state.GetSkeletons();
        System.Collections.Generic.Dictionary<string, string> renamed = new(StringComparer.Ordinal);

        for (var i = 0; i < nodes.Count; i++)
        {
            GltfNode node = nodes[i];
            string original = JointName(node.OriginalName, i);
            string imported = node.ResourceName;

            if (original == imported)
                continue;

            if (node.Skeleton < 0)
            {
                renamed[imported] = original;

                continue;
            }

            Skeleton3D skeleton = skeletons[node.Skeleton].GetGodotSkeleton();
            int bone = skeleton.FindBone(imported);

            if (bone >= 0)
                skeleton.SetBoneMeta(bone, SourceJoint, original);
        }

        if (renamed.Count != 0)
            RestoreNames(root);

        // Godot replaces importer mesh nodes during generation. Only the finished tree owns live instances.
        void RestoreNames(Node node)
        {
            if (node is not Skeleton3D && renamed.TryGetValue(node.Name, out string? original))
                node.SetMeta(SourceJoint, original);

            for (int i = 0, count = node.GetChildCount(); i < count; i++)
                RestoreNames(node.GetChild(i));
        }
    }

    internal static string BoneName(Skeleton3D skeleton, int index) => skeleton.HasBoneMeta(index, SourceJoint) ? skeleton.GetBoneMeta(index, SourceJoint).AsString() : skeleton.GetBoneName(index);

    internal static string SpatialName(Node node) => node.HasMeta(SourceJoint) ? node.GetMeta(SourceJoint).AsString() : node.Name;

    internal static Node3D? Import(byte[] bytes, string source, Func<string, string> resolveDependency)
    {
        ReadOnlySpan<byte> document = GlbFormat.ReadDocument(bytes, SetDependencyOrigin);

        if (document.IsEmpty)
            return null;

        using var importer = new GltfDocument();

        using var state = new GltfState
        {
            HandleBinaryImageMode = GltfState.HandleBinaryImageModeEnum.EmbedAsUncompressed,
            CreateAnimations = false
        };

        // Godot takes the base directory of this argument when resolving relative buffer and image URIs.
        if (importer.AppendFromBuffer(document, source.Replace('\\', '/'), state, 0) != Error.Ok)
            return null;

        if (importer.GenerateScene(state) is not { } imported)
            return null;

        var hasMesh = false;
        Node3D root = KeepVisuals(imported);

        if (hasMesh)
            try
            {
                PreserveJointNames(state, root);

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
            source = resolveDependency(relative);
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