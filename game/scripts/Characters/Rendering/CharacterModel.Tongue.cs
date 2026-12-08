using Godot;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;

namespace AAReborn.Characters.Rendering;

internal static partial class CharacterModel
{
    private const string MouthLiquidFrame = "A00_O_kutisiru";
    private const string TongueLiquidFrame = "A00_O_sitasiru";

    internal static void SetMouthLiquidVisible(Node3D model, bool visible)
    {
        foreach (var mesh in MouthLiquidMeshes(model))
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

    private static CharacterTongue? BuildTongue(
        Node3D model,
        string prefix,
        int faceSlot,
        Transform3D head,
        Appearance colors,
        CardModelOverrides? overrides,
        CharacterFaceExpression faceExpression,
        PreparedEncounterModels? prepared = null)
    {
        var name = TongueModelName(prefix, faceSlot);
        var tongueModel = prepared?.Tongue;
        if (tongueModel is null)
        {
            var source = ReadModelAsset(Maker, name, "jg2e01_", overrides);
            if (source is null)
                return null;

            tongueModel = ParseModelAsset(name, source, overrides);
        }

        string rootName = prefix + "_N_sita";
        var root = Attachment(tongueModel, rootName);
        string motionName = Path.ChangeExtension(name, ".xa");
        var motion = ReadModelBytes(
            Maker,
            motionName,
            "jg2e01_",
            overrides);
        var animationFrames = Frames(root);
        var animation = new CharacterAppearanceMotion.BoneAnimation(animationFrames, motion);
        var tongue = new CharacterTongue
        {
            Name = "TongueAttachment"
        };
        model.AddChild(tongue);
        var rig = new CharacterRig(tongue, "TongueRig");
        colors.RuleTargets?.Add(CreatorModelTargets.Defer(tongueModel, rig, root));
        string meshName = prefix + "_O_sita";
        var visibility = ModelVisibility(
            tongueModel,
            StockTongueVisible,
            ReplacementTongueVisible);
        AddMeshes(
            tongue,
            tongueModel,
            root,
            head,
            colors,
            visibility,
            skinRig: rig, preparedMeshes: prepared?.Meshes(tongueModel));
        var locals = Frames(root).ToDictionary(
            frame => frame.Name,
            frame => frame.Transform,
            StringComparer.Ordinal);
        tongue.Configure(
            rig.Skeleton,
            animation,
            locals,
            head);
        tongue.Select(faceExpression);

        return tongue;

        bool StockTongueVisible(string frame)
        {
            return frame == TongueLiquidFrame ? colors.KeepMouthLiquid : frame == meshName;
        }

        bool ReplacementTongueVisible(string frame)
        {
            return frame != TongueLiquidFrame || colors.KeepMouthLiquid;
        }
    }

    private static string TongueModelName(string prefix, int faceSlot)
    {
        int variant = prefix == "S00" ? faceSlot : 0;

        return FormattableString.Invariant($"{prefix}_11_{variant:D2}_00.xx");
    }
}

internal sealed partial class CharacterTongue : Node3D
{
    private const int ChannelSampleCount = 10;
    private const int NoBone = -1;
    private const float MaximumVowelDrop = .45f;
    private const float VowelDepthClearance = .1f;
    private Skeleton3D _rig = null!;
    private CharacterAppearanceMotion.BoneAnimation _animation = null!;
    private Dictionary<string, Transform3D> _locals = null!;
    private Transform3D _head;
    private CharacterFaceExpression _state;
    private TongueJoint[] _joints = [];
    private float _mouth;
    private float _width = 1;
    private int _widthBone;
    private Transform3D _widthPose;
    private Vector3 _extensionTravel;
    private Vector3 _forwardTravel;
    private Vector3 _downwardTravel;
    private float _extension;
    private Basis _motionAxes = Basis.Identity;
    private Basis _motionTranslationAxes = Basis.Identity;
    private Transform3D? _motion;

    private readonly record struct TongueJoint(string Name, bool Root);
    internal readonly record struct VowelPose(float Weight, float DropWeight, bool KeyedMouth);

    internal bool SupportsMotion => _widthBone >= 0;

    internal void Configure(
        Skeleton3D rig,
        CharacterAppearanceMotion.BoneAnimation animation,
        Dictionary<string, Transform3D> locals,
        Transform3D head)
    {
        _rig = rig;
        _animation = animation;
        _locals = locals;
        _head = head;
        int boneCount = rig.GetBoneCount();
        _joints = new TongueJoint[boneCount];
        _widthBone = NoBone;
        for (int bone = 0; bone < boneCount; bone++)
        {
            string name = rig.GetBoneName(bone);
            _joints[bone] = new(name, rig.GetBoneParent(bone) < 0);
            if (name.EndsWith("_J_sita00", StringComparison.Ordinal))
                _widthBone = bone;
        }
        if (_widthBone >= 0)
        {
            var parent = _rig.GetBoneGlobalRest(_rig.GetBoneParent(_widthBone));
            _motionAxes = parent.Basis.Orthonormalized().Transposed() * head.Basis.Orthonormalized();
            _motionTranslationAxes = parent.Basis.Inverse() * head.Basis.Orthonormalized();
            int tip = _rig.FindBone(_joints[_widthBone].Name.Replace("sita00", "sita06", StringComparison.Ordinal));
            if (tip >= 0)
            {
                var root = _rig.GetBoneGlobalRest(_widthBone);
                float length = root.Origin.DistanceTo(_rig.GetBoneGlobalRest(tip).Origin);
                var tongueAxes = parent.Basis.Inverse() * _head.Basis;
                _forwardTravel = tongueAxes.Z * length;
                _downwardTravel = -tongueAxes.Y * length;
                _extensionTravel = _forwardTravel + _downwardTravel * .30f;
            }
        }
    }

    internal void Select(CharacterFaceExpression faceExpression)
    {
        float mouth = _state.TimedMouthStart == faceExpression.TimedMouthStart ? _mouth : faceExpression.TimedMouthStart ?? 0;
        _state = faceExpression;
        Apply(mouth);
    }

    internal void Apply(float mouth, float extension = 0, Transform3D? motion = null, VowelPose vowel = default)
    {
        _motion = motion;
        _extension = extension;
        _mouth = mouth;
        float coordinate = vowel.KeyedMouth ? CharacterFaceAnimation.Coordinate(mouth) : _state.TimedMouthStart.HasValue ? mouth
            : _state.Mouth * ChannelSampleCount + CharacterFaceAnimation.Coordinate(mouth, _state.MouthOpenness, _state.MouthMinimum);
        _animation.Sample(coordinate, _locals);
        // The native resting shape already sits behind the teeth. Lower it without curling the tip toward the chin.
        var vowelOffset = _downwardTravel * (MaximumVowelDrop * vowel.DropWeight) - _forwardTravel * (VowelDepthClearance * vowel.Weight);
        for (int bone = 0; bone < _joints.Length; bone++)
        {
            var joint = _joints[bone];
            var local = _locals[joint.Name];
            if (bone == _widthBone)
            {
                local.Origin += vowelOffset;
                _widthPose = local;
            }
            if (joint.Root)
                local = _head * local;

            _rig.SetBonePose(bone, local);
        }
        SetWidth(_width);
    }

    internal void SetWidth(float width)
    {
        _width = width;
        if (_widthBone < 0)
        {
            return;
        }

        var pose = _widthPose;
        // DEVIATION: the native XA seats the tongue inside the mouth. Photo mode can extend it along the head's forward axis.
        pose.Origin += _extensionTravel * _extension;
        if (_motion is { } motion)
        {
            pose.Origin += _motionTranslationAxes * motion.Origin;
            pose.Basis = _motionAxes * motion.Basis * _motionAxes.Transposed() * pose.Basis;
        }
        var scale = new Vector3(width, 1, 1);
        pose.Basis *= Basis.FromScale(scale);
        _rig.SetBonePose(_widthBone, pose);
    }
}
