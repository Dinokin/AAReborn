using System.Runtime.InteropServices;
using AAReborn.Characters.Rendering.Shared;
using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

internal sealed class PhotoLimbIk
{
    private const string LeftHand = "a01_J_HandL_01";
    private const string RightHand = "a01_J_HandR_01";
    private const string LeftFoot = "a01_J_FootL_02";
    private const string RightFoot = "a01_J_FootR_02";
    private const float MinimumIkDistance = .0001f;
    private PhotoIkDrag? _mirrorIk;
    private PhotoIkDrag? _photoIk;
    private Basis _worldToIkRig;

    private static IkBones? Resolve(CharacterSkeleton rig, string? bone, string? opposite)
    {
        int end = bone is null ? -1 : rig.FindBone(bone);

        if (end < 0)
            return null;

        // The stock limb chains skip twist helpers between anatomical joints.
        IkBones limb = bone switch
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

        return new IkBones(bend < 0 ? -1 : ParentWithLength(bend), bend, end);

        int ParentWithLength(int index)
        {
            Vector3 position = rig.GetBoneGlobalRest(index).Origin;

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
            {
                if (parent == ancestor)
                    return true;
            }

            return false;
        }
    }

    internal static void Reset(CharacterSkeleton? rig, Dictionary<string, Transform3D> joints, string? boneName, string? mirrorName)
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
                if (joints.TryGetValue(name, out Transform3D adjustment))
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
            if (!joints.TryGetValue(bone, out Transform3D adjustment))
                return;

            Vector3 scale = adjustment.Basis.Scale;

            if (scale.IsEqualApprox(Vector3.One) && adjustment.Origin == Vector3.Zero)
                joints.Remove(bone);
            else
                joints[bone] = new Transform3D(Basis.FromScale(scale), adjustment.Origin);
        }
    }

    internal void Begin(CharacterSkeleton? rig, Dictionary<string, Transform3D> joints, string? boneName, string? mirrorName)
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

        Vector3 rigDelta = _worldToIkRig * worldDelta;
        SolvePhotoIk(_photoIk, rigDelta, joints);

        if (_mirrorIk is not null)
            SolvePhotoIk(_mirrorIk, Basis.FlipX * rigDelta, joints);
    }

    private static PhotoIkDrag? CapturePhotoIk(CharacterSkeleton rig, IkBones bones, Dictionary<string, Transform3D> joints)
    {
        int anchor = bones.Upper >= 0 ? bones.Upper : bones.Bend >= 0 ? bones.Bend : bones.End;
        string anchorName = rig.GetBoneName(anchor);
        Transform3D upperPose = rig.GetBoneGlobalPose(anchor);
        Transform3D upperAdjustment = joints.GetValueOrDefault(anchorName, Transform3D.Identity);

        if (Mathf.IsZeroApprox(upperPose.Basis.Determinant()))
            return null;

        // Solve before the upper joint adjustment so a scaled character or parent keeps its own reach.
        Basis fromRig = upperAdjustment.Basis * upperPose.Basis.Inverse();
        var upper = new IkJoint(anchorName, Vector3.Zero, Basis.Identity, upperAdjustment);

        if (bones.Bend < 0)
            return new PhotoIkDrag(upper, null, upper, fromRig);

        if (Capture(bones.End) is not { } end)
            return null;

        if (bones.Upper < 0)
            return new PhotoIkDrag(upper, null, end, fromRig);

        if (Capture(bones.Bend) is not { } bend)
            return null;

        float upperLength = bend.Position.Length();
        float lowerLength = end.Position.DistanceTo(bend.Position);

        if (upperLength < MinimumIkDistance || lowerLength < MinimumIkDistance)
            return null;

        Vector3 direction = end.Position.Normalized();
        Vector3 pole = direction.IsZeroApprox() ? bend.Position : bend.Position.Slide(direction);

        // AA2 faces +Z. A straight leg bends forward and a straight arm bends backward.
        if (pole.LengthSquared() < MinimumIkDistance * MinimumIkDistance)
            pole = fromRig * (end.Name is LeftFoot or RightFoot ? Vector3.Back : Vector3.Forward);

        return new PhotoIkDrag(upper, bend, end, fromRig) { Pole = pole.Normalized(), UpperLength = upperLength, LowerLength = lowerLength };

        IkJoint? Capture(int index)
        {
            string name = rig.GetBoneName(index);
            Transform3D pose = rig.GetBoneGlobalPose(index);
            Basis jointBasis = fromRig * pose.Basis;

            if (Mathf.IsZeroApprox(jointBasis.Determinant()))
                return null;

            Transform3D adjustment = joints.GetValueOrDefault(name, Transform3D.Identity);

            return new IkJoint(name, fromRig * (pose.Origin - upperPose.Origin), adjustment.Basis * jointBasis.Inverse(), adjustment);
        }
    }

    private static unsafe void SolvePhotoIk(PhotoIkDrag drag, Vector3 rigDelta, Dictionary<string, Transform3D> joints)
    {
        var chain = new Limb { Upper = new Joint(drag.Upper), Bend = drag.Bend is { } bend ? new Joint(bend) : default, End = new Joint(drag.End), FromRig = drag.FromRig, Pole = drag.Pole, UpperLength = drag.UpperLength, LowerLength = drag.LowerLength, Segments = drag.Upper.Name == drag.End.Name ? 0 : drag.Bend.HasValue ? 2 : 1, Delta = rigDelta };

        if (NativeAnimation.Joint(new CharacterSkeleton.Request(0, CharacterSkeleton.Command.SolveLimb, -1, 0, (nint)(&chain))) == 0)
            return;

        if (chain.Segments > 0)
            joints[drag.Upper.Name] = chain.UpperResult;

        if (drag.Bend is { } hinge)
            joints[hinge.Name] = chain.BendResult;

        joints[drag.End.Name] = chain.EndResult;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Joint(Vector3 Position, Basis ToJoint, Transform3D Adjustment)
    {
        internal Joint(IkJoint joint) : this(joint.Position, joint.ToJoint, joint.Adjustment)
        {
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Limb
    {
        public Joint Upper;
        public Joint Bend;
        public Joint End;
        public Basis FromRig;
        public Vector3 Pole;
        public float UpperLength;
        public float LowerLength;
        public int Segments;
        public Vector3 Delta;
        public Transform3D UpperResult;
        public Transform3D BendResult;
        public Transform3D EndResult;
    }

    private readonly record struct IkBones(int Upper, int Bend, int End);

    private readonly record struct IkJoint(string Name, Vector3 Position, Basis ToJoint, Transform3D Adjustment);

    private sealed record PhotoIkDrag(IkJoint Upper, IkJoint? Bend, IkJoint End, Basis FromRig)
    {
        internal Vector3 Pole { get; init; }
        internal float UpperLength { get; init; }
        internal float LowerLength { get; init; }
    }
}