using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Characters.Rendering;

internal static partial class CharacterModel
{
    private const string MouthLiquidFrame = "A00_O_kutisiru";
    private const string TongueLiquidFrame = "A00_O_sitasiru";

    internal static void SetMouthLiquidVisible(Node3D model, bool visible)
    {
        foreach (MeshInstance3D mesh in MouthLiquidMeshes(model))
            mesh.Visible = visible;
    }

    internal static bool HasVisibleMouthLiquid(Node3D model)
    {
        return MouthLiquidMeshes(model).Any(mesh => mesh.Visible);
    }

    private static IEnumerable<MeshInstance3D> MouthLiquidMeshes(Node3D model)
    {
        return Meshes(model).Where(mesh => mesh.Name.ToString() is MouthLiquidFrame or TongueLiquidFrame);
    }

    private static CharacterTongue? BuildTongue(Node3D model, string prefix, int faceSlot, Transform3D head, Appearance colors, CardModelOverrides? overrides, CharacterFaceExpression faceExpression, PreparedEncounterModels? prepared = null)
    {
        string name = TongueModelName(prefix, faceSlot);
        XxModel? tongueModel = prepared?.Tongue;

        if (tongueModel is null)
        {
            AssetFile? source = ReadModelAsset(Maker, name, "jg2e01_", overrides);

            if (source is null)
                return null;

            tongueModel = ParseModelAsset(name, source, overrides);
        }

        string rootName = prefix + "_N_sita";
        XxFrame root = Attachment(tongueModel, rootName);
        string motionName = Path.ChangeExtension(name, ".xa");
        byte[]? motion = ReadModelBytes(Maker, motionName, "jg2e01_", overrides);
        IEnumerable<XxFrame> animationFrames = Frames(root);
        var animation = new CharacterAppearanceMotion.BoneAnimation(animationFrames, motion);
        var tongue = new CharacterTongue { Name = "TongueAttachment" };
        model.AddChild(tongue);
        var rig = new CharacterRig(tongue, "TongueRig");
        colors.RuleTargets?.Add(CreatorModelTargets.Defer(tongueModel, rig, root));
        string meshName = prefix + "_O_sita";
        Func<string, bool> visibility = ModelVisibility(tongueModel, StockTongueVisible, ReplacementTongueVisible);
        AddMeshes(tongue, tongueModel, root, head, colors, visibility, skinRig: rig, preparedMeshes: prepared?.Meshes(tongueModel));
        var locals = Frames(root).ToDictionary(frame => frame.Name, frame => frame.Transform, StringComparer.Ordinal);
        tongue.Configure(rig.Skeleton, animation, locals, head);
        tongue.Select(faceExpression);

        return tongue;

        bool StockTongueVisible(string frame) => frame == TongueLiquidFrame ? colors.KeepMouthLiquid : frame == meshName;

        bool ReplacementTongueVisible(string frame) => frame != TongueLiquidFrame || colors.KeepMouthLiquid;
    }

    private static string TongueModelName(string prefix, int faceSlot)
    {
        int variant = prefix == "S00" ? faceSlot : 0;

        return FormattableString.Invariant($"{prefix}_11_{variant:D2}_00.xx");
    }
}

internal sealed partial class CharacterTongue : Node3D
{
    private const int NoBone = -1;
    private CharacterAppearanceMotion.BoneAnimation _animation = null!;
    private NativeFace.Tongue _tongue = new() { Width = 1 };
    private CharacterSkeleton.JointPose[] _poses = [];
    private Transform3D _head;
    private TongueJoint[] _joints = [];
    private Dictionary<string, Transform3D> _locals = null!;
    private float _mouth;
    private CharacterSkeleton _rig = null!;
    private CharacterFaceExpression _state;
    private int _widthBone;

    internal bool SupportsMotion => _widthBone >= 0;

    internal unsafe void Configure(CharacterSkeleton rig, CharacterAppearanceMotion.BoneAnimation animation, Dictionary<string, Transform3D> locals, Transform3D head)
    {
        _rig = rig;
        _animation = animation;
        _locals = locals;
        _head = head;
        int boneCount = rig.GetBoneCount();
        _joints = new TongueJoint[boneCount];
        _poses = new CharacterSkeleton.JointPose[boneCount];
        _widthBone = NoBone;

        for (var bone = 0; bone < boneCount; bone++)
        {
            string name = rig.GetBoneName(bone);
            _joints[bone] = new TongueJoint(name, rig.GetBoneParent(bone) < 0);

            if (name.EndsWith("_J_sita00", StringComparison.Ordinal))
                _widthBone = bone;
        }

        if (_widthBone >= 0)
        {
            Transform3D parent = _rig.GetBoneGlobalRest(_rig.GetBoneParent(_widthBone));
            int tip = _rig.FindBone(_joints[_widthBone].Name.Replace("sita00", "sita06", StringComparison.Ordinal));

            Vector3* ends = stackalloc Vector3[] { default, default };

            if (tip >= 0)
            {
                ends[0] = _rig.GetBoneGlobalRest(_widthBone).Origin;
                ends[1] = _rig.GetBoneGlobalRest(tip).Origin;
            }

            NativeFace.Runtime->BindTongue(ref _tongue, parent.Basis, head.Basis, ends);
        }
    }

    internal void Select(CharacterFaceExpression faceExpression)
    {
        float mouth = _state.TimedMouthStart == faceExpression.TimedMouthStart ? _mouth : faceExpression.TimedMouthStart ?? 0;
        _state = faceExpression;
        Apply(mouth);
    }

    internal unsafe void Apply(float mouth, float extension = 0, Transform3D? motion = null, VowelPose vowel = default)
    {
        _tongue.Motion = motion.GetValueOrDefault();
        _tongue.HasMotion = motion.HasValue ? 1 : 0;
        _tongue.Extension = extension;
        _mouth = mouth;
        var pose = new NativeFace.MouthPose(mouth, _state.MouthOpenness, _state.MouthMinimum, vowel.Weight, vowel.DropWeight, _state.Mouth, _state.TimedMouthStart.HasValue ? 1 : 0, vowel.KeyedMouth ? 1 : 0);
        _animation.Sample(NativeFace.Runtime->TongueFrame(pose), _locals);

        for (var bone = 0; bone < _joints.Length; bone++)
        {
            TongueJoint joint = _joints[bone];
            Transform3D local = _locals[joint.Name];

            if (bone == _widthBone)
                NativeFace.Runtime->TonguePose(ref _tongue, ref local, &pose);
            else if (joint.Root)
                NativeFace.Runtime->TongueRoot(_head, ref local);

            _poses[bone] = new CharacterSkeleton.JointPose(bone, local);
        }

        _rig.SetBonePoses(_poses);
    }

    internal unsafe void SetWidth(float width)
    {
        _tongue.Width = width;

        if (_widthBone < 0)
            return;

        Transform3D pose = default;
        NativeFace.Runtime->TonguePose(ref _tongue, ref pose, null);
        _rig.SetBonePose(_widthBone, pose);
    }

    private readonly record struct TongueJoint(string Name, bool Root);
    internal readonly record struct VowelPose(float Weight, float DropWeight, bool KeyedMouth);
}