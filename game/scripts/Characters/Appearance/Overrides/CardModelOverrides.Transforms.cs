using System.Runtime.InteropServices;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Characters.Appearance.Overrides;

internal sealed partial class CardModelOverrides
{
    private const int FirstHairModelPart = 20;
    private const int LastHairModelPart = 23;
    private const int FaceModelPart = 10;
    private const int MaximumBodyType = 9;
    private const char HairModelPrefix = 'S';
    private const char SkeletonModelSuffix = 'h';

    internal XxFrame ApplyTransforms(XxFrame root, string modelName)
    {
        if (_liveSliderTransforms is null && _metadata.FrameTransformRules.Count == 0 && _metadata.BoneTransformRules.Count == 0 && _sliderValues.Count == 0)
            return root;

        string model = Path.GetFileNameWithoutExtension(modelName);
        AauModelGroup group = ModelGroup(model);
        var frameTarget = new ModelTransform(model, group, AauTransformTarget.Frame, true);
        var boneTarget = new ModelTransform(model, group, AauTransformTarget.Bone, false);
        Dictionary<string, Transform3D> frameModifiers = GetModifiers(frameTarget);
        Dictionary<string, Transform3D> boneModifiers = GetModifiers(boneTarget);
        Dictionary<string, AauSliderTransform>? frameSliders = GetLiveTransforms(frameTarget, frameModifiers);
        Dictionary<string, AauSliderTransform>? boneSliders = GetLiveTransforms(boneTarget, boneModifiers);
        List<string>? mirrorSources = null;

        if (frameSliders is not null)
            foreach (AauTransformSelector selector in _metadata.FrameTransformRules.Keys)
            {
                if (selector.Model.Length == 0 || selector.Model == model)
                    (mirrorSources ??= []).Add(selector.Name);
            }

        return frameModifiers.Count == 0 && boneModifiers.Count == 0 && frameSliders is not { Count: > 0 } && boneSliders is not { Count: > 0 } ? root : Apply(root);

        XxFrame Apply(XxFrame frame)
        {
            XxFrame[] children = frame.Children;

            for (var index = 0; index < children.Length; index++)
            {
                XxFrame child = Apply(children[index]);

                if (ReferenceEquals(child, children[index]))
                    continue;

                if (ReferenceEquals(children, frame.Children))
                    children = (XxFrame[])children.Clone();

                children[index] = child;
            }

            XxBone[] bones = TransformBinds(frame.Bones, boneModifiers, boneSliders);

            XxFrame result = ReferenceEquals(children, frame.Children) && ReferenceEquals(bones, frame.Bones)
                ? frame
                : frame with
                {
                    Children = children,
                    Bones = bones
                };

            AauSliderTransform? liveSlider = frameSliders?.GetValueOrDefault(frame.Name);

            if (liveSlider is null && mirrorSources is not null)
                foreach (string source in mirrorSources)
                {
                    if (ModelFrameNames.AreOppositeNames(source, frame.Name))
                    {
                        // Keep the opposite adjustment above the animated track from the first drag.
                        liveSlider = new AauSliderTransform(Transform3D.Identity)
                        {
                            IncludesWildcard = true
                        };

                        frameSliders!.Add(frame.Name, liveSlider);

                        break;
                    }
                }

            if (liveSlider is null && !frameModifiers.ContainsKey(frame.Name))
                return result;

            // Animation tracks still bind to the original child beneath the adjustment.
            string parentName = "artf_" + frame.Name;

            var transformed = new XxFrame(parentName, frameModifiers.GetValueOrDefault(frame.Name, Transform3D.Identity), [], [], [result])
            {
                AauTransformParent = true
            };

            if (liveSlider is not null)
                AauSliderTransform.BindFrame(transformed, liveSlider);

            return transformed;
        }
    }

    internal BoneModifiers ReadBoneModifiers(string modelName)
    {
        if (_liveSliderTransforms is null && _metadata.BoneTransformRules.Count == 0 && _sliderValues.Count == 0)
            return default;

        string model = Path.GetFileNameWithoutExtension(modelName);
        var target = new ModelTransform(model, ModelGroup(model), AauTransformTarget.Bone, true);
        Dictionary<string, Transform3D> modifiers = GetModifiers(target);

        return new BoneModifiers(modifiers, GetLiveTransforms(target, modifiers));
    }

    private static XxBone[] TransformBinds(XxBone[] bones, Dictionary<string, Transform3D> modifiers, Dictionary<string, AauSliderTransform>? sliders)
    {
        if (bones.Length == 0 || (modifiers.Count == 0 && sliders is not { Count: > 0 }))
            return bones;

        XxBone[] transformed = bones;
        var hasBindings = false;

        for (var index = 0; index < bones.Length; index++)
        {
            XxBone bone = bones[index];

            if (sliders?.ContainsKey(bone.Name) == true)
            {
                hasBindings = true;

                continue;
            }

            if (!modifiers.TryGetValue(bone.Name, out Transform3D modifier))
                continue;

            if (ReferenceEquals(transformed, bones))
                transformed = (XxBone[])bones.Clone();

            // Godot stores the transpose of the native row-vector matrix.
            transformed[index] = bone with
            {
                Bind = bone.Bind * modifier
            };
        }

        if (hasBindings)
        {
            if (ReferenceEquals(transformed, bones))
                transformed = (XxBone[])bones.Clone();

            AauSliderTransform.BindBones(transformed, sliders!);
        }

        return transformed;
    }

    private Dictionary<string, Transform3D> GetModifiers(ModelTransform model)
    {
        if (_sliderValues.Count == 0 && _metadata.FrameTransformRules.Count == 0 && _metadata.BoneTransformRules.Count == 0)
            return new Dictionary<string, Transform3D>(StringComparer.Ordinal);

        var batch = new ModifierBatch();
        EvaluateModifiers(model, batch);
        var modifiers = new Dictionary<string, Transform3D>(batch.Indices.Count, StringComparer.Ordinal);

        foreach ((string name, int index) in batch.Indices)
            modifiers.Add(name, batch.Targets[index].Pose);

        return modifiers;
    }

    private void EvaluateModifiers(ModelTransform model, ModifierBatch batch)
    {
        batch.Indices.Clear();
        batch.Changes.Clear();
        batch.Targets.Clear();
        IReadOnlyDictionary<AauTransformSelector, List<AauSrt>> rules = model.Target == AauTransformTarget.Frame ? _metadata.FrameTransformRules : _metadata.BoneTransformRules;

        foreach ((AauTransformSelector selector, List<AauSrt> sequence) in rules)
        {
            if (selector.Model.Length == 0)
            {
                if (!model.IncludeWildcard || (model.Model.Length != 0 && rules.ContainsKey(new AauTransformSelector(model.Model, selector.Name))))
                    continue;
            }
            else if (selector.Model != model.Model)
            {
                continue;
            }

            int index = batch.Index(selector.Name);

            foreach (AauSrt adjustment in sequence)
                batch.Changes.Add(new NativeAnimation.SliderChange(adjustment, index, AauSliderOperation.Add));
        }

        foreach (SliderValue slider in _sliderValues)
        {
            SliderDefinition definition = slider.Definition;

            if (slider.Group == model.Group && (definition.Target & model.Target) != 0)
                batch.Changes.Add(new NativeAnimation.SliderChange(slider.Adjustment, batch.Index(definition.Name), definition.Operation));
        }

        if (batch.Targets.Count != 0)
            NativeAnimation.SliderModifiers(CollectionsMarshal.AsSpan(batch.Changes), CollectionsMarshal.AsSpan(batch.Targets), HasLiveSliders && model.Target == AauTransformTarget.Frame);
    }

    private static AauModelGroup ModelGroup(string model)
    {
        string[] parts = model.Split('_');

        if (parts.Length != 4 || parts[0].Length < 2 || !uint.TryParse(parts[1], out uint part) || !uint.TryParse(parts[2], out uint bodyType))
            return AauModelGroup.Invalid;

        ReadOnlySpan<char> prefix = parts[0].AsSpan(1);

        if (prefix[0] == HairModelPrefix)
            return part is >= FirstHairModelPart and <= LastHairModelPart ? (AauModelGroup)((int)AauModelGroup.FrontHair + (int)part - FirstHairModelPart) : AauModelGroup.Invalid;

        if (!uint.TryParse(prefix, out uint family))
            return AauModelGroup.Invalid;

        ReadOnlySpan<char> last = parts[3].AsSpan();
        var end = 0;

        while (end < last.Length && char.IsAsciiDigit(last[end]))
            end++;

        if (!uint.TryParse(last[..end], out uint variation))
            return AauModelGroup.Invalid;

        char suffix = end == last.Length ? '\0' : last[end];

        return family switch
        {
            0 when part == FaceModelPart && variation == 0 => AauModelGroup.Face,
            0 when part == 0 && variation == 0 && suffix == SkeletonModelSuffix => AauModelGroup.Skeleton,
            0 when (part == 0 || variation != 0) && bodyType <= MaximumBodyType && suffix == '\0' => AauModelGroup.Body,
            1 => AauModelGroup.Legs,
            2 when bodyType == 0 => AauModelGroup.Skirt,
            _ => AauModelGroup.Invalid
        };
    }

    internal readonly record struct BoneModifiers(Dictionary<string, Transform3D>? Modifiers, Dictionary<string, AauSliderTransform>? Sliders)
    {
        internal XxBone[] Apply(XxBone[] bones) => Modifiers is null ? bones : TransformBinds(bones, Modifiers, Sliders);
    }

    private sealed class ModifierBatch
    {
        internal readonly List<NativeAnimation.SliderChange> Changes = [];
        internal readonly Dictionary<string, int> Indices = new(StringComparer.Ordinal);
        internal readonly List<NativeAnimation.SliderTarget> Targets = [];

        internal int Index(string name)
        {
            ref int index = ref CollectionsMarshal.GetValueRefOrAddDefault(Indices, name, out bool exists);

            if (!exists)
            {
                index = Targets.Count;
                Targets.Add(new NativeAnimation.SliderTarget(AauSrt.Identity));
            }

            return index;
        }

        internal Transform3D Pose(string name) => Indices.TryGetValue(name, out int index) ? Targets[index].Pose : Transform3D.Identity;
    }

    private readonly record struct ModelTransform(string Model, AauModelGroup Group, AauTransformTarget Target, bool IncludeWildcard);
}