using AAReborn.Poser;
using AAReborn.Rendering.Characters.Shared;
using Godot;
using Godot.Collections;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private SceneEntry? PickAt(Vector2 pixel)
    {
        const int markerHitRadius = 18;
        Vector3 start = _editor.ProjectPosition(pixel, _editor.Near);
        Vector3 end = _editor.ProjectPosition(pixel, _editor.Far);
        float nearest = float.PositiveInfinity;
        SceneEntry? marker = null;

        foreach (SceneEntry entry in _scene.Items.Values)
        {
            if (entry.Item.Kind is not (PoserItemKind.Camera or PoserItemKind.Light) || entry.Visual is null || !entry.Pivot.IsVisibleInTree())
                continue;

            Vector3 position = entry.Pivot.GlobalPosition;
            float distance = start.DistanceSquaredTo(position);

            if (distance < nearest && !_editor.IsPositionBehind(position) && _editor.UnprojectPosition(position).DistanceSquaredTo(pixel) <= markerHitRadius * markerHitRadius)
            {
                nearest = distance;
                marker = entry;
            }
        }

        MeshInstance3D? nearestMesh = null;

        // Renderer bounds follow the registered skin, including limbs that have moved outside the rest mesh.
        long[] instances = RenderingServer.InstancesCullRay(start, end, _stage.World3D.Scenario);
        const int stackLimit = 32;
        Span<CharacterSkeleton.PickCandidate> candidates = instances.Length <= stackLimit ? stackalloc CharacterSkeleton.PickCandidate[instances.Length] : new CharacterSkeleton.PickCandidate[instances.Length];
        var count = 0;
        int nearestOrder = -1;

        for (var order = 0; order < instances.Length; order++)
        {
            var id = (ulong)instances[order];

            if (InstanceFromId(id) is not MeshInstance3D { Mesh: { } mesh } visual || (visual.Layers & CameraCullMask) == 0 || visual.CastShadow == GeometryInstance3D.ShadowCastingSetting.ShadowsOnly || !visual.IsVisibleInTree())
                continue;

            Transform3D transform = visual.GlobalTransform;

            if (transform.Basis.Determinant() == 0)
                continue;

            Transform3D inverse = transform.AffineInverse();

            if (visual.Skin is not null && visual.GetNodeOrNull<CharacterSkeleton>(visual.Skeleton) is { } rig)
            {
                candidates[count++] = new CharacterSkeleton.PickCandidate(rig.Handle, id, transform, inverse * start, inverse * end, order);

                continue;
            }

            using ArrayMesh? posed = visual.GetSkinReference() is null ? null : visual.BakeMeshFromCurrentSkeletonPose();
            TriangleMesh? triangles = (posed is not null && posed.GetSurfaceCount() != 0 ? posed : mesh).GenerateTriangleMesh();

            if (triangles is null)
                continue;

            using Dictionary intersection = triangles.IntersectSegment(inverse * start, inverse * end);

            if (!intersection.TryGetValue("position", out Variant point))
                continue;

            float distance = start.DistanceSquaredTo(transform * point.AsVector3());

            if (distance < nearest)
            {
                nearest = distance;
                nearestOrder = order;
                nearestMesh = visual;
            }
        }

        if (count != 0)
        {
            candidates = candidates[..count];
            CharacterSkeleton.Intersect(candidates);

            foreach (ref readonly CharacterSkeleton.PickCandidate candidate in candidates)
            {
                if (candidate.Hit == 0)
                    continue;

                float distance = start.DistanceSquaredTo(candidate.World * candidate.Point);

                // Equal distances preserve marker priority and the renderer's original order.
                if (distance < nearest || (distance == nearest && candidate.Order < nearestOrder))
                {
                    nearest = distance;
                    nearestOrder = candidate.Order;
                    nearestMesh = InstanceFromId(candidate.Mesh) as MeshInstance3D;
                }
            }
        }

        for (Node? ancestor = nearestMesh; ancestor is not null; ancestor = ancestor.GetParent())
        {
            if (_scene.Owners.TryGetValue(ancestor, out SceneEntry? owner))
                return owner;
        }

        return marker;
    }
}