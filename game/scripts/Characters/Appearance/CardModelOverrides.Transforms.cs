using System.Runtime.InteropServices;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Characters.Appearance;

internal sealed partial class CardModelOverrides
{
    private const int FirstHairModelPart = 20;
    private const int LastHairModelPart = 23;
    private const int FaceModelPart = 10;
    private const int MaximumBodyType = 9;
    private const char HairModelPrefix = 'S';
    private const char SkeletonModelSuffix = 'h';
    private ModifierBatch? _liveModifiers;
    private Dictionary<ModelTransform, Dictionary<string, AauSliderTransform>>? _liveSliderTransforms;
    private List<SliderValue> _previousSliders = [];
    private List<SliderValue> _sliderValues = [];
    internal bool HasLiveSliders => _liveSliderTransforms is not null;

    internal void EnableLiveSliders()
    {
        _liveSliderTransforms = [];
    }

    internal readonly record struct SliderChanges(bool Rig, bool Garment, bool Face, bool Hair);

    internal SliderChanges UpdateLiveSliders(AauSliderValue[] records, HashSet<int> changedBodyFrames)
    {
        (_sliderValues, _previousSliders) = (_previousSliders, _sliderValues);
        ApplySliderValues(records);
        var changedGroups = 0;

        int count = Math.Max(_previousSliders.Count, _sliderValues.Count);

        for (var index = 0; index < count; index++)
        {
            if (index < _previousSliders.Count && index < _sliderValues.Count && _previousSliders[index] == _sliderValues[index])
                continue;

            if (index < _previousSliders.Count)
                changedGroups |= 1 << (int)_previousSliders[index].Group;

            if (index < _sliderValues.Count)
                changedGroups |= 1 << (int)_sliderValues[index].Group;
        }

        if (changedGroups == 0)
            return default;

        var rigChanged = false;
        var garmentChanged = false;
        var faceChanged = false;
        var hairChanged = false;

        foreach ((ModelTransform target, Dictionary<string, AauSliderTransform> transforms) in _liveSliderTransforms!)
        {
            if (transforms.Count == 0 || (changedGroups & (1 << (int)target.Group)) == 0)
                continue;

            _liveModifiers ??= new ModifierBatch();
            EvaluateModifiers(target, _liveModifiers);

            HashSet<int>? bodyFrames = target.Group == AauModelGroup.Skeleton ? changedBodyFrames : null;
            bool affectsGarment = target.Group is AauModelGroup.Skeleton or AauModelGroup.Body or AauModelGroup.Legs or AauModelGroup.Skirt;

            foreach ((string name, AauSliderTransform transform) in transforms)
            {
                if (!transform.Update(_liveModifiers.Pose(name), bodyFrames))
                    continue;

                rigChanged |= target.Target == AauTransformTarget.Frame;
                faceChanged |= target.Group == AauModelGroup.Face;
                hairChanged |= target.Group is >= AauModelGroup.FrontHair and <= AauModelGroup.ExtraHair;

                if (!garmentChanged && affectsGarment)
                    garmentChanged = JoltGarment.AffectsFit(name);
            }
        }

        return new SliderChanges(rigChanged, garmentChanged, faceChanged, hairChanged);
    }

    private Dictionary<string, AauSliderTransform>? GetLiveTransforms(ModelTransform model, Dictionary<string, Transform3D> modifiers)
    {
        bool hasSliderTable = (uint)model.Group < SliderTable.Length;

        if (_liveSliderTransforms is null || (!hasSliderTable && modifiers.Count == 0))
            return null;

        if (_liveSliderTransforms.TryGetValue(model, out Dictionary<string, AauSliderTransform>? transforms))
            return transforms;

        transforms = new Dictionary<string, AauSliderTransform>(StringComparer.Ordinal);

        if (hasSliderTable)
            foreach (SliderDefinition definition in SliderTable[(int)model.Group])
            {
                if ((definition.Target & model.Target) != 0 && !transforms.ContainsKey(definition.Name))
                    transforms.Add(definition.Name, new AauSliderTransform(modifiers.GetValueOrDefault(definition.Name, Transform3D.Identity))
                    {
                        IncludesWildcard = model.IncludeWildcard
                    });
            }

        foreach ((string name, Transform3D modifier) in modifiers)
        {
            if (!transforms.ContainsKey(name))
                transforms.Add(name, new AauSliderTransform(modifier)
                {
                    IncludesWildcard = model.IncludeWildcard
                });
        }

        _liveSliderTransforms.Add(model, transforms);

        return transforms;
    }

    internal static float SliderNeutral(AauSliderId id) => SliderTable[(int)id.Group][id.Index].Operation == AauSliderOperation.Add ? 0 : 1;

    internal CreatorRuleAdjustment? PreviewRule(string model, AauModelRule rule)
    {
        AauTransformTarget target = rule.Kind == AauModelRuleKind.Frame ? AauTransformTarget.Frame : AauTransformTarget.Bone;
        IReadOnlyDictionary<AauTransformSelector, List<AauSrt>> rules = target == AauTransformTarget.Frame ? _metadata.FrameTransformRules : _metadata.BoneTransformRules;
        var overridesWildcard = false;

        if (rules.TryGetValue(new AauTransformSelector(model, rule.Frame), out List<AauSrt>? sequence))
        {
            if (rule.Model.Length == 0)
                return null;
        }
        else
        {
            overridesWildcard = rules.TryGetValue(new AauTransformSelector("", rule.Frame), out sequence) && rule.Model.Length != 0;
        }

        AauSrt baseline = AauSrt.Identity;

        if (sequence is not null)
            foreach (AauSrt adjustment in sequence)
                baseline = baseline.Adjust(adjustment, AauSliderOperation.Add);

        var factors = new AauSrt(Vector3.One, Vector3.Zero, Vector3.One);
        AauModelGroup group = ModelGroup(model);

        foreach (SliderValue slider in _sliderValues)
        {
            if (slider.Group != group || (slider.Definition.Target & target) == 0 || slider.Definition.Name != rule.Frame)
                continue;

            baseline = baseline.Adjust(slider.Adjustment, slider.Definition.Operation);

            if (slider.Definition.Operation != AauSliderOperation.Add)
                factors = factors.Adjust(slider.Adjustment, slider.Definition.Operation);
        }

        AauSliderTransform? DirectBinding(bool includeWildcard) => _liveSliderTransforms!.GetValueOrDefault(new ModelTransform(model, group, target, includeWildcard))?.GetValueOrDefault(rule.Frame);

        return new CreatorRuleAdjustment(baseline, factors, target == AauTransformTarget.Frame ? DirectBinding(true) : DirectBinding(false), target == AauTransformTarget.Bone ? DirectBinding(true) : null)
        {
            Kind = rule.Kind,
            ScopedModel = overridesWildcard ? "" : rule.Model
        };
    }

    internal void ApplySliderValues(AauSliderValue[] records)
    {
        _sliderValues.Clear();

        foreach (AauSliderValue record in records)
        {
            var group = (int)record.Id.Group;
            int index = record.Id.Index;

            if ((uint)group >= SliderTable.Length || (uint)index >= SliderTable[group].Length || !float.IsFinite(record.Amount))
                continue;

            SliderDefinition slider = SliderTable[group][index];
            AauSrt axes = slider.Axes;
            Vector3 scale = axes.Scale * record.Amount;
            Vector3 rotation = axes.Rotation * record.Amount;
            Vector3 translation = axes.Translation * record.Amount;
            var adjustment = new AauSrt(scale, rotation, translation);
            _sliderValues.Add(new SliderValue(record.Id.Group, slider, adjustment));
        }
    }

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
                    if (CreatorModelSymmetry.AreOppositeNames(source, frame.Name))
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
    private readonly record struct SliderValue(AauModelGroup Group, SliderDefinition Definition, AauSrt Adjustment);

    private readonly record struct SliderDefinition(string Name, AauTransformTarget Target, AauSrt Axes)
    {
        internal AauSliderOperation Operation { get; init; }
    }
}