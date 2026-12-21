using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

internal sealed class CreatorModelTargets
{
    private readonly BakedPose? _baked;
    private readonly Lazy<Catalog> _catalog;

    private readonly CharacterRig? _rig;
    private readonly Basis _rootCorrection;

    private CreatorModelTargets(string filename, XxFrame root, XxMaterial[] table, ModelPose pose)
    {
        Model = Path.GetFileNameWithoutExtension(filename);
        _rig = pose.Rig;
        _baked = pose.Baked;
        _rootCorrection = pose.Root.AauTransformParent ? pose.Root.Transform.Basis.Inverse() : Basis.Identity;
        _catalog = new Lazy<Catalog>(() => Read(root, table, pose.Root), LazyThreadSafetyMode.None);
    }

    internal string Model { get; }
    internal string[] Frames => _catalog.Value.Frames;
    internal string[] Bones => _catalog.Value.Bones;
    internal IReadOnlyDictionary<string, string[]> MaterialsByFrame => _catalog.Value.MaterialsByFrame;

    internal static CreatorModelTargets Defer(XxModel model, CharacterRig? rig, XxFrame? renderedRoot = null, BakedPose? baked = null) => new(model.Name, model.Root, model.Materials, new ModelPose(rig, baked, renderedRoot ?? model.Root));

    internal CreatorRuleTarget? Resolve(AauModelRule rule)
    {
        string name = rule.Frame;
        int joint = _rig?.Find(name) ?? -1;

        if (_rig is not null && joint < 0)
            return null;

        if (rule.Kind == AauModelRuleKind.Bone)
        {
            if (!_catalog.Value.BoneSpaces.TryGetValue(name, out BoneSpace bone) || (rule.Model.Length == 0 && bone.Adjustment?.IncludesWildcard != true))
                return null;

            var offset = new Transform3D(bone.BindAxes, bone.BindAxes * (bone.Adjustment?.Transform.Origin ?? Vector3.Zero));

            if (_rig is not null)
                return new CreatorRuleTarget(_rig.Skeleton, joint, joint, offset);

            if (_baked is not null && _baked.Frames.TryGetValue(name, out Transform3D bakedBone))
                return new CreatorRuleTarget(_baked.Attachment, -1, -1, NativeAnimation.Compose(bakedBone, offset));

            return null;
        }

        if (rule.Kind != AauModelRuleKind.Frame || !_catalog.Value.FrameSpaces.TryGetValue(name, out FrameSpace frame))
            return null;

        if (_rig is not null)
        {
            CharacterSkeleton skeleton = _rig.Skeleton;
            int adjusted = joint;

            if (frame.Wrapped)
            {
                adjusted = skeleton.GetBoneParent(joint);

                if (adjusted < 0 || adjusted != _rig.Find("artf_" + name))
                    return null;
            }

            int parent = skeleton.GetBoneParent(adjusted);

            if (frame.Parent is not null && parent != _rig.Find(frame.Parent))
                return null;

            return parent < 0
                ? new CreatorRuleTarget(skeleton, joint, adjusted, new Transform3D(_rootCorrection, Vector3.Zero))
                {
                    WrappedRoot = frame.Wrapped
                }
                : new CreatorRuleTarget(skeleton, joint, parent, Transform3D.Identity);
        }

        if (_baked is null || !_baked.Frames.TryGetValue(name, out Transform3D posed))
            return null;

        Basis axes = frame.Parent is not null ? _baked.Frames[frame.Parent].Basis : _baked.Frames[frame.Wrapped ? "artf_" + name : name].Basis * _rootCorrection;

        return new CreatorRuleTarget(_baked.Attachment, -1, -1, new Transform3D(axes, posed.Origin));
    }

    private static Catalog Read(XxFrame root, XxMaterial[] table, XxFrame renderedRoot)
    {
        var frames = new HashSet<string>(StringComparer.Ordinal);
        var bones = new HashSet<string>(StringComparer.Ordinal);
        var materials = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var frameSpaces = new Dictionary<string, FrameSpace>(StringComparer.Ordinal);
        var boneSpaces = new Dictionary<string, BoneSpace>(StringComparer.Ordinal);
        Visit(root, null, false, false);

        var materialsByFrame = materials.ToDictionary(static pair => pair.Key, static pair => pair.Value.ToArray(), StringComparer.Ordinal);

        return new Catalog([.. frames], [.. bones], materialsByFrame)
        {
            FrameSpaces = frameSpaces,
            BoneSpaces = boneSpaces
        };

        void Visit(XxFrame frame, string? parent, bool wrapped, bool rendered)
        {
            rendered |= ReferenceEquals(frame, renderedRoot);

            if (!frame.AauTransformParent)
            {
                frames.Add(frame.Name);

                if (rendered)
                    frameSpaces.TryAdd(frame.Name, new FrameSpace(parent, wrapped));
            }

            Dictionary<string, AauSliderTransform>? sliders = rendered && frame.Bones.Length != 0 ? AauSliderTransform.ForBones(frame.Bones) : null;

            foreach (XxBone bone in frame.Bones)
            {
                bones.Add(bone.Name);

                if (rendered)
                {
                    AauSliderTransform? adjustment = sliders?.GetValueOrDefault(bone.Name);
                    var space = new BoneSpace(bone.Bind.Basis, adjustment);

                    if (adjustment?.IncludesWildcard == true)
                        boneSpaces[bone.Name] = space;
                    else
                        boneSpaces.TryAdd(bone.Name, space);
                }
            }

            foreach (XxSurface surface in frame.Surfaces)
            {
                if (surface.MaterialIndex < 0)
                    continue;

                if (!materials.TryGetValue(frame.Name, out HashSet<string>? names))
                {
                    names = new HashSet<string>(StringComparer.Ordinal);
                    materials.Add(frame.Name, names);
                }

                names.Add(table[surface.MaterialIndex].Name);
            }

            foreach (XxFrame child in frame.Children)
                Visit(child, !rendered || frame.AauTransformParent ? parent : frame.Name, frame.AauTransformParent, rendered);
        }
    }

    internal sealed record BakedPose(Node3D Attachment, IReadOnlyDictionary<string, Transform3D> Frames);
    private readonly record struct FrameSpace(string? Parent, bool Wrapped);
    private readonly record struct BoneSpace(Basis BindAxes, AauSliderTransform? Adjustment);
    private readonly record struct ModelPose(CharacterRig? Rig, BakedPose? Baked, XxFrame Root);

    private sealed record Catalog(string[] Frames, string[] Bones, IReadOnlyDictionary<string, string[]> MaterialsByFrame)
    {
        internal required Dictionary<string, FrameSpace> FrameSpaces { get; init; }
        internal required Dictionary<string, BoneSpace> BoneSpaces { get; init; }
    }
}

internal sealed record CreatorRuleAdjustment(AauSrt Baseline, AauSrt Factors, AauSliderTransform? ModelBinding, AauSliderTransform? FigureBinding)
{
    internal required AauModelRuleKind Kind { get; init; }
    internal required string ScopedModel { get; init; }
}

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