using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

public partial class CharacterPreview
{
    private const string LeftHand = "a01_J_HandL_01";
    private const string RightHand = "a01_J_HandR_01";
    private const string LeftFoot = "a01_J_FootL_02";
    private const string RightFoot = "a01_J_FootR_02";
    private const float MinimumIkDistance = .0001f;
    private PhotoIkDrag? _photoIk;
    private PhotoIkDrag? _mirrorIk;
    private Basis _worldToIkRig;

    private readonly record struct IkBones(string Upper, string Bend, string End);

    private static IkBones? PhotoIkBones(string? bone)
    {
        return bone switch
        {
            "a01_J_ArmL_01" or "a01_J_UdeL_01" or "a01_J_HijiL_01" or "a01_J_TekubiL_01" or LeftHand => new("a01_J_ArmL_01", "a01_J_UdeL_01", LeftHand),
            "a01_J_ArmR_01" or "a01_J_UdeR_01" or "a01_J_HijiR_01" or "a01_J_TekubiR_01" or RightHand => new("a01_J_ArmR_01", "a01_J_UdeR_01", RightHand),
            "a01_J_UplegL_010" or "a01_J_LegL_01" or "a01_J_HizaL_01" or LeftFoot => new("a01_J_UplegL_010", "a01_J_LegL_01", LeftFoot),
            "a01_J_UplegR_010" or "a01_J_LegR_01" or "a01_J_HizaR_01" or RightFoot => new("a01_J_UplegR_010", "a01_J_LegR_01", RightFoot),
            _ => null
        };
    }

    private static string? PhotoIkEnd(string bone)
    {
        return PhotoIkBones(bone)?.End;
    }

    internal void ResetPhotoIk()
    {
        if (PhotoIkBones(PhotoBone) is not { } chain)
            return;

        Reset(chain);
        if (PhotoIkBones(PhotoMirrorBone) is { } mirror)
            Reset(mirror);
        _editorAnimation?.RefreshPose();
        PhotoRotationChanged?.Invoke();

        void Reset(IkBones bones)
        {
            ResetBone(bones.Upper);
            ResetBone(bones.Bend);
            ResetBone(bones.End);
        }

        void ResetBone(string bone)
        {
            if (!PhotoJoints.TryGetValue(bone, out var adjustment))
                return;

            var scale = adjustment.Basis.Scale;
            if (scale.IsEqualApprox(Vector3.One) && adjustment.Origin == Vector3.Zero)
                PhotoJoints.Remove(bone);
            else
                PhotoJoints[bone] = new(Basis.FromScale(scale), adjustment.Origin);
        }
    }

    private void BeginPhotoIkDrag()
    {
        _photoIk = null;
        _mirrorIk = null;
        if (PhotoSkeleton is not { } rig || PhotoIkBones(PhotoBone) is not { } chain)
            return;

        _worldToIkRig = rig.GlobalBasis.Inverse();
        _photoIk = CapturePhotoIk(rig, chain);
        if (PhotoIkBones(PhotoMirrorBone) is { } mirror)
            _mirrorIk = CapturePhotoIk(rig, mirror);
    }

    private void MovePhotoIk(Vector3 worldDelta)
    {
        if (_photoIk is null)
            return;

        var rigDelta = _worldToIkRig * worldDelta;
        SolvePhotoIk(_photoIk, rigDelta);
        if (_mirrorIk is not null)
            SolvePhotoIk(_mirrorIk, Basis.FlipX * rigDelta);
        _editorAnimation?.RefreshPose();
        PhotoRotationChanged?.Invoke();
    }

    private readonly record struct IkJoint(string Name, Vector3 Position, Basis ToJoint, Transform3D Adjustment);
    private sealed record PhotoIkDrag(IkJoint Upper, IkJoint Bend, IkJoint End, Basis FromRig)
    {
        internal required Vector3 Pole { get; init; }
        internal required float UpperLength { get; init; }
        internal required float LowerLength { get; init; }
    }

    private PhotoIkDrag? CapturePhotoIk(Skeleton3D rig, IkBones bones)
    {
        int upperIndex = rig.FindBone(bones.Upper);
        int bendIndex = rig.FindBone(bones.Bend);
        int endIndex = rig.FindBone(bones.End);
        if (upperIndex < 0 || bendIndex < 0 || endIndex < 0)
            return null;

        var upperPose = rig.GetBoneGlobalPose(upperIndex);
        var upperAdjustment = PhotoJoints.GetValueOrDefault(bones.Upper, Transform3D.Identity);
        if (Mathf.IsZeroApprox(upperPose.Basis.Determinant()))
            return null;

        // Solve before the upper joint adjustment so a scaled character or parent keeps its own reach.
        var fromRig = upperAdjustment.Basis * upperPose.Basis.Inverse();
        var upper = new IkJoint(bones.Upper, Vector3.Zero, Basis.Identity, upperAdjustment);
        if (Capture(bones.Bend, bendIndex) is not { } bend || Capture(bones.End, endIndex) is not { } end)
            return null;

        float upperLength = bend.Position.Length();
        float lowerLength = end.Position.DistanceTo(bend.Position);
        if (upperLength < MinimumIkDistance || lowerLength < MinimumIkDistance)
            return null;

        var direction = end.Position.Normalized();
        var pole = direction.IsZeroApprox() ? bend.Position : bend.Position.Slide(direction);
        // AA2 faces +Z. A straight leg bends forward and a straight arm bends backward.
        if (pole.LengthSquared() < MinimumIkDistance * MinimumIkDistance)
            pole = fromRig * (bones.End is LeftFoot or RightFoot ? Vector3.Back : Vector3.Forward);

        return new(upper, bend, end, fromRig) { Pole = pole.Normalized(), UpperLength = upperLength, LowerLength = lowerLength };

        IkJoint? Capture(string name, int index)
        {
            var pose = rig.GetBoneGlobalPose(index);
            var jointBasis = fromRig * pose.Basis;
            if (Mathf.IsZeroApprox(jointBasis.Determinant()))
                return null;

            var adjustment = PhotoJoints.GetValueOrDefault(name, Transform3D.Identity);
            return new(name, fromRig * (pose.Origin - upperPose.Origin), adjustment.Basis * jointBasis.Inverse(), adjustment);
        }
    }

    private void SolvePhotoIk(PhotoIkDrag drag, Vector3 rigDelta)
    {
        var upperSegment = drag.Bend.Position;
        var lowerSegment = drag.End.Position - upperSegment;
        var target = drag.End.Position + drag.FromRig * rigDelta;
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
        var lowerTurn = Aim(drag.Bend, lowerSegment, upperTurn.Inverse() * (direction * reach - bendTarget));
        var undoTurn = drag.End.ToJoint * (upperTurn * lowerTurn).Inverse() * drag.End.ToJoint.Inverse();
        var handOrFoot = drag.End.Adjustment;
        PhotoJoints[drag.End.Name] = new(undoTurn.Orthonormalized() * handOrFoot.Basis, handOrFoot.Origin);

        Basis Aim(IkJoint joint, Vector3 from, Vector3 to)
        {
            var turn = new Basis(new Quaternion((joint.ToJoint * from).Normalized(), (joint.ToJoint * to).Normalized()));
            PhotoJoints[joint.Name] = new(turn * joint.Adjustment.Basis, joint.Adjustment.Origin);

            return joint.ToJoint.Inverse() * turn * joint.ToJoint;
        }
    }
}
