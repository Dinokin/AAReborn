using Godot;

namespace AAReborn.Characters.Rendering.Mmd;

internal sealed partial class MmdSkirtCloth
{
    private const float ContactReleaseCells = 2f;
    private readonly record struct LegFace(Surface Surface, int Start);
    private readonly record struct SliceHit(float Overlap, int Cell);
    private readonly record struct SlidingContact(int Face, Vector2 SkinWeights, int RayOffset, int RowOffset);

    private readonly record struct TrianglePatch(Vector3 A, Vector3 AB, Vector3 AC)
    {
        internal static TrianglePatch Posed(Surface surface, int start)
        {
            var a = surface.Posed[surface.Triangles[start]];
            return new(a, surface.Posed[surface.Triangles[start + 1]] - a, surface.Posed[surface.Triangles[start + 2]] - a);
        }

        internal Vector3 Point(Vector2 weights)
        {
            return A + AB * weights.X + AC * weights.Y;
        }

        internal Vector2 Weights(Vector3 point)
        {
            var offset = point - A;
            var normal = AB.Cross(AC);
            float areaSquared = normal.LengthSquared();
            if (areaSquared == 0f)
                return Vector2.Zero;
            var weights = new Vector2(offset.Cross(AC).Dot(normal), AB.Cross(offset).Dot(normal)).Max(Vector2.Zero) / areaSquared;

            return weights / Mathf.Max(1f, weights.X + weights.Y);
        }

        internal Vector3 ClosestPointInProjection(Vector3 origin, Vector3 tangent, float inverseHeight)
        {
            var delta = A - origin;
            var a = new Vector2(delta.Dot(tangent), delta.Y * inverseHeight);
            var ab = new Vector2(AB.Dot(tangent), AB.Y * inverseHeight);
            var ac = new Vector2(AC.Dot(tangent), AC.Y * inverseHeight);
            float area = ab.Cross(ac);
            // Looking along the contact ray, its origin projects inside the fold or onto one of its three edges.
            if (area != 0f)
            {
                float b = ac.Cross(a) / area;
                float c = a.Cross(ab) / area;
                if (b >= 0f && c >= 0f && b + c <= 1f)
                    return Point(new(b, c));
            }
            float onAB = EdgeParameter(a, ab);
            float onAC = EdgeParameter(a, ac);
            var bc = ac - ab;
            float onBC = EdgeParameter(a + ab, bc);
            float abDistance = (a + ab * onAB).LengthSquared();
            float acDistance = (a + ac * onAC).LengthSquared();
            float bcDistance = (a + ab + bc * onBC).LengthSquared();
            if (bcDistance < Mathf.Min(abDistance, acDistance))
                return Point(new(1f - onBC, onBC));

            return abDistance < acDistance ? A + AB * onAB : A + AC * onAC;
        }

        private static float EdgeParameter(Vector2 start, Vector2 edge)
        {
            float squared = edge.LengthSquared();
            return squared > 0f ? Mathf.Clamp(-start.Dot(edge) / squared, 0f, 1f) : 0f;
        }
    }

    private float SlideContact(Fabric garment, int start, SliceHit hit, float rest)
    {
        ref var contact = ref garment.Contacts[start / 3];
        if (contact.Face != 0)
        {
            var fabric = TrianglePatch.Posed(garment.Surface, start);
            var face = _legFaces[contact.Face];
            var skin = TrianglePatch.Posed(face.Surface, face.Start).Point(contact.SkinWeights);
            float retained = SlidingOverlap(skin, fabric, contact, hit.Overlap);
            if (retained > hit.Overlap && retained > rest)
                return retained;
        }
        if (hit.Overlap > rest)
        {
            int cell = _depthSource[hit.Cell];
            int faceIndex = _facesAtRays[cell];
            var face = _legFaces[faceIndex];
            int rayOffset = (hit.Cell % Directions - cell % Directions + Directions) % Directions;
            // The leg envelope borrows from adjacent cells. Carry that same offset as the skin point moves.
            contact = new(faceIndex, TrianglePatch.Posed(face.Surface, face.Start).Weights(RayPoint(cell, _rawDepth[cell])), rayOffset, hit.Cell / Directions - cell / Directions);
        }
        else
        {
            contact = default;
        }

        return hit.Overlap;
    }

    private float SlidingOverlap(Vector3 skin, TrianglePatch fabric, SlidingContact contact, float fresh)
    {
        float skinRadius = Mathf.Sqrt(skin.X * skin.X + skin.Z * skin.Z);
        if (skinRadius <= _rowHeight)
            return fresh;
        var rotation = Rays[contact.RayOffset];
        var ray = new Vector3(skin.X * rotation.X - skin.Z * rotation.Y, 0f, skin.Z * rotation.X + skin.X * rotation.Y) / skinRadius;
        var tangent = new Vector3(-ray.Z, 0f, ray.X) / Mathf.Max(_rowHeight, skinRadius * (Mathf.Tau / Directions));
        var origin = ray * skinRadius;
        origin.Y = skin.Y + contact.RowOffset * _sliceHeight;
        var point = fabric.ClosestPointInProjection(origin, tangent, 1f / _sliceHeight);
        float depth = ray.Dot(point);
        if (depth <= 0f)
            return fresh;
        float overlap = skinRadius + _rowHeight - depth;
        if (overlap <= fresh)
            return fresh;
        float separation = Mathf.Max(Mathf.Abs(tangent.Dot(point)), Mathf.Abs(point.Y - origin.Y) / _sliceHeight);

        return Mathf.Lerp(overlap, fresh, Mathf.SmoothStep(1f, ContactReleaseCells, separation));
    }

    private Vector3 RayPoint(int cell, float radius)
    {
        var radial = Rays[cell % Directions] * radius;
        return new(radial.X, _bottom + (cell / Directions) * _sliceHeight, radial.Y);
    }
}
