using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Physics;
using Godot;
using JoltGarment = AAReborn.Rendering.Characters.Shared.Physics.JoltGarment;

namespace AAReborn.Characters.Appearance.Overrides;

internal sealed partial class CardModelOverrides
{
    private ModifierBatch? _liveModifiers;
    private Dictionary<ModelTransform, Dictionary<string, AauSliderTransform>>? _liveSliderTransforms;
    private List<SliderValue> _previousSliders = [];

    internal bool HasLiveSliders => _liveSliderTransforms is not null;

    internal void EnableLiveSliders()
    {
        _liveSliderTransforms = [];
    }

    internal SliderChanges UpdateLiveSliders(AauSliderValue[] records, JoltHair hair)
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

            JoltHair? bodyHair = target.Group == AauModelGroup.Skeleton ? hair : null;
            bool affectsGarment = target.Group is AauModelGroup.Skeleton or AauModelGroup.Body or AauModelGroup.Legs or AauModelGroup.Skirt;

            foreach ((string name, AauSliderTransform transform) in transforms)
            {
                if (!transform.Update(_liveModifiers.Pose(name), bodyHair))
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

    internal readonly record struct SliderChanges(bool Rig, bool Garment, bool Face, bool Hair);
}