using System.Buffers;
using System.Runtime.InteropServices;
using AAReborn.Rendering.Characters;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;
using Godot;
using static AAReborn.Rendering.Characters.Shared.Native.NativeFace;
using Joint = AAReborn.Poser.PoserFaceSample.Joint;
using Region = AAReborn.Poser.PoserFaceSample.Region;

namespace AAReborn.Rendering.Poser.Actors;

internal sealed unsafe class PoserFaceJoints
{
    private const int AdjustmentCount = (int)FaceAdjustment.HighlightRight + 1;
    private const int StockJointCount = 12;
    private readonly int _faceCount;
    private readonly List<FaceJoint> _joints = new(StockJointCount);
    private readonly int _supported;
    private FaceRigs _rigs;

    internal PoserFaceJoints(CharacterModel.MotionRig rig)
    {
        CharacterSkeleton face = rig.Face;
        CharacterTongue? tongue = rig.Tongue;
        _rigs = new FaceRigs(face.Handle, tongue?.Rig.Handle ?? 0, tongue?.ExtensionTravel ?? default, tongue?.BindJaw() ?? default);
        _rigs.Lips = rig.FaceAnimation?.LipInstance ?? 0;
        int count = face.GetBoneCount();

        for (var bone = 0; bone < count; bone++)
        {
            string name = face.GetBoneName(bone);

            if (name.StartsWith("artf_", StringComparison.Ordinal))
                continue;

            switch (CharacterFaceJoints.ExpressionKind(name))
            {
                case CharacterFaceJoints.ExpressionBoneKind.Eye:
                    bool left = name[^2] == 'L';
                    _joints.Add(new FaceJoint(bone, left ? FaceJointKind.LeftIris : FaceJointKind.RightIris));
                    _supported |= Mask(left ? FaceAdjustment.IrisLeft : FaceAdjustment.IrisRight);

                    break;
                case CharacterFaceJoints.ExpressionBoneKind.Mouth:
                    if (!name.EndsWith("_J_kuti", StringComparison.Ordinal))
                        continue;

                    _joints.Add(new FaceJoint(bone, FaceJointKind.Mouth));
                    _supported |= Mask(FaceAdjustment.MouthWidth);

                    break;
                case null when name.EndsWith("_J_mayuLrot", StringComparison.Ordinal):
                    _joints.Add(new FaceJoint(bone, FaceJointKind.LeftBrow));
                    _supported |= Mask(FaceAdjustment.BrowHeightLeft) | Mask(FaceAdjustment.BrowTiltLeft);

                    break;
                case null when name.EndsWith("_J_mayuRrot", StringComparison.Ordinal):
                    _joints.Add(new FaceJoint(bone, FaceJointKind.RightBrow));
                    _supported |= Mask(FaceAdjustment.BrowHeightRight) | Mask(FaceAdjustment.BrowTiltRight);

                    break;
                case CharacterFaceJoints.ExpressionBoneKind.Highlight:
                case null:
                    continue;
                default:
                    throw new InvalidOperationException("Unknown expression joint.");
            }
        }

        _faceCount = _joints.Count;

        if (tongue is { SupportsMotion: true })
        {
            _joints.Add(new FaceJoint(tongue.WidthBone, FaceJointKind.Tongue));

            if (_rigs.Extension != Vector3.Zero)
                _supported |= Mask(FaceAdjustment.Tongue);
        }
    }

    private static int Mask(FaceAdjustment adjustment) => 1 << (int)adjustment;

    internal bool Supports(FaceAdjustment adjustment) => (_supported & Mask(adjustment)) != 0;

    internal void Recapture()
    {
        Submit(CollectionsMarshal.AsSpan(_joints), null);
    }

    internal void Apply(ReadOnlySpan<float> amounts, bool faceChanged, bool tongueChanged)
    {
        if (amounts.Length != AdjustmentCount)
            throw new ArgumentException("Wrong face adjustment count.", nameof(amounts));

        Span<FaceJoint> joints = CollectionsMarshal.AsSpan(_joints);

        if (!faceChanged)
            joints = joints[_faceCount..];
        else if (!tongueChanged)
            joints = joints[.._faceCount];

        fixed (float* offsets = amounts)
        {
            Submit(joints, offsets);
        }
    }

    private void Submit(Span<FaceJoint> joints, float* amounts)
    {
        if (joints.IsEmpty)
            return;

        fixed (FaceJoint* first = joints)
        {
            Runtime->AdjustFaceJoints(ref _rigs, first, joints.Length, amounts);
        }
    }

    internal static Joint[] CaptureJoints(CharacterModel.MotionRig rig, bool animatedGaze)
    {
        int faceCount = rig.Face.GetBoneCount();
        int tongueCount = rig.Tongue?.Rig.GetBoneCount() ?? 0;
        CharacterSkeleton.JointPose[] joints = ArrayPool<CharacterSkeleton.JointPose>.Shared.Rent(Math.Max(faceCount, tongueCount));
        List<Joint> offsets = [];

        try
        {
            Capture(rig.Face, faceCount, false);

            if (rig.Tongue is { } tongue)
                Capture(tongue.Rig, tongueCount, true);

            return [.. offsets];
        }
        finally
        {
            ArrayPool<CharacterSkeleton.JointPose>.Shared.Return(joints);
        }

        void Capture(CharacterSkeleton skeleton, int count, bool tongue)
        {
            int changed = skeleton.CaptureOffsets(joints.AsSpan(0, count));

            foreach (ref readonly CharacterSkeleton.JointPose joint in joints.AsSpan(0, changed))
            {
                string name = skeleton.GetBoneName(joint.Index);
                Region? region = tongue ? Region.Tongue : Channel(name);

                // Scene tracking is transient. Only motion can contribute new gaze offsets to a paused pose.
                if (region.HasValue && (region != Region.Gaze || animatedGaze))
                    offsets.Add(new Joint(region.Value, name, joint.Local));
            }
        }
    }

    private static Region? Channel(string name)
    {
        if (name == CharacterAppearanceMotion.BrowBone)
            return Region.Brow;

        if (CharacterFaceJoints.GazeSide(name).HasValue)
            return Region.Gaze;

        return CharacterFaceJoints.ExpressionKind(name) switch
        {
            CharacterFaceJoints.ExpressionBoneKind.Mouth => Region.Mouth,
            CharacterFaceJoints.ExpressionBoneKind.Eye => Region.Pupil,
            CharacterFaceJoints.ExpressionBoneKind.Highlight => Region.Shimmer,
            null => null,
            _ => throw new ArgumentOutOfRangeException(nameof(name))
        };
    }

    internal static void ApplyJoints(CharacterModel.MotionRig rig, Joint[] joints, bool reset = false)
    {
        const int stackLimit = 64;
        Span<CharacterSkeleton.JointPose> poses = joints.Length <= stackLimit ? stackalloc CharacterSkeleton.JointPose[joints.Length] : new CharacterSkeleton.JointPose[joints.Length];
        var faceCount = 0;
        int tongueStart = poses.Length;

        foreach (ref readonly Joint joint in joints.AsSpan())
        {
            bool tongue = joint.Region == Region.Tongue;
            CharacterSkeleton? skeleton = tongue ? rig.Tongue?.Rig : rig.Face;

            if (skeleton?.FindBone(joint.Name) is >= 0 and var index)
                poses[tongue ? --tongueStart : faceCount++] = new CharacterSkeleton.JointPose(index, reset ? Transform3D.Identity : joint.Offset);
        }

        rig.Face.ApplyOffsets(poses[..faceCount]);
        rig.Tongue?.Rig.ApplyOffsets(poses[tongueStart..]);
    }
}