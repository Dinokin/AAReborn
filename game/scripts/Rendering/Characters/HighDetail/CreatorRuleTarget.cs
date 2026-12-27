using AAReborn.Characters.Appearance;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;
using OrderedCharacterMesh = AAReborn.Rendering.Characters.Shared.Materials.OrderedCharacterMesh;

namespace AAReborn.Rendering.Characters.HighDetail;

internal sealed record CreatorRuleTarget(Node3D Anchor, int Joint, int AxesJoint, Transform3D Offset)
{
    private AauSrt _appliedDelta;
    private Vector3 _bindTranslation;
    private AauSliderTransform? _unboundSkin;
    internal CreatorRuleAdjustment Adjustment { private get; set; } = null!;
    internal bool WrappedRoot { private get; init; }
    internal Vector3 Rotation => Adjustment.Baseline.Rotation;
    internal Vector3 TranslationFactors => Adjustment.Factors.Translation;
    internal bool IsValid => GodotObject.IsInstanceValid(Anchor) && Anchor.IsInsideTree();

    internal bool PreviewDelta(AauSrt delta, bool wildcardFrame = false)
    {
        if ((Adjustment.ScopedModel.Length == 0 && !wildcardFrame) || Anchor is not CharacterSkeleton skeleton || !IsValid)
            return false;

        bool frame = Adjustment.Kind == AauModelRuleKind.Frame;
        AauSliderTransform? binding = Adjustment.ModelBinding;
        AauSliderTransform? figure = Adjustment.FigureBinding;

        if (binding?.HasSlots != true && figure?.HasSlots != true)
        {
            if (frame)
                return false;

            _unboundSkin ??= BindSkin(skeleton);

            if (!_unboundSkin.HasSlots)
                return false;

            binding = _unboundSkin;
        }

        if (_appliedDelta == delta)
            return true;

        _appliedDelta = delta;

        var input = new NativeAnimation.SliderPreview(Adjustment.Baseline, Adjustment.Factors, delta, Offset.Basis)
        {
            Frame = frame ? 1 : 0
        };

        NativeAnimation.SliderResult result = NativeAnimation.PreviewSlider(input);
        binding?.Update(result.Modifier);
        figure?.Update(result.Modifier);
        _bindTranslation = result.Translation;

        return true;
    }

    private AauSliderTransform BindSkin(CharacterSkeleton skeleton)
    {
        var binding = new AauSliderTransform(Transform3D.Identity);

        foreach (MeshInstance3D mesh in CharacterModel.Meshes(skeleton.GetParent()))
        {
            if (mesh is not OrderedCharacterMesh { CreatorRuleModel: { } filename, Skin: { } skin } || !Path.GetFileNameWithoutExtension(filename.AsSpan()).SequenceEqual(Adjustment.ScopedModel) || mesh.GetNodeOrNull<CharacterSkeleton>(mesh.Skeleton) != skeleton)
                continue;

            // The last skin slot is the mesh frame fallback and has no authored XX bind.
            for (int index = 0, end = skin.GetBindCount() - 1; index < end; index++)
            {
                if (skin.GetBindBone(index) == Joint)
                    binding.AddBind(skin, index, skin.GetBindPose(index));
            }
        }

        return binding;
    }

    internal Transform3D GetPose()
    {
        if (Anchor is not CharacterSkeleton skeleton)
            return NativeAnimation.Compose(Anchor.GlobalTransform, Offset);

        Span<CharacterSkeleton.JointPose> joints = stackalloc CharacterSkeleton.JointPose[2];
        joints[0] = new CharacterSkeleton.JointPose(Joint, default);
        joints[1] = new CharacterSkeleton.JointPose(AxesJoint, default);
        skeleton.ReadGlobals(joints[..(AxesJoint == Joint ? 1 : 2)]);
        Transform3D jointPose = joints[0].Local;
        Basis axes = AxesJoint == Joint ? jointPose.Basis : joints[1].Local.Basis;
        Basis correction = WrappedRoot && Adjustment.ModelBinding is { } wrapper ? wrapper.Transform.Basis.Inverse() : Offset.Basis;

        return Anchor.GlobalTransform * new Transform3D(axes * correction, jointPose * (Offset.Origin + _bindTranslation));
    }
}