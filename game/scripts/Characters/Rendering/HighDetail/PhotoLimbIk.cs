using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

internal sealed class PhotoLimbIk
{
    private const string LeftHand = "a01_J_HandL_01";
    private const string RightHand = "a01_J_HandR_01";
    private const string LeftFoot = "a01_J_FootL_02";
    private const string RightFoot = "a01_J_FootR_02";
    private const float MinimumIkDistance = .0001f;
    private PhotoIkDrag? _photoIk;
    private PhotoIkDrag? _mirrorIk;
    private Basis _worldToIkRig;

    private readonly record struct IkBones(int Upper, int Bend, int End);

    private static IkBones? Resolve(Skeleton3D rig, string? bone, string? opposite)
    {
        int end = bone is null ? -1 : rig.FindBone(bone);
        if (end < 0)
            return null;

        // The stock limb chains skip twist helpers between anatomical joints.
        var limb = bone switch
        {
            LeftHand => new IkBones(rig.FindBone("a01_J_ArmL_01"), rig.FindBone("a01_J_UdeL_01"), end),
            RightHand => new IkBones(rig.FindBone("a01_J_ArmR_01"), rig.FindBone("a01_J_UdeR_01"), end),
            LeftFoot => new IkBones(rig.FindBone("a01_J_UplegL_010"), rig.FindBone("a01_J_LegL_01"), end),
            RightFoot => new IkBones(rig.FindBone("a01_J_UplegR_010"), rig.FindBone("a01_J_LegR_01"), end),
            _ => new IkBones(-1, -1, end)
        };
        if (limb.Upper >= 0 && limb.Bend >= 0 && HasAncestor(end, limb.Bend) && HasAncestor(limb.Bend, limb.Upper))
            return limb;

        int mirroredEnd = opposite is null ? -1 : rig.FindBone(opposite);
        int bend = ParentWithLength(end);
        return new(bend < 0 ? -1 : ParentWithLength(bend), bend, end);

        int ParentWithLength(int index)
        {
            var position = rig.GetBoneGlobalRest(index).Origin;
            for (int parent = rig.GetBoneParent(index); parent >= 0; parent = rig.GetBoneParent(parent))
            {
                if (mirroredEnd >= 0 && (parent == mirroredEnd || HasAncestor(mirroredEnd, parent)))
                    break;
                if (position.DistanceSquaredTo(rig.GetBoneGlobalRest(parent).Origin) >= MinimumIkDistance * MinimumIkDistance)
                    return parent;
            }

            return -1;
        }

        bool HasAncestor(int index, int ancestor)
        {
            for (int parent = rig.GetBoneParent(index); parent >= 0; parent = rig.GetBoneParent(parent))
                if (parent == ancestor)
                    return true;

            return false;
        }
    }

    internal static void Reset(Skeleton3D? rig, Dictionary<string, Transform3D> joints, string? boneName, string? mirrorName)
    {
        if (rig is null)
            return;

        ResetChain(boneName, mirrorName);
        ResetChain(mirrorName, boneName);

        void ResetChain(string? name, string? opposite)
        {
            if (name is null || Resolve(rig, name, opposite) is not { } bones)
                return;
            if (bones.Bend < 0)
            {
                if (joints.TryGetValue(name, out var adjustment))
                {
                    if (adjustment.Basis.IsEqualApprox(Basis.Identity))
                        joints.Remove(name);
                    else
                        joints[name] = adjustment with { Origin = Vector3.Zero };
                }
                return;
            }
            if (bones.Upper >= 0)
                ResetBone(rig.GetBoneName(bones.Upper));
            ResetBone(rig.GetBoneName(bones.Bend));
            ResetBone(name);
        }

        void ResetBone(string bone)
        {
            if (!joints.TryGetValue(bone, out var adjustment))
                return;

            var scale = adjustment.Basis.Scale;
            if (scale.IsEqualApprox(Vector3.One) && adjustment.Origin == Vector3.Zero)
                joints.Remove(bone);
            else
                joints[bone] = new(Basis.FromScale(scale), adjustment.Origin);
        }
    }

    internal void Begin(Skeleton3D? rig, Dictionary<string, Transform3D> joints, string? boneName, string? mirrorName)
    {
        _photoIk = null;
        _mirrorIk = null;
        if (rig is null || Resolve(rig, boneName, mirrorName) is not { } chain)
            return;

        _worldToIkRig = rig.GlobalBasis.Inverse();
        _photoIk = CapturePhotoIk(rig, chain, joints);
        if (Resolve(rig, mirrorName, boneName) is { } mirror)
            _mirrorIk = CapturePhotoIk(rig, mirror, joints);
    }

    internal void Move(Vector3 worldDelta, Dictionary<string, Transform3D> joints)
    {
        if (_photoIk is null)
            return;

        var rigDelta = _worldToIkRig * worldDelta;
        SolvePhotoIk(_photoIk, rigDelta, joints);
        if (_mirrorIk is not null)
            SolvePhotoIk(_mirrorIk, Basis.FlipX * rigDelta, joints);
    }

    private readonly record struct IkJoint(string Name, Vector3 Position, Basis ToJoint, Transform3D Adjustment);
    private sealed record PhotoIkDrag(IkJoint Upper, IkJoint? Bend, IkJoint End, Basis FromRig)
    {
        internal Vector3 Pole { get; init; }
        internal float UpperLength { get; init; }
        internal float LowerLength { get; init; }
    }

    private static PhotoIkDrag? CapturePhotoIk(Skeleton3D rig, IkBones bones, Dictionary<string, Transform3D> joints)
    {
        int anchor = bones.Upper >= 0 ? bones.Upper : bones.Bend >= 0 ? bones.Bend : bones.End;
        string anchorName = rig.GetBoneName(anchor);
        var upperPose = rig.GetBoneGlobalPose(anchor);
        var upperAdjustment = joints.GetValueOrDefault(anchorName, Transform3D.Identity);
        if (Mathf.IsZeroApprox(upperPose.Basis.Determinant()))
            return null;

        // Solve before the upper joint adjustment so a scaled character or parent keeps its own reach.
        var fromRig = upperAdjustment.Basis * upperPose.Basis.Inverse();
        var upper = new IkJoint(anchorName, Vector3.Zero, Basis.Identity, upperAdjustment);
        if (bones.Bend < 0)
            return new(upper, null, upper, fromRig);
        if (Capture(bones.End) is not { } end)
            return null;
        if (bones.Upper < 0)
            return new(upper, null, end, fromRig);
        if (Capture(bones.Bend) is not { } bend)
            return null;

        float upperLength = bend.Position.Length();
        float lowerLength = end.Position.DistanceTo(bend.Position);
        if (upperLength < MinimumIkDistance || lowerLength < MinimumIkDistance)
            return null;

        var direction = end.Position.Normalized();
        var pole = direction.IsZeroApprox() ? bend.Position : bend.Position.Slide(direction);
        // AA2 faces +Z. A straight leg bends forward and a straight arm bends backward.
        if (pole.LengthSquared() < MinimumIkDistance * MinimumIkDistance)
            pole = fromRig * (end.Name is LeftFoot or RightFoot ? Vector3.Back : Vector3.Forward);

        return new(upper, bend, end, fromRig) { Pole = pole.Normalized(), UpperLength = upperLength, LowerLength = lowerLength };

        IkJoint? Capture(int index)
        {
            string name = rig.GetBoneName(index);
            var pose = rig.GetBoneGlobalPose(index);
            var jointBasis = fromRig * pose.Basis;
            if (Mathf.IsZeroApprox(jointBasis.Determinant()))
                return null;

            var adjustment = joints.GetValueOrDefault(name, Transform3D.Identity);
            return new(name, fromRig * (pose.Origin - upperPose.Origin), adjustment.Basis * jointBasis.Inverse(), adjustment);
        }
    }

    private static void SolvePhotoIk(PhotoIkDrag drag, Vector3 rigDelta, Dictionary<string, Transform3D> joints)
    {
        var offset = drag.FromRig * rigDelta;
        if (drag.Upper.Name == drag.End.Name)
        {
            joints[drag.End.Name] = drag.End.Adjustment with { Origin = drag.End.Adjustment.Origin + offset };
            return;
        }
        if (drag.Bend is not { } bend)
        {
            var goal = drag.End.Position + offset;
            if (!goal.IsZeroApprox() && !drag.End.Position.IsZeroApprox())
                KeepEndOrientation(Aim(drag.Upper, drag.End.Position, goal));
            return;
        }

        var upperSegment = bend.Position;
        var lowerSegment = drag.End.Position - upperSegment;
        var target = drag.End.Position + offset;
        float targetDistance = target.Length();
        var direction = targetDistance < MinimumIkDistance ? drag.End.Position.Normalized() : target / targetDistance;
        if (direction.IsZeroApprox())
            direction = upperSegment / drag.UpperLength;

        float reach = Mathf.Clamp(targetDistance, Mathf.Max(MinimumIkDistance, Mathf.Abs(drag.UpperLength - drag.LowerLength)), drag.UpperLength + drag.LowerLength);
        float upperSquared = drag.UpperLength * drag.UpperLength;
        float along = (reach * reach + upperSquared - drag.LowerLength * drag.LowerLength) / (2 * reach);
        float away = Mathf.Sqrt(Mathf.Max(0, upperSquared - along * along));
        var pole = drag.Pole.Slide(direction);
        if (pole.IsZeroApprox())
        {
            pole[(int)direction.Abs().MinAxisIndex()] = 1;
            pole = pole.Slide(direction);
        }
        var bendTarget = direction * along + pole.Normalized() * away;

        var upperTurn = Aim(drag.Upper, upperSegment, bendTarget);
        var lowerTurn = Aim(bend, lowerSegment, upperTurn.Inverse() * (direction * reach - bendTarget));
        KeepEndOrientation(upperTurn * lowerTurn);

        void KeepEndOrientation(Basis turn)
        {
            var undoTurn = drag.End.ToJoint * turn.Inverse() * drag.End.ToJoint.Inverse();
            joints[drag.End.Name] = drag.End.Adjustment with { Basis = undoTurn.Orthonormalized() * drag.End.Adjustment.Basis };
        }

        Basis Aim(IkJoint joint, Vector3 from, Vector3 to)
        {
            var turn = new Basis(new Quaternion((joint.ToJoint * from).Normalized(), (joint.ToJoint * to).Normalized()));
            joints[joint.Name] = new(turn * joint.Adjustment.Basis, joint.Adjustment.Origin);

            return joint.ToJoint.Inverse() * turn * joint.ToJoint;
        }
    }
}
