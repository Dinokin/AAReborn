using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Rendering.Characters;

internal sealed partial class CharacterTongue : Node3D
{
    private const int NoBone = -1;
    private CharacterAppearanceMotion.BoneAnimation _animation = null!;
    private Transform3D _head;
    private NativeFace.TongueJoint[] _joints = [];

    private NativeFace.Tongue _tongue = new()
    {
        Width = 1
    };

    internal CharacterSkeleton Rig { get; private set; } = null!;

    internal int WidthBone { get; private set; }

    internal Vector3 ExtensionTravel => _tongue.ExtensionTravel;
    internal bool SupportsMotion => WidthBone >= 0;

    internal NativeFace.JawMotion BindJaw()
    {
        if (!SupportsMotion || _joints[WidthBone].Track < 0)
            return new NativeFace.JawMotion(Quaternion.Identity, Vector3.Zero);

        // Match the slider's XA vowel while retaining the current tongue curl and extension.
        CharacterFaceAnimation.Shape open = CharacterFaceAnimation.OpenVowel;

        return _animation.BindJaw(_joints[WidthBone].Track, open.Expression * CharacterFaceAnimation.ChannelSampleCount + open.Openness);
    }

    internal unsafe void Configure(CharacterSkeleton rig, CharacterAppearanceMotion.BoneAnimation animation, Dictionary<string, Transform3D> locals, Transform3D head)
    {
        Rig = rig;
        _animation = animation;
        _head = head;
        int boneCount = rig.GetBoneCount();
        _joints = new NativeFace.TongueJoint[boneCount];
        WidthBone = NoBone;

        for (var bone = 0; bone < boneCount; bone++)
        {
            string name = rig.GetBoneName(bone);
            _joints[bone] = new NativeFace.TongueJoint(animation.Index(name), 0, locals[name]);

            if (name.EndsWith("_J_sita00", StringComparison.Ordinal))
                WidthBone = bone;
        }

        int tip = WidthBone < 0 ? NoBone : rig.FindBone(rig.GetBoneName(WidthBone).Replace("sita00", "sita06", StringComparison.Ordinal));

        fixed (NativeFace.TongueJoint* joints = _joints)
        {
            var binding = new NativeFace.TongueBinding(rig.Handle, (nint)joints, WidthBone, tip);
            NativeFace.Runtime->BindTongue(ref _tongue, binding, head.Basis);
        }
    }

    internal void ResetExpression()
    {
        _tongue.Width = 1;
        _tongue.Mouth = default;
        Select(CharacterModel.InitialTongueState);
    }

    internal unsafe void Select(CharacterFaceExpression faceExpression)
    {
        var expression = new NativeFace.MouthExpression(faceExpression.MouthOpenness, faceExpression.MouthMinimum, faceExpression.TimedMouthStart.GetValueOrDefault(), faceExpression.Mouth, faceExpression.TimedMouthStart.HasValue ? 1 : 0);
        Sample(default, &expression, default);
    }

    internal unsafe void ApplyPhoto(float mouth, float tongue, float? sample)
    {
        var pose = new TonguePose(tongue, null, sample.HasValue ? NativeFace.TongueMode.Authored : NativeFace.TongueMode.Photo, sample.GetValueOrDefault());
        Sample(new NativeFace.MouthInput(mouth, 0, 0, 0), null, pose);
    }

    internal unsafe void Apply(float mouth, float extension = 0, Transform3D? motion = null, VowelPose vowel = default)
    {
        Sample(new NativeFace.MouthInput(mouth, vowel.Weight, vowel.DropWeight, vowel.KeyedMouth ? 1 : 0), null, new TonguePose(extension, motion));
    }

    private unsafe void Sample(NativeFace.MouthInput input, NativeFace.MouthExpression* selection, in TonguePose pose)
    {
        _tongue.Motion = pose.Motion.GetValueOrDefault();
        _tongue.HasMotion = pose.Motion.HasValue ? 1 : 0;
        _tongue.Extension = pose.Extension;

        fixed (NativeFace.TongueJoint* joints = _joints)
        {
            var batch = new NativeFace.TongueBatch(Rig.Handle, (nint)joints, _joints.Length, WidthBone)
            {
                Head = _head,
                Mode = pose.Mode,
                Sample = pose.Sample
            };

            _animation.ApplyTongue(ref _tongue, input, selection, batch);
        }
    }

    internal void SetWidth(float width)
    {
        _tongue.Width = width;
    }

    private readonly record struct TonguePose(float Extension, Transform3D? Motion, NativeFace.TongueMode Mode = NativeFace.TongueMode.Playback, float Sample = 0);

    internal readonly record struct VowelPose(float Weight, float DropWeight, bool KeyedMouth);
}