using Godot;

namespace AAReborn.Characters.Rendering.Mmd;

internal sealed partial class MmdSkirtCloth
{
    private static bool FitPanels(Skeleton3D rig, List<MeshInstance3D> meshes, HashSet<int> moving, Panel[] panels)
    {
        var center = Vector3.Zero;
        foreach (var panel in panels)
            center += panel.Rest.Origin;
        center /= panels.Length;
        float seamCosine = Mathf.Cos(Mathf.Tau / panels.Length);
        var samples = Array.ConvertAll(panels, static _ => new List<Vector3>());

        foreach (var mesh in meshes)
        {
            if (!mesh.Visible || mesh.Skin is not { } skin || mesh.Mesh is not ArrayMesh source)
                continue;
            var rest = new Transform3D[skin.GetBindCount()];
            var loose = new bool[rest.Length];
            bool hasFabric = false;
            for (int bind = 0; bind < rest.Length; bind++)
            {
                int bone = skin.GetBindBone(bind);
                rest[bind] = rig.GetBoneGlobalRest(bone) * skin.GetBindPose(bind);
                loose[bind] = moving.Contains(bone);
                hasFabric |= loose[bind];
            }
            if (!hasFabric)
                continue;

            for (int surface = 0; surface < source.GetSurfaceCount(); surface++)
            {
                using var arrays = source.SurfaceGetArrays(surface);
                var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                var bones = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
                var weights = arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();
                int stride = bones.Length / vertices.Length;
                for (int index = 0; index < vertices.Length; index++)
                {
                    var position = Vector3.Zero;
                    bool fabric = false;
                    for (int slot = index * stride, end = slot + stride; slot < end; slot++)
                    {
                        if (weights[slot] <= 0f)
                            continue;
                        int bind = bones[slot];
                        position += (rest[bind] * vertices[index]) * weights[slot];
                        fabric |= loose[bind];
                    }
                    if (!fabric)
                        continue;
                    var direction = (position - center) * new Vector3(1, 0, 1);
                    direction = direction.Normalized();
                    for (int panel = 0; panel < panels.Length; panel++)
                        if (position.Y < panels[panel].Rest.Origin.Y && direction.Dot(panels[panel].Radial) >= seamCosine)
                            samples[panel].Add(position);
                }
            }
        }

        for (int index = 0; index < panels.Length; index++)
        {
            var panel = panels[index];
            var points = samples[index];
            if (points.Count < 3)
                return false;
            var side = Vector3.Up.Cross(panel.Radial);
            float top = panel.Rest.Origin.Y;
            float bottom = points.Min(static point => point.Y);
            float length = top - bottom;
            if (length <= Mathf.Epsilon)
                return false;
            var endpoints = new Vector3[8];
            for (int row = 0; row < 2; row++)
            {
                float sum = 0f, left = float.PositiveInfinity, right = float.NegativeInfinity;
                int count = 0;
                foreach (var point in points)
                {
                    float fraction = (top - point.Y) / length;
                    if ((row == 0 && fraction > 0.25f) || (row == 1 && fraction < 0.75f))
                        continue;
                    float lateral = side.Dot(point);
                    left = Mathf.Min(left, lateral);
                    right = Mathf.Max(right, lateral);
                    sum += panel.Radial.Dot(point);
                    count++;
                }
                if (count == 0 || right <= left)
                    return false;
                var midline = panel.Radial * (sum / count) + Vector3.Up * (row == 0 ? top : bottom);
                for (int corner = 0; corner < 4; corner++)
                    endpoints[4 * row + corner] = (midline + side * (corner < 2 ? left : right)) * MetresPerUnit + panel.Radial * (corner % 2 == 0 ? -HalfThickness : HalfThickness);
            }
            var midpoint = (endpoints[0] + endpoints[7]) * 0.5f;
            for (int i = 0; i < endpoints.Length; i++)
                endpoints[i] -= midpoint;
            panel.SurfaceCenter = midpoint;
            var bands = new List<Band>();
            for (int joint = panel.Bone; ;)
            {
                var jointRest = rig.GetBoneGlobalRest(joint);
                float depth = Mathf.Clamp((top - jointRest.Origin.Y) / length, 0f, MaximumBandDepth);
                var remaining = (Vector3[])endpoints.Clone();
                var whole = (Vector3[])endpoints.Clone();
                // Adjacent bands share the sewn edge. Contact too close to the pivot cannot be resolved by rotating this band.
                float halfWidth = endpoints[0].DistanceTo(endpoints[2]) * 0.5f;
                float start = depth + Mathf.Min((1f - depth) * 0.5f, halfWidth / (length * MetresPerUnit));
                for (int corner = 0; corner < 4; corner++)
                {
                    remaining[corner] = remaining[corner].Lerp(remaining[corner + 4], start);
                    whole[corner] = whole[corner].Lerp(whole[corner + 4], depth);
                }
                var offset = (remaining[0] + remaining[7]) * 0.5f;
                for (int i = 0; i < remaining.Length; i++)
                {
                    remaining[i] -= offset;
                    whole[i] -= offset;
                }
                var shape = new ConvexPolygonShape3D { Margin = HalfThickness, Points = remaining };
                bands.Add(new(joint, rig.GetBoneParent(joint), jointRest, shape, midpoint + offset) { SeamShape = new ConvexPolygonShape3D { Margin = HalfThickness, Points = whole } });
                if (depth >= LooseHemDepth)
                    break;

                int next = -1;
                foreach (int child in rig.GetBoneChildren(joint))
                {
                    if (!moving.Contains(child))
                        continue;
                    if (next >= 0)
                        return false;
                    next = child;
                }
                if (next < 0)
                    break;
                joint = next;
            }
            if (bands.Count < 2)
                return false;
            panel.Bands = bands.ToArray();
        }

        return true;
    }
}
