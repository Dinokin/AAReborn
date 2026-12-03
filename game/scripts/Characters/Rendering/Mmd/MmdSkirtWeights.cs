using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Characters.Rendering.Mmd;

internal static class MmdSkirtWeights
{
    private const int NativeInfluences = 4;
    private const int ExtendedInfluences = 8;

    private readonly record struct Panel(Vector3 FirstJoint, Vector3 InverseSeamLength);

    private readonly record struct Layout(Skeleton3D Rig, int Waist, Dictionary<int, Panel> Panels);

    private sealed class Palette(Skin skin, Skeleton3D rig, int waistBind, Panel?[] panels)
    {
        private readonly int[] _transferredBinds = new int[panels.Length];

        internal int WaistBind { get; } = waistBind;
        internal Transform3D WaistRest { get; } = rig.GetBoneGlobalRest(skin.GetBindBone(waistBind)) * skin.GetBindPose(waistBind);
        internal Panel?[] Panels { get; } = panels;

        internal int TransferTo(int bind)
        {
            if (_transferredBinds[bind] != 0)
                return _transferredBinds[bind] - 1;

            int bone = skin.GetBindBone(bind);
            var rest = rig.GetBoneGlobalRest(bone);
            int destination = bind;
            if (!(rest * skin.GetBindPose(bind)).IsEqualApprox(WaistRest))
            {
                // Waist and skirt bind scales can differ on the same card. Preserve the original waist contribution in the standing pose.
                destination = skin.GetBindCount();
                skin.AddBind(bone, rest.AffineInverse() * WaistRest);
            }
            _transferredBinds[bind] = destination + 1;

            return destination;
        }
    }

    internal static void Apply(List<MeshInstance3D> meshes, CharacterRig rig, BpsModel carrier)
    {
        var moving = new HashSet<int>();
        foreach (var body in carrier.Bodies)
            if (body.Writeback && body.Mass > 0 && body.MotionState != BpsMotionState.Kinematic && rig.Find(body.Name) is >= 0 and var bone)
                moving.Add(bone);

        var skeleton = rig.Skeleton;
        var panels = new Dictionary<int, Panel>(moving.Count);
        int waist = -1;
        foreach (int bone in moving)
        {
            int first = bone;
            int anchor = skeleton.GetBoneParent(first);
            while (moving.Contains(anchor))
            {
                first = anchor;
                anchor = skeleton.GetBoneParent(first);
            }
            if (anchor < 0)
                return;

            int parent = skeleton.GetBoneParent(anchor);
            if (parent < 0 || (waist >= 0 && waist != parent))
                return;

            waist = parent;
            var firstJoint = skeleton.GetBoneGlobalRest(first).Origin;
            var seam = firstJoint - skeleton.GetBoneGlobalRest(anchor).Origin;
            if (!seam.IsZeroApprox())
                panels.Add(bone, new(firstJoint, seam / seam.LengthSquared()));
        }
        if (panels.Count == 0)
            return;

        var layout = new Layout(skeleton, waist, panels);
        foreach (var instance in meshes)
            if (instance.Visible && instance.Skin is { } skin && instance.Mesh is ArrayMesh source && source.GetBlendShapeCount() == 0)
                AdjustMesh(instance, skin, source, layout);
    }

    private static void AdjustMesh(MeshInstance3D instance, Skin skin, ArrayMesh source, Layout layout)
    {
        int bindCount = skin.GetBindCount();
        int waistBind = -1;
        var panelBinds = new Panel?[bindCount];
        for (int bind = 0; bind < bindCount; bind++)
        {
            int bone = skin.GetBindBone(bind);
            if (bone == layout.Waist)
                waistBind = bind;
            else if (layout.Panels.TryGetValue(bone, out var panel))
                panelBinds[bind] = panel;
        }
        if (waistBind < 0)
            return;

        var palette = new Palette(skin, layout.Rig, waistBind, panelBinds);
        ArrayMesh? replacement = null;
        for (int surface = 0, count = source.GetSurfaceCount(); surface < count; surface++)
        {
            using var arrays = source.SurfaceGetArrays(surface);
            if (AdjustSurface(arrays, palette) && replacement is null)
            {
                replacement = new ArrayMesh();
                for (int previous = 0; previous < surface; previous++)
                {
                    using var unchanged = source.SurfaceGetArrays(previous);
                    CopySurface(previous, unchanged);
                }
            }
            if (replacement is not null)
                CopySurface(surface, arrays);
        }
        if (replacement is not null)
            instance.Mesh = replacement;

        void CopySurface(int surface, Godot.Collections.Array arrays)
        {
            replacement!.AddSurfaceFromArrays(source.SurfaceGetPrimitiveType(surface), arrays);
            replacement.SurfaceSetMaterial(surface, source.SurfaceGetMaterial(surface));
        }
    }

    private static bool AdjustSurface(Godot.Collections.Array arrays, Palette palette)
    {
        var positions = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var bones = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
        if (bones.Length != positions.Length * NativeInfluences)
            return false;

        var weights = arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();
        int[]? extendedBones = null;
        float[]? extendedWeights = null;
        Span<int> vertexBinds = stackalloc int[ExtendedInfluences];
        Span<float> vertexWeights = stackalloc float[ExtendedInfluences];
        bool changed = false;
        for (int vertex = 0; vertex < positions.Length; vertex++)
        {
            int start = vertex * NativeInfluences;
            int waistSlot = Array.IndexOf(bones, palette.WaistBind, start, NativeInfluences);
            if (waistSlot < 0 || weights[waistSlot] <= 0)
                continue;

            var rest = palette.WaistRest * positions[vertex];
            float movingWeight = 0;
            float weightedDepth = 0;
            for (int slot = start; slot < start + NativeInfluences; slot++)
            {
                if (weights[slot] <= 0 || palette.Panels[bones[slot]] is not { } panel)
                    continue;

                movingWeight += weights[slot];
                weightedDepth += weights[slot] * (rest - panel.FirstJoint).Dot(panel.InverseSeamLength);
            }
            if (weightedDepth <= 0 || movingWeight <= 0)
                continue;

            // DEVIATION: AA2 keeps the authored waist weights below the skirt joints; MMD dance poses release them over one seam length so the thigh can lift the cloth.
            float release = weights[waistSlot] * Mathf.SmoothStep(0f, 1f, weightedDepth / movingWeight);
            bones.AsSpan(start, NativeInfluences).CopyTo(vertexBinds);
            weights.AsSpan(start, NativeInfluences).CopyTo(vertexWeights);
            vertexBinds[NativeInfluences..].Clear();
            vertexWeights[NativeInfluences..].Clear();
            vertexWeights[waistSlot - start] -= release;
            for (int slot = start; slot < start + NativeInfluences; slot++)
            {
                int bind = bones[slot];
                if (weights[slot] <= 0 || !palette.Panels[bind].HasValue)
                    continue;

                int transferred = palette.TransferTo(bind);
                float weight = release * weights[slot] / movingWeight;
                int target = transferred == bind ? slot - start : vertexWeights.IndexOf(0f);
                vertexBinds[target] = transferred;
                vertexWeights[target] += weight;
            }

            if (extendedBones is null && vertexWeights[NativeInfluences..].ContainsAnyExcept(0f))
            {
                extendedBones = Expand(bones);
                extendedWeights = Expand(weights);
            }

            int stride = extendedBones is null ? NativeInfluences : ExtendedInfluences;
            vertexBinds[..stride].CopyTo((extendedBones ?? bones).AsSpan(vertex * stride));
            vertexWeights[..stride].CopyTo((extendedWeights ?? weights).AsSpan(vertex * stride));
            changed = true;
        }
        if (!changed)
            return false;

        arrays[(int)Mesh.ArrayType.Bones] = extendedBones ?? bones;
        arrays[(int)Mesh.ArrayType.Weights] = extendedWeights ?? weights;

        return true;
    }

    private static T[] Expand<T>(T[] original)
    {
        var expanded = new T[original.Length * ExtendedInfluences / NativeInfluences];
        for (int start = 0; start < original.Length; start += NativeInfluences)
            Array.Copy(original, start, expanded, start * ExtendedInfluences / NativeInfluences, NativeInfluences);

        return expanded;
    }
}
