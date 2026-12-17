using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal partial class CharacterPhysics
{
    private const float SkirtClearanceTolerance = 0.02f;
    private const int SkirtOpeningStepDegrees = 2;
    private const int MaximumSkirtOpeningDegrees = 45;
    private const int SkirtOpeningSideAngleDegrees = 45;

    private void ReduceEncounterSkirtOverlap()
    {
        Body[] moving = _bodies.Where(body => body.IsSkirt && !body.RigidBody.Freeze).ToArray();

        if (moving.Length == 0)
            return;

        var anchors = new Dictionary<int, Vector3>();

        foreach (Body body in _bodies)
        {
            if (body.IsSkirt && body.RigidBody.Freeze)
                anchors.TryAdd(body.Bone, body.RigidRest.Origin);
        }

        if (anchors.Count < 2)
            return;

        var wearer = new List<WearerCollider>();

        foreach (Body body in _bodies)
        {
            if (_liquidAttachmentBones.ContainsKey(body.RigidBody) && body.RigidBody.Freeze)
                wearer.Add(new WearerCollider(body.Definition, ReadClearanceCapsule(body)));
        }

        if (wearer.Count == 0)
            return;

        Vector3 waistCenter = anchors.Values.Aggregate(Vector3.Zero, (sum, point) => sum + point) / anchors.Count;
        Vector3 skirtCenter = moving.Aggregate(Vector3.Zero, (sum, body) => sum + body.RigidRest.Origin) / moving.Length;
        Vector3 down = (skirtCenter - waistCenter).Normalized();
        CharacterSkeleton rig = moving[0].Rig.Skeleton;
        var opened = false;

        foreach (IGrouping<int, Body> chain in moving.GroupBy(FindAnchor))
        {
            if (chain.Key == NoBone)
                continue;

            Vector3 waistAnchor = anchors[chain.Key];
            Vector3 axis = down.Cross(waistAnchor - waistCenter).Normalized();

            if (axis == Vector3.Zero)
                continue;

            Body? attachedLink = chain.FirstOrDefault(body => body.FixedPivot.HasValue);
            Vector3 pivot = attachedLink is { FixedPivot: { } jointAnchor } ? attachedLink.RigidRest * jointAnchor : waistAnchor;
            float sideAngle = Mathf.DegToRad(SkirtOpeningSideAngleDegrees);
            Transform3D opening = FindSkirtOpening(ReadClearancePairs(chain, wearer), pivot, [axis, axis.Rotated(down, sideAngle), axis.Rotated(down, -sideAngle)]);

            if (opening == Transform3D.Identity)
                continue;

            // DEVIATION: original starts the skirt in the incoming pose; Reborn can swing a chain clear at reset. Reason: reduce initial wearer contacts while preserving the authored joint frames.
            foreach (Body body in chain)
            {
                body.RigidBody.Transform = opening * body.RigidRest;
                body.RigidBody.ForceUpdateTransform();
            }

            opened = true;
        }

        if (opened)
            foreach (Body body in _writeback)
            {
                if (body.IsSkirt)
                    WriteBone(body);
            }

        int FindAnchor(Body body)
        {
            int bone = body.Bone;

            while (bone >= 0 && !anchors.ContainsKey(bone))
                bone = rig.GetBoneParent(bone);

            return bone;
        }
    }

    private static List<ClearancePair> ReadClearancePairs(IEnumerable<Body> chain, List<WearerCollider> colliders)
    {
        var pairs = new List<ClearancePair>();

        foreach (Body body in chain)
        {
            ClearanceCapsule? capsule = ReadClearanceCapsule(body);

            foreach (WearerCollider collider in colliders)
            {
                if ((body.Definition.Group & collider.Definition.CollidesWith) == 0 || (collider.Definition.Group & body.Definition.CollidesWith) == 0)
                    continue;

                // Leave a chain in its authored pose if any of its contacts need a box test.
                if (capsule is not { } skirt || collider.Capsule is not { } wearer)
                    return [];

                pairs.Add(new ClearancePair(skirt, wearer));
            }
        }

        return pairs;
    }

    private static ClearanceCapsule? ReadClearanceCapsule(Body body)
    {
        Transform3D pose = body.RigidRest;

        switch (body.RigidBody.GetChild<CollisionShape3D>(0).Shape)
        {
            case SphereShape3D sphere:
                return new ClearanceCapsule(pose.Origin, pose.Origin, sphere.Radius);
            case CapsuleShape3D capsule:
                Vector3 offset = pose.Basis.Y * (capsule.Height * 0.5f - capsule.Radius);

                return new ClearanceCapsule(pose.Origin - offset, pose.Origin + offset, capsule.Radius);
            default:
                return null;
        }
    }

    private static Transform3D FindSkirtOpening(List<ClearancePair> pairs, Vector3 pivot, ReadOnlySpan<Vector3> axes)
    {
        SkirtOverlap authored = MeasureSkirtOverlap(pairs, Transform3D.Identity);
        SkirtOverlap best = authored;
        Transform3D opening = Transform3D.Identity;

        for (int angle = SkirtOpeningStepDegrees; angle < MaximumSkirtOpeningDegrees + SkirtOpeningStepDegrees && best.Deepest > 0; angle += SkirtOpeningStepDegrees)
        {
            float radians = Mathf.DegToRad(Math.Min(angle, MaximumSkirtOpeningDegrees));

            foreach (Vector3 axis in axes)
            {
                var rotation = new Basis(axis, radians);
                var candidate = new Transform3D(rotation, pivot - rotation * pivot);
                SkirtOverlap overlap = MeasureSkirtOverlap(pairs, candidate);

                if (overlap.Deepest > authored.Deepest || overlap.SquaredDepths >= best.SquaredDepths)
                    continue;

                if (overlap.Deepest == 0)
                    return candidate;

                best = overlap;
                opening = candidate;
            }
        }

        return opening;
    }

    private static SkirtOverlap MeasureSkirtOverlap(List<ClearancePair> pairs, Transform3D opening)
    {
        float deepest = 0;
        float squaredDepths = 0;

        foreach (ClearancePair pair in pairs)
        {
            Vector3[] closest = Geometry3D.GetClosestPointsBetweenSegments(opening * pair.Skirt.Start, opening * pair.Skirt.End, pair.Wearer.Start, pair.Wearer.End);
            float depth = pair.Skirt.Radius + pair.Wearer.Radius - closest[0].DistanceTo(closest[1]);

            if (depth <= SkirtClearanceTolerance)
                continue;

            deepest = Mathf.Max(deepest, depth);
            squaredDepths += depth * depth;
        }

        return new SkirtOverlap(deepest, squaredDepths);
    }

    private readonly record struct ClearanceCapsule(Vector3 Start, Vector3 End, float Radius);
    private readonly record struct WearerCollider(BpsBody Definition, ClearanceCapsule? Capsule);
    private readonly record struct ClearancePair(ClearanceCapsule Skirt, ClearanceCapsule Wearer);
    private readonly record struct SkirtOverlap(float Deepest, float SquaredDepths);
}