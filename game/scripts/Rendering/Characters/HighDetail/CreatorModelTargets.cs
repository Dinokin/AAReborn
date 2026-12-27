using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Rendering.Characters.HighDetail;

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