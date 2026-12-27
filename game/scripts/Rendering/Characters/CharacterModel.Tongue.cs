using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;
using Godot;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    internal static readonly CharacterFaceExpression InitialTongueState = new(0, CharacterFaceAnimation.MaximumOpenness, 0, CharacterFaceAnimation.MaximumOpenness, false);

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