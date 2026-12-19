using Godot;

namespace AAReborn.Rendering.Poser;

internal static class PoserObjectPhysics
{
    // AA2 body groups occupy the low 16 bits in the Poser world.
    internal const uint ObjectLayer = 1u << 16;

    internal static StaticBody3D? Create(Node3D pivot, Node3D visual)
    {
        Transform3D placement = pivot.GlobalTransform.Orthonormalized();

        if (placement.Basis.Determinant() < 0f)
            placement.Basis.X = -placement.Basis.X;

        Transform3D inverse = placement.AffineInverse();
        var triangles = new List<Vector3>();
        Collect(visual);

        if (triangles.Count == 0)
            return null;

        var body = new StaticBody3D { Name = "FixedProp", CollisionLayer = ObjectLayer, CollisionMask = ObjectLayer };
        body.AddChild(new CollisionShape3D { Shape = new ConcavePolygonShape3D { Data = triangles.ToArray(), BackfaceCollision = true } });
        pivot.AddChild(body);
        body.GlobalTransform = placement;

        return body;

        void Collect(Node3D node)
        {
            if (!node.Visible)
                return;

            if (node is MeshInstance3D { Mesh: { } mesh } instance)
            {
                Transform3D relative = inverse * node.GlobalTransform;
                using ArrayMesh? posed = instance.GetSkinReference() is null ? null : instance.BakeMeshFromCurrentSkeletonPose();
                Vector3[] faces = (posed is not null && posed.GetSurfaceCount() != 0 ? posed : mesh).GetFaces();

                for (var index = 0; index < faces.Length; index++)
                    faces[index] = relative * faces[index];

                triangles.AddRange(faces);
            }

            for (var index = 0; index < node.GetChildCount(); index++)
            {
                if (node.GetChild(index) is Node3D child)
                    Collect(child);
            }
        }
    }
}