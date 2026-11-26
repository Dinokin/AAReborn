using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal partial class CharacterPhysics
{
    private const float SkirtClearanceTolerance = 0.02f;
    private const int SkirtOpeningStepDegrees = 2;
    private const int MaximumSkirtOpeningDegrees = 90;
    private const int SkirtOpeningSideAngleDegrees = 45;

    private readonly record struct ClearanceCapsule(Vector3 Start, Vector3 End, float Radius);
    private readonly record struct WearerCollider(BpsBody Definition, ClearanceCapsule? Capsule);
    private readonly record struct ClearancePair(ClearanceCapsule Skirt, ClearanceCapsule Wearer);
    private readonly record struct SkirtOverlap(float Deepest, float SquaredDepths);

    private void ReduceEncounterSkirtOverlap()
    {
        var moving = _bodies.Where(body => body.IsSkirt && !body.RigidBody.Freeze).ToArray();
        if (moving.Length == 0)
            return;

        var anchors = new Dictionary<int, Vector3>();
        foreach (var body in _bodies)
        {
            if (body.IsSkirt && body.RigidBody.Freeze)
                anchors.TryAdd(body.Bone, body.RigidRest.Origin);
        }
        if (anchors.Count < 2)
            return;

        var wearer = new List<WearerCollider>();
        foreach (var body in _bodies)
        {
            if (_liquidAttachmentBones.ContainsKey(body.RigidBody) && body.RigidBody.Freeze)
                wearer.Add(new(body.Definition, ReadClearanceCapsule(body)));
        }
        if (wearer.Count == 0)
            return;

        var waistCenter = anchors.Values.Aggregate(Vector3.Zero, (sum, point) => sum + point) / anchors.Count;
        var skirtCenter = moving.Aggregate(Vector3.Zero, (sum, body) => sum + body.RigidRest.Origin) / moving.Length;
        var down = (skirtCenter - waistCenter).Normalized();
        var rig = moving[0].Rig.Skeleton;
        bool opened = false;

        foreach (var chain in moving.GroupBy(FindAnchor))
        {
            if (chain.Key == NoBone)
                continue;

            var waistAnchor = anchors[chain.Key];
            var axis = down.Cross(waistAnchor - waistCenter).Normalized();
            if (axis == Vector3.Zero)
                continue;

            var attachedLink = chain.FirstOrDefault(body => body.FixedPivot.HasValue);
            var pivot = attachedLink is { FixedPivot: { } jointAnchor } ? attachedLink.RigidRest * jointAnchor : waistAnchor;
            float sideAngle = Mathf.DegToRad(SkirtOpeningSideAngleDegrees);
            var opening = FindSkirtOpening(ReadClearancePairs(chain, wearer), pivot, [axis, axis.Rotated(down, sideAngle), axis.Rotated(down, -sideAngle)]);
            if (opening == Transform3D.Identity)
                continue;

            // DEVIATION: original starts the skirt in the incoming pose; Reborn can swing a chain clear at reset. Reason: reduce initial wearer contacts while preserving the authored joint frames.
            foreach (var body in chain)
            {
                body.RigidBody.Transform = opening * body.RigidRest;
                body.RigidBody.ForceUpdateTransform();
            }
            opened = true;
        }

        if (opened)
        {
            foreach (var body in _writeback)
            {
                if (body.IsSkirt)
                    WriteBone(body);
            }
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
        foreach (var body in chain)
        {
            var capsule = ReadClearanceCapsule(body);
            foreach (var collider in colliders)
            {
                if ((body.Definition.Group & collider.Definition.CollidesWith) == 0 || (collider.Definition.Group & body.Definition.CollidesWith) == 0)
                    continue;

                // Leave a chain in its authored pose if any of its contacts need a box test.
                if (capsule is not { } skirt || collider.Capsule is not { } wearer)
                    return [];

                pairs.Add(new(skirt, wearer));
            }
        }

        return pairs;
    }

    private static ClearanceCapsule? ReadClearanceCapsule(Body body)
    {
        var pose = body.RigidRest;
        switch (body.RigidBody.GetChild<CollisionShape3D>(0).Shape)
        {
            case SphereShape3D sphere:
                return new(pose.Origin, pose.Origin, sphere.Radius);
            case CapsuleShape3D capsule:
                var offset = pose.Basis.Y * (capsule.Height * 0.5f - capsule.Radius);
                return new(pose.Origin - offset, pose.Origin + offset, capsule.Radius);
            default:
                return null;
        }
    }

    private static Transform3D FindSkirtOpening(List<ClearancePair> pairs, Vector3 pivot, ReadOnlySpan<Vector3> axes)
    {
        var authored = MeasureSkirtOverlap(pairs, Transform3D.Identity);
        var best = authored;
        var opening = Transform3D.Identity;
        for (int angle = SkirtOpeningStepDegrees; angle < MaximumSkirtOpeningDegrees + SkirtOpeningStepDegrees && best.Deepest > 0; angle += SkirtOpeningStepDegrees)
        {
            float radians = Mathf.DegToRad(Math.Min(angle, MaximumSkirtOpeningDegrees));
            foreach (var axis in axes)
            {
                var rotation = new Basis(axis, radians);
                var candidate = new Transform3D(rotation, pivot - rotation * pivot);
                var overlap = MeasureSkirtOverlap(pairs, candidate);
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
        foreach (var pair in pairs)
        {
            var closest = Geometry3D.GetClosestPointsBetweenSegments(opening * pair.Skirt.Start, opening * pair.Skirt.End, pair.Wearer.Start, pair.Wearer.End);
            float depth = pair.Skirt.Radius + pair.Wearer.Radius - closest[0].DistanceTo(closest[1]);
            if (depth <= SkirtClearanceTolerance)
                continue;

            deepest = Mathf.Max(deepest, depth);
            squaredDepths += depth * depth;
        }

        return new(deepest, squaredDepths);
    }
}
