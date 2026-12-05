using Godot;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Characters.Appearance;

internal sealed partial class CardModelOverrides
{
    private const int FirstHairModelPart = 20;
    private const int LastHairModelPart = 23;
    private const int FaceModelPart = 10;
    private const int MaximumBodyType = 9;
    private const char HairModelPrefix = 'S';
    private const char SkeletonModelSuffix = 'h';
    private readonly record struct ModelTransform(string Model, AauModelGroup Group, AauTransformTarget Target, bool IncludeWildcard);
    private readonly record struct SliderValue(AauModelGroup Group, SliderDefinition Definition, AauSrt Adjustment);
    private readonly record struct SliderDefinition(string Name, AauTransformTarget Target, AauSrt Axes)
    {
        internal AauSliderOperation Operation
        {
            get; init;
        }
    }
    private readonly List<SliderValue> _sliderValues = [];
    private Dictionary<ModelTransform, Dictionary<string, AauSliderTransform>>? _liveSliderTransforms;
    internal bool HasLiveSliders => _liveSliderTransforms is not null;

    internal void EnableLiveSliders()
    {
        _liveSliderTransforms = [];
    }

    internal bool UpdateLiveSliders(AauSliderValue[] records)
    {
        ApplySliderValues(records);
        bool rigChanged = false;
        foreach (var (target, transforms) in _liveSliderTransforms!)
        {
            var modifiers = GetModifiers(target);
            foreach (var (name, transform) in transforms)
                rigChanged |= transform.Update(modifiers.GetValueOrDefault(name, Transform3D.Identity));
        }

        return rigChanged;
    }

    private Dictionary<string, AauSliderTransform>? GetLiveTransforms(ModelTransform model, Dictionary<string, Transform3D> modifiers)
    {
        bool hasSliderTable = (uint)model.Group < SliderTable.Length;
        if (_liveSliderTransforms is null || !hasSliderTable && modifiers.Count == 0)
            return null;
        if (_liveSliderTransforms.TryGetValue(model, out var transforms))
            return transforms;

        transforms = new(StringComparer.Ordinal);
        if (hasSliderTable)
        {
            foreach (var definition in SliderTable[(int)model.Group])
            {
                if ((definition.Target & model.Target) != 0 && !transforms.ContainsKey(definition.Name))
                    transforms.Add(definition.Name, new(modifiers.GetValueOrDefault(definition.Name, Transform3D.Identity)) { IncludesWildcard = model.IncludeWildcard });
            }
        }
        foreach (var (name, modifier) in modifiers)
            if (!transforms.ContainsKey(name))
                transforms.Add(name, new(modifier) { IncludesWildcard = model.IncludeWildcard });

        _liveSliderTransforms.Add(model, transforms);

        return transforms;
    }

    internal static float SliderNeutral(AauSliderId id)
    {
        return SliderTable[(int)id.Group][id.Index].Operation == AauSliderOperation.Add ? 0 : 1;
    }

    internal CreatorRuleAdjustment? PreviewRule(string model, AauModelRule rule)
    {
        var target = rule.Kind == AauModelRuleKind.Frame ? AauTransformTarget.Frame : AauTransformTarget.Bone;
        var rules = target == AauTransformTarget.Frame ? _metadata.FrameTransformRules : _metadata.BoneTransformRules;
        bool overridesWildcard = false;
        if (rules.TryGetValue(new(model, rule.Frame), out var sequence))
        {
            if (rule.Model.Length == 0)
                return null;
        }
        else
        {
            overridesWildcard = rules.TryGetValue(new("", rule.Frame), out sequence) && rule.Model.Length != 0;
        }

        var baseline = AauSrt.Identity;
        if (sequence is not null)
            foreach (var adjustment in sequence)
                baseline = baseline.Adjust(adjustment, AauSliderOperation.Add);

        var factors = new AauSrt(Vector3.One, Vector3.Zero, Vector3.One);
        var group = ModelGroup(model);
        foreach (var slider in _sliderValues)
        {
            if (slider.Group != group || (slider.Definition.Target & target) == 0 || slider.Definition.Name != rule.Frame)
                continue;

            baseline = baseline.Adjust(slider.Adjustment, slider.Definition.Operation);
            if (slider.Definition.Operation != AauSliderOperation.Add)
                factors = factors.Adjust(slider.Adjustment, slider.Definition.Operation);
        }

        AauSliderTransform? DirectBinding(bool includeWildcard)
        {
            return _liveSliderTransforms!.GetValueOrDefault(new(model, group, target, includeWildcard))?.GetValueOrDefault(rule.Frame);
        }

        return new(baseline, factors, target == AauTransformTarget.Frame ? DirectBinding(true) : DirectBinding(false), target == AauTransformTarget.Bone ? DirectBinding(true) : null)
        {
            Kind = rule.Kind,
            ScopedModel = overridesWildcard ? "" : rule.Model
        };
    }

    internal void ApplySliderValues(AauSliderValue[] records)
    {
        _sliderValues.Clear();
        foreach (var record in records)
        {
            int group = (int)record.Id.Group;
            int index = record.Id.Index;
            if ((uint)group >= SliderTable.Length || (uint)index >= SliderTable[group].Length || !float.IsFinite(record.Amount))
                continue;

            var slider = SliderTable[group][index];
            var axes = slider.Axes;
            var scale = axes.Scale * record.Amount;
            var rotation = axes.Rotation * record.Amount;
            var translation = axes.Translation * record.Amount;
            var adjustment = new AauSrt(scale, rotation, translation);
            _sliderValues.Add(new(record.Id.Group, slider, adjustment));
        }
    }

    internal XxFrame ApplyTransforms(XxFrame root, string modelName)
    {
        if (_liveSliderTransforms is null && _metadata.FrameTransformRules.Count == 0 && _metadata.BoneTransformRules.Count == 0 && _sliderValues.Count == 0)
        {
            return root;
        }

        string model = Path.GetFileNameWithoutExtension(modelName);
        var group = ModelGroup(model);
        var frameTarget = new ModelTransform(model, group, AauTransformTarget.Frame, IncludeWildcard: true);
        var boneTarget = new ModelTransform(model, group, AauTransformTarget.Bone, IncludeWildcard: false);
        var frameModifiers = GetModifiers(frameTarget);
        var boneModifiers = GetModifiers(boneTarget);
        var frameSliders = GetLiveTransforms(frameTarget, frameModifiers);
        var boneSliders = GetLiveTransforms(boneTarget, boneModifiers);
        List<string>? mirrorSources = null;
        if (frameSliders is not null)
            foreach (var selector in _metadata.FrameTransformRules.Keys)
                if (selector.Model.Length == 0 || selector.Model == model)
                    (mirrorSources ??= []).Add(selector.Name);

        return frameModifiers.Count == 0 && boneModifiers.Count == 0 && frameSliders is not { Count: > 0 } && boneSliders is not { Count: > 0 } ? root : Apply(root);

        XxFrame Apply(XxFrame frame)
        {
            var children = frame.Children;
            for (int index = 0; index < children.Length; index++)
            {
                var child = Apply(children[index]);
                if (ReferenceEquals(child, children[index]))
                    continue;

                if (ReferenceEquals(children, frame.Children))
                    children = (XxFrame[])children.Clone();

                children[index] = child;
            }
            var bones = TransformBinds(frame.Bones, boneModifiers, boneSliders);
            var result = ReferenceEquals(children, frame.Children) && ReferenceEquals(bones, frame.Bones) ? frame : frame with
            {
                Children = children,
                Bones = bones
            };
            var liveSlider = frameSliders?.GetValueOrDefault(frame.Name);
            if (liveSlider is null && mirrorSources is not null)
            {
                foreach (var source in mirrorSources)
                {
                    if (CreatorModelSymmetry.AreOppositeNames(source, frame.Name))
                    {
                        // Keep the opposite adjustment above the animated track from the first drag.
                        liveSlider = new(Transform3D.Identity) { IncludesWildcard = true };
                        frameSliders!.Add(frame.Name, liveSlider);
                        break;
                    }
                }
            }
            if (liveSlider is null && !frameModifiers.ContainsKey(frame.Name))
                return result;

            // Animation tracks still bind to the original child beneath the adjustment.
            string parentName = "artf_" + frame.Name;

            var transformed = new XxFrame(
                parentName,
                frameModifiers.GetValueOrDefault(frame.Name, Transform3D.Identity),
                [],
                [],
                [result])
            {
                AauTransformParent = true
            };
            if (liveSlider is not null)
                AauSliderTransform.BindFrame(transformed, liveSlider);

            return transformed;
        }
    }

    internal XxBone[] ApplyBoneTransforms(XxBone[] bones, string modelName)
    {
        if (bones.Length == 0 || (_liveSliderTransforms is null && _metadata.BoneTransformRules.Count == 0 && _sliderValues.Count == 0))
        {
            return bones;
        }

        string model = Path.GetFileNameWithoutExtension(modelName);
        var target = new ModelTransform(model, ModelGroup(model), AauTransformTarget.Bone, IncludeWildcard: true);
        var modifiers = GetModifiers(target);

        return TransformBinds(bones, modifiers, GetLiveTransforms(target, modifiers));
    }

    private static XxBone[] TransformBinds(XxBone[] bones, Dictionary<string, Transform3D> modifiers, Dictionary<string, AauSliderTransform>? sliders)
    {
        if (bones.Length == 0 || (modifiers.Count == 0 && sliders is not { Count: > 0 }))
            return bones;

        var transformed = bones;
        for (int index = 0; index < bones.Length; index++)
        {
            var bone = bones[index];
            if (sliders?.ContainsKey(bone.Name) == true || !modifiers.TryGetValue(bone.Name, out var modifier))
                continue;

            if (ReferenceEquals(transformed, bones))
                transformed = (XxBone[])bones.Clone();

            // Godot stores the transpose of the native row-vector matrix.
            transformed[index] = bone with { Bind = bone.Bind * modifier };
        }
        if (sliders is { Count: > 0 })
        {
            if (ReferenceEquals(transformed, bones))
                transformed = (XxBone[])bones.Clone();

            AauSliderTransform.BindBones(transformed, sliders);
        }

        return transformed;
    }

    private Dictionary<string, Transform3D> GetModifiers(ModelTransform model)
    {
        var rules = model.Target == AauTransformTarget.Frame ? _metadata.FrameTransformRules : _metadata.BoneTransformRules;
        var adjustments = new Dictionary<string, AauSrt>(StringComparer.Ordinal);
        foreach (var (selector, sequence) in rules)
        {
            bool wildcard = selector.Model.Length == 0;
            if (wildcard ? !model.IncludeWildcard : selector.Model != model.Model)
                continue;

            var combined = AauSrt.Identity;
            foreach (var adjustment in sequence)
                combined = combined.Adjust(adjustment, AauSliderOperation.Add);

            if (wildcard)
                adjustments.TryAdd(selector.Name, combined);
            else
                adjustments[selector.Name] = combined;
        }
        foreach (var slider in _sliderValues)
        {
            var definition = slider.Definition;
            if (slider.Group != model.Group || (definition.Target & model.Target) == 0)
            {
                continue;
            }

            var current = adjustments.GetValueOrDefault(definition.Name, AauSrt.Identity);
            adjustments[definition.Name] = current.Adjust(slider.Adjustment, definition.Operation);
        }

        bool keepFrameInvertible = HasLiveSliders && model.Target == AauTransformTarget.Frame;

        return adjustments.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.Transform(keepFrameInvertible),
            StringComparer.Ordinal);
    }

    private static AauModelGroup ModelGroup(string model)
    {
        var parts = model.Split('_');
        if (parts.Length != 4 || parts[0].Length < 2 || !uint.TryParse(parts[1], out uint part) || !uint.TryParse(parts[2], out uint bodyType))
        {
            return AauModelGroup.Invalid;
        }

        var prefix = parts[0].AsSpan(1);
        if (prefix[0] == HairModelPrefix)
        {
            return part is >= FirstHairModelPart and <= LastHairModelPart
                ? (AauModelGroup)((int)AauModelGroup.FrontHair + (int)part - FirstHairModelPart)
                : AauModelGroup.Invalid;
        }
        if (!uint.TryParse(prefix, out uint family))
        {
            return AauModelGroup.Invalid;
        }

        var last = parts[3].AsSpan();
        int end = 0;
        while (end < last.Length && char.IsAsciiDigit(last[end]))
        {
            end++;
        }
        if (!uint.TryParse(last[..end], out uint variation))
        {
            return AauModelGroup.Invalid;
        }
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
}
