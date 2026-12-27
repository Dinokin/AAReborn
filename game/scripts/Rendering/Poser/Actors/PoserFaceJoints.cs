using System.Runtime.InteropServices;
using AAReborn.Rendering.Characters;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;
using Godot;
using static AAReborn.Rendering.Characters.Shared.Native.NativeFace;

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
}