using System.Runtime.InteropServices;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Rendering.Characters.HighDetail;

internal sealed class PhotoLimbIk
{
    private const string LeftHand = "a01_J_HandL_01";
    private const string RightHand = "a01_J_HandR_01";
    private const string LeftFoot = "a01_J_FootL_02";
    private const string RightFoot = "a01_J_FootR_02";
    private PhotoIkDrag? _mirrorIk;
    private PhotoIkDrag? _photoIk;

    private static unsafe IkBones? Resolve(CharacterSkeleton rig, string? bone, string? opposite)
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

        int mirror = opposite is null ? -1 : rig.FindBone(opposite);
        rig.Send(CharacterSkeleton.Command.ResolveLimb, mirror, &limb);

        return limb;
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

            if (bones.Upper >= 0)
                ResetBone(rig.GetBoneName(bones.Upper), true);

            if (bones.Bend >= 0)
                ResetBone(rig.GetBoneName(bones.Bend), true);

            ResetBone(name, bones.Bend >= 0);
        }

        unsafe void ResetBone(string bone, bool rotation)
        {
            if (!joints.TryGetValue(bone, out Transform3D adjustment))
                return;

            if (rig.Send(CharacterSkeleton.Command.ResetAdjustment, fields: &adjustment, argument: rotation ? 1 : 0) == 0)
                joints.Remove(bone);
            else
                joints[bone] = adjustment;
        }
    }

    internal void Begin(CharacterSkeleton? rig, Dictionary<string, Transform3D> joints, string? boneName, string? mirrorName)
    {
        _photoIk = null;
        _mirrorIk = null;

        if (rig is null || Resolve(rig, boneName, mirrorName) is not { } chain)
            return;

        _photoIk = CapturePhotoIk(rig, chain, joints, false);

        if (Resolve(rig, mirrorName, boneName) is { } mirror)
            _mirrorIk = CapturePhotoIk(rig, mirror, joints, true);
    }

    internal void Move(Vector3 worldDelta, Dictionary<string, Transform3D> joints)
    {
        if (_photoIk is null)
            return;

        SolvePhotoIk(_photoIk, worldDelta, joints);

        if (_mirrorIk is not null)
            SolvePhotoIk(_mirrorIk, worldDelta, joints);
    }

    private static unsafe PhotoIkDrag? CapturePhotoIk(CharacterSkeleton rig, IkBones bones, Dictionary<string, Transform3D> joints, bool mirror)
    {
        int anchor = bones.Upper >= 0 ? bones.Upper : bones.Bend >= 0 ? bones.Bend : bones.End;
        string upper = rig.GetBoneName(anchor);
        string? bend = bones.Upper >= 0 ? rig.GetBoneName(bones.Bend) : null;
        string end = rig.GetBoneName(bones.End);

        var capture = new Capture
        {
            World = rig.GlobalBasis,
            Upper = anchor,
            Bend = bend is null ? -1 : bones.Bend,
            End = bones.End,
            Foot = end is LeftFoot or RightFoot ? 1 : 0,
            Mirror = mirror ? 1 : 0
        };

        capture.Chain.Upper.Adjustment = joints.GetValueOrDefault(upper, Transform3D.Identity);
        capture.Chain.End.Adjustment = joints.GetValueOrDefault(end, Transform3D.Identity);

        if (bend is not null)
            capture.Chain.Bend.Adjustment = joints.GetValueOrDefault(bend, Transform3D.Identity);

        if (rig.Send(CharacterSkeleton.Command.CaptureLimb, fields: &capture) == 0)
            return null;

        return new PhotoIkDrag(upper, bend, end)
        {
            Chain = capture.Chain
        };
    }

    private static unsafe void SolvePhotoIk(PhotoIkDrag drag, Vector3 worldDelta, Dictionary<string, Transform3D> joints)
    {
        fixed (Limb* chain = &drag.Chain)
        {
            chain->Delta = worldDelta;

            if (NativeAnimation.Joint(new CharacterSkeleton.Request(0, CharacterSkeleton.Command.SolveLimb, -1, 0, (nint)chain)) == 0)
                return;
        }

        if (drag.Chain.Segments > 0)
            joints[drag.Upper] = drag.Chain.UpperResult;

        if (drag.Bend is not null)
            joints[drag.Bend] = drag.Chain.BendResult;

        joints[drag.End] = drag.Chain.EndResult;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Capture
    {
        internal Limb Chain;
        internal Basis World;
        internal int Upper, Bend, End, Foot, Mirror;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Joint
    {
        internal Vector3 Position;
        internal Basis ToJoint;
        internal Transform3D Adjustment;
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

    private sealed record PhotoIkDrag(string Upper, string? Bend, string End)
    {
        internal Limb Chain;
    }
}