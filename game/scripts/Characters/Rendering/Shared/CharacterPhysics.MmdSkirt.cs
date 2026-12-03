using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal partial class CharacterPhysics
{
    // DEVIATION: AA2 uses authored skirt gravity. VMD dances need faster settling and clearance for poses without AA2 skirt animation.
    private const float MmdSkirtGravityScale = 10f;
    private const float MmdSkirtSwingWeight = 0.20f;
    private const float MmdThighRadiusScale = 1.35f;
    private const float MmdDrapeLengthFraction = 0.35f;
    private const float MmdContactLeadFraction = 0.4f;
    private const int MinimumMmdPanelCount = 3;
    private const float MaximumMmdPanelTilt = Mathf.Pi * 0.55f;

    private MmdLegCollider[] _mmdLegs = [];
    private MmdSkirtPanel[] _mmdPanels = [];
    private Skeleton3D? _mmdSkirtRig;

    private readonly record struct MmdSkirtRest(Vector3 Pivot, Vector3 Outward, Vector3 RestRadial);
    private readonly record struct MmdPanelSize(float Reach, float Radius, float HalfWidthSlope, float Thickness);
    private readonly record struct MmdContact(float Angle, float Distance);
    private readonly record struct MmdCapsuleEnds(Vector3 First, Vector3 Last);
    private sealed record MmdSkirtLink(MmdSkirtPanel Panel, Quaternion BindRotation, Vector3 LinkDirection, float Distance);

    private sealed class MmdLegCollider(Body body, float halfSegment, float radius)
    {
        internal Body Body { get; } = body;
        internal float Radius { get; } = radius;
        internal MmdCapsuleEnds Ends { get; private set; }

        internal void Update(Transform3D pose)
        {
            var extent = pose.Basis.Y * halfSegment;
            Ends = new(pose.Origin + extent, pose.Origin - extent);
        }
    }

    private sealed class MmdSkirtPanel(int anchor, MmdSkirtRest rest, MmdPanelSize size, MmdLegCollider[] colliders)
    {
        private readonly MmdContact[] _contacts = new MmdContact[colliders.Length * 2];
        private readonly float[] _bindAngles = new float[colliders.Length * 2];
        private readonly float _drapeLength = size.Reach * MmdDrapeLengthFraction;
        private Quaternion _rotation;
        private Vector3 _outward, _axis;
        private int _count;
        internal int Anchor { get; } = anchor;
        internal Vector3 Radial => rest.RestRadial;
        internal float Azimuth { get; } = Mathf.Atan2(rest.RestRadial.Z, rest.RestRadial.X);
        private MmdSkirtPanel _previous = null!, _next = null!;
        private float _previousInfluence, _nextInfluence;

        internal void Join(MmdSkirtPanel previous, MmdSkirtPanel next)
        {
            _previous = previous;
            _next = next;
            // Mesh vertices between chains blend both bones. Carry the contact direction to the seam halfway between them.
            _previousInfluence = SeamInfluence(previous);
            _nextInfluence = SeamInfluence(next);
        }

        private float SeamInfluence(MmdSkirtPanel neighbor)
        {
            float cosine = Radial.Dot(neighbor.Radial);

            return cosine > 0f ? Mathf.Sqrt((1f + cosine) * 0.5f) : 0f;
        }

        internal void Update(Transform3D pose, bool binding = false)
        {
            _rotation = pose.Basis.Orthonormalized().GetRotationQuaternion();
            var outward = _rotation * rest.Outward;
            _outward = new Vector3(outward.X, 0, outward.Z).Normalized();
            _count = 0;
            if (_outward.IsZeroApprox())
                return;

            _axis = Vector3.Down.Cross(_outward);
            var pivot = pose * rest.Pivot;
            for (int index = 0; index < colliders.Length; index++)
            {
                var collider = colliders[index];
                var first = collider.Ends.First - pivot;
                var last = collider.Ends.Last - pivot;
                float firstDepth = -first.Y;
                float lastDepth = -last.Y;
                if (Mathf.Min(firstDepth, lastDepth) > size.Reach + collider.Radius)
                    continue;

                // Test the part of a leg crossing the fabric even when its knee or foot is below the hem.
                if (firstDepth < size.Reach && lastDepth > size.Reach)
                    last = first.Lerp(last, (size.Reach - firstDepth) / (lastDepth - firstDepth));
                else if (lastDepth < size.Reach && firstDepth > size.Reach)
                    first = last.Lerp(first, (size.Reach - lastDepth) / (firstDepth - lastDepth));

                ReadContact(first, collider.Radius, index * 2, binding);
                if (first != last)
                    ReadContact(last, collider.Radius, index * 2 + 1, binding);
            }
        }

        private void ReadContact(Vector3 offset, float radius, int endpoint, bool binding)
        {
            radius += size.Thickness;
            float below = -offset.Y;
            float outside = offset.Dot(_outward);
            float halfWidth = (size.Radius + Mathf.Max(0, outside)) * size.HalfWidthSlope;
            float side = Mathf.Max(0, Mathf.Abs(offset.Dot(_axis)) - halfWidth);
            if (side >= radius || below <= -radius)
                return;

            float sectionRadius = Mathf.Sqrt(radius * radius - side * side);
            float lengthSquared = below * below + outside * outside;
            float tangent = Mathf.Atan2(outside, below) + Mathf.Asin(Mathf.Min(1f, sectionRadius / Mathf.Sqrt(Mathf.Max(lengthSquared, Mathf.Epsilon))));
            float angle = Mathf.Min(MaximumMmdPanelTilt, tangent);
            if (binding)
            {
                _bindAngles[endpoint] = Mathf.Max(0, angle);
                return;
            }
            // Some authored thigh capsules already graze the waist in the fitted pose.
            // Only the additional opening from the animated leg belongs in the skirt rotation.
            angle -= _bindAngles[endpoint];
            if (angle > 0)
                _contacts[_count++] = new(angle, Mathf.Sqrt(Mathf.Max(0, lengthSquared - sectionRadius * sectionRadius)));
        }

        internal Basis Guide(MmdSkirtLink link, Basis physical)
        {
            var neutral = _rotation * link.BindRotation;
            var rotation = neutral.Slerp(physical.Orthonormalized().GetRotationQuaternion(), MmdSkirtSwingWeight);
            var fitted = neutral * link.LinkDirection;
            rotation = _previous.Bend(link, rotation, fitted, _previousInfluence);
            rotation = _next.Bend(link, rotation, fitted, _nextInfluence);

            return new Basis(Bend(link, rotation, fitted, 1f));
        }

        private Quaternion Bend(MmdSkirtLink link, Quaternion rotation, Vector3 fitted, float influence)
        {
            float opening = Opening(link.Distance) * influence;
            if (opening <= 0f)
                return rotation;

            var direction = rotation * link.LinkDirection;
            float swing = Mathf.Atan2(direction.Dot(_outward), -direction.Y);
            float bindAngle = Mathf.Atan2(fitted.Dot(_outward), -fitted.Y);
            float target = Mathf.Min(MaximumMmdPanelTilt, bindAngle + opening);

            return swing < target ? new Quaternion(_axis, target - swing) * rotation : rotation;
        }

        private float Opening(float distance)
        {
            float opening = 0;
            for (int index = 0; index < _count; index++)
            {
                var contact = _contacts[index];
                float start = contact.Distance - _drapeLength * MmdContactLeadFraction;
                float drape = 1f - Mathf.SmoothStep(start, start + _drapeLength, distance);
                opening = Mathf.Max(opening, contact.Angle * drape);
            }

            return opening;
        }
    }

    private void UpdateMmdSkirt()
    {
        foreach (var collider in _mmdLegs)
            collider.Update(collider.Body.RigidBody.Transform);
        foreach (var panel in _mmdPanels)
            panel.Update(_mmdSkirtRig!.GetBoneGlobalPose(panel.Anchor));
    }

    private void BindMmdSkirt()
    {
        _mmdLegs = [];
        _mmdPanels = [];
        var moving = _writeback.Where(static body => body.IsSkirt).ToArray();
        if (moving.Length == 0)
            return;

        var rig = moving[0].Rig.Skeleton;
        _mmdSkirtRig = rig;
        var indices = moving.Select(static body => body.Bone).ToHashSet();
        var chains = moving.GroupBy(FindAnchor).Where(static chain => chain.Key >= 0).ToArray();
        if (chains.Length < MinimumMmdPanelCount)
            return;

        var center = Vector3.Zero;
        foreach (var chain in chains)
            center += rig.GetBoneGlobalRest(chain.Key).Origin;
        center /= chains.Length;
        int left = rig.FindBone("a01_J_UplegL_010");
        int right = rig.FindBone("a01_J_UplegR_010");
        var legs = new List<MmdLegCollider>();
        foreach (var body in _bodies)
        {
            if (!_liquidAttachmentBones.ContainsKey(body.RigidBody) || !body.RigidBody.Freeze || !IsLeg(body.Bone))
                continue;

            bool thigh = body.Bone == left || body.Bone == right;
            var collider = body.RigidBody.GetChild<CollisionShape3D>(0).Shape switch
            {
                CapsuleShape3D capsule => new MmdLegCollider(body, capsule.Height * 0.5f - capsule.Radius, capsule.Radius * (thigh ? MmdThighRadiusScale : 1f)),
                SphereShape3D sphere => new MmdLegCollider(body, 0, sphere.Radius),
                _ => null
            };
            if (collider is null)
                continue;

            collider.Update(RigidTransform(rig.GetBoneGlobalRest(body.Bone), body.Definition.Local));
            legs.Add(collider);
        }

        _mmdLegs = legs.ToArray();
        var panels = new List<MmdSkirtPanel>(chains.Length);
        float halfWidthSlope = Mathf.Tan(Mathf.Pi / chains.Length);
        foreach (var chain in chains)
        {
            var bind = rig.GetBoneGlobalRest(chain.Key);
            var radial = bind.Origin - center;
            radial.Y = 0;
            var first = chain.First();
            var origin = rig.GetBoneGlobalRest(first.Bone).Origin;
            float reach = origin.DistanceTo(rig.GetBoneGlobalRest(chain.Last().Bone).Origin);
            if (radial.IsZeroApprox() || reach < MinimumBodySize)
                continue;

            var inverse = bind.Basis.Orthonormalized().GetRotationQuaternion().Inverse();
            var outward = radial.Normalized();
            var rest = new MmdSkirtRest(bind.AffineInverse() * origin, inverse * outward, outward);
            var size = new MmdPanelSize(reach, radial.Length(), halfWidthSlope, first.Definition.Radius * 2);
            var permitted = legs.FindAll(CanCollide);
            var panel = new MmdSkirtPanel(chain.Key, rest, size, permitted.ToArray());
            panel.Update(bind, binding: true);
            foreach (var body in chain)
            {
                var restBone = rig.GetBoneGlobalRest(body.Bone);
                var child = chain.FirstOrDefault(candidate => candidate.ParentBone == body.Bone);
                var segment = child is null ? restBone.Origin - rig.GetBoneGlobalRest(body.ParentBone).Origin : rig.GetBoneGlobalRest(child.Bone).Origin - restBone.Origin;
                var bindRotation = restBone.Basis.Orthonormalized().GetRotationQuaternion();
                body.MmdSkirt = new(panel, inverse * bindRotation, bindRotation.Inverse() * segment.Normalized(), origin.DistanceTo(restBone.Origin));
            }
            panels.Add(panel);

            bool CanCollide(MmdLegCollider leg)
            {
                var collider = leg.Body.Definition;
                return (first.Definition.Group & collider.CollidesWith) != 0 && (first.Definition.CollidesWith & collider.Group) != 0;
            }
        }
        _mmdPanels = panels.ToArray();
        Array.Sort(_mmdPanels, static (left, right) => left.Azimuth.CompareTo(right.Azimuth));
        for (int index = 0; index < _mmdPanels.Length; index++)
        {
            var previous = _mmdPanels[(index + _mmdPanels.Length - 1) % _mmdPanels.Length];
            var next = _mmdPanels[(index + 1) % _mmdPanels.Length];
            _mmdPanels[index].Join(previous, next);
        }
        UpdateMmdSkirt();
        foreach (var body in moving)
            if (body.MmdSkirt is not null)
                WriteBone(body);

        bool IsLeg(int bone)
        {
            for (; bone >= 0; bone = rig.GetBoneParent(bone))
                if (bone == left || bone == right)
                    return true;

            return false;
        }

        int FindAnchor(Body body)
        {
            int bone = body.ParentBone;
            while (indices.Contains(bone))
                bone = rig.GetBoneParent(bone);

            return bone;
        }
    }
}
