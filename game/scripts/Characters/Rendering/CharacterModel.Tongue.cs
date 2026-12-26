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

    private static IEnumerable<MeshInstance3D> MouthLiquidMeshes(Node3D model) => Meshes(model).Where(IsMouthLiquid);

    internal static bool IsMouthLiquid(MeshInstance3D mesh)
    {
        string frame = mesh is OrderedCharacterMesh ordered ? ordered.SourceFrame : mesh.Name.ToString();

        return frame is MouthLiquidFrame or TongueLiquidFrame;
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

            if (prepared is not null)
                prepared.Tongue = tongueModel;
        }

        string rootName = prefix + "_N_sita";
        XxFrame root = Attachment(tongueModel, rootName);
        string motionName = Path.ChangeExtension(name, ".xa");
        byte[]? motion = ReadModelBytes(Maker, motionName, "jg2e01_", overrides);
        IEnumerable<XxFrame> animationFrames = Frames(root);
        var animation = new CharacterAppearanceMotion.BoneAnimation(animationFrames, motion);

        var tongue = new CharacterTongue
        {
            Name = "TongueAttachment"
        };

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
        Transform3D closed = _animation.Sample(_joints[WidthBone].Track, 0);
        Transform3D opened = _animation.Sample(_joints[WidthBone].Track, open.Expression * CharacterFaceAnimation.ChannelSampleCount + open.Openness);

        return new NativeFace.JawMotion(opened.Basis.GetRotationQuaternion() * closed.Basis.GetRotationQuaternion().Inverse(), opened.Origin - closed.Origin);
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