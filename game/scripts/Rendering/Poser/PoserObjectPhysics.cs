using Godot;

namespace AAReborn.Rendering.Poser;

internal static class PoserObjectPhysics
{
    // AA2 body groups occupy the low 16 bits in the Poser world.
    internal const uint ObjectLayer = 1u << 16;

    internal static PhysicsBody3D? Create(Node3D pivot, Node3D visual, bool movable)
    {
        Transform3D placement = pivot.GlobalTransform.Orthonormalized();

        if (placement.Basis.Determinant() < 0f)
            placement.Basis.X = -placement.Basis.X;

        Transform3D inverse = placement.AffineInverse();
        PhysicsBody3D body = movable ? new RigidBody3D { Freeze = true, ContinuousCd = true } : new StaticBody3D();
        body.Name = movable ? "MovableProp" : "FixedProp";
        body.CollisionLayer = ObjectLayer;
        body.CollisionMask = movable ? ObjectLayer | ushort.MaxValue : ObjectLayer;
        var triangles = new List<Vector3>();
        Collect(visual);

        if (triangles.Count != 0)
            body.AddChild(new CollisionShape3D { Shape = new ConcavePolygonShape3D { Data = triangles.ToArray(), BackfaceCollision = true } });

        if (body.GetChildCount() == 0)
        {
            body.Free();

            return null;
        }

        body.TopLevel = movable;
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

                if (movable && faces.Length > 0)
                    body.AddChild(new CollisionShape3D { Shape = new ConvexPolygonShape3D { Points = faces } });
                else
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