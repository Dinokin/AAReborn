using Godot;

internal sealed partial class CardModelOverrides
{
    private const int LegacyTransformMatrixBytes = 16 * sizeof(float);
    private const int FirstHairModelPart = 20;
    private const int LastHairModelPart = 23;
    private const int FaceModelPart = 10;
    private const int MaximumBodyType = 9;
    private const char HairModelPrefix = 'S';
    private const char SkeletonModelSuffix = 'h';
    private const float MinimumLiveFrameScale = 0.0001f;

    [Flags]
    private enum TransformTarget
    {
        Frame = 1,
        Bone = 2
    }

    private enum SliderOperation
    {
        Add,
        Multiply,
        Divide
    }

    private readonly record struct TransformSelector(string Model, string Name);
    private readonly record struct ModelTransform(string Model, AauModelGroup Group, TransformTarget Target, bool IncludeWildcard);
    private readonly record struct SliderValue(AauModelGroup Group, SliderDefinition Definition, AauSrt Adjustment);
    private readonly record struct SliderDefinition(string Name, TransformTarget Target, AauSrt Axes)
    {
        internal SliderOperation Operation
        {
            get; init;
        }
    }

    private readonly record struct AauSrt(Vector3 Scale, Vector3 Rotation, Vector3 Translation)
    {
        internal static readonly AauSrt Identity = new(Vector3.One, Vector3.Zero, Vector3.Zero);

        internal AauSrt Adjust(AauSrt other, SliderOperation operation)
        {
            var rotation = Rotation + other.Rotation;

            return operation switch
            {
                SliderOperation.Add => new(Scale + other.Scale, rotation, Translation + other.Translation),
                SliderOperation.Multiply => new(Scale * UnitWhenZero(other.Scale), rotation, Translation * UnitWhenZero(other.Translation)),
                SliderOperation.Divide => new(Scale / UnitWhenZero(other.Scale), rotation, Translation / UnitWhenZero(other.Translation)),
                _ => throw new ArgumentOutOfRangeException(nameof(operation))
            };
        }

        internal Transform3D Transform(bool keepFrameInvertible)
        {
            var rotation = Basis.FromEuler(Rotation, EulerOrder.Yxz);
            var axes = Scale;
            if (keepFrameInvertible)
            {
                // DEVIATION: original allows zero frame scale; now the Creator uses a tiny nonzero axis for preview only. Reason: Godot needs an invertible rig for animation and physics.
                axes = new(
                    axes.X == 0 ? MinimumLiveFrameScale : axes.X,
                    axes.Y == 0 ? MinimumLiveFrameScale : axes.Y,
                    axes.Z == 0 ? MinimumLiveFrameScale : axes.Z);
            }

            return new Transform3D(rotation * Basis.FromScale(axes), Translation);
        }

        private static Vector3 UnitWhenZero(Vector3 vector)
        {
            float x = vector.X == 0 ? 1 : vector.X;
            float y = vector.Y == 0 ? 1 : vector.Y;
            float z = vector.Z == 0 ? 1 : vector.Z;

            return new Vector3(x, y, z);
        }
    }

    private readonly Dictionary<TransformSelector, AauSrt> _frameTransformRules = [];
    private readonly Dictionary<TransformSelector, AauSrt> _boneTransformRules = [];
    private readonly List<SliderValue> _sliderValues = [];
    private Dictionary<ModelTransform, Dictionary<string, AauSliderTransform>>? _liveSliderTransforms;
    internal bool HasLiveSliders => _liveSliderTransforms is not null;

    internal void EnableLiveSliders()
    {
        _liveSliderTransforms = [];
    }

    internal void UpdateLiveSliders(AauSliderValue[] records)
    {
        ApplySliderValues(records);
        foreach (var (target, transforms) in _liveSliderTransforms!)
        {
            var modifiers = GetModifiers(target);
            foreach (var (name, transform) in transforms)
                transform.Update(modifiers.GetValueOrDefault(name, Transform3D.Identity));
        }
    }

    private Dictionary<string, AauSliderTransform>? GetLiveTransforms(ModelTransform model, Dictionary<string, Transform3D> modifiers)
    {
        if (_liveSliderTransforms is null || (uint)model.Group >= SliderTable.Length)
            return null;
        if (_liveSliderTransforms.TryGetValue(model, out var transforms))
            return transforms;

        transforms = new(StringComparer.Ordinal);
        foreach (var definition in SliderTable[(int)model.Group])
        {
            if ((definition.Target & model.Target) != 0 && !transforms.ContainsKey(definition.Name))
                transforms.Add(definition.Name, new(modifiers.GetValueOrDefault(definition.Name, Transform3D.Identity)));
        }

        _liveSliderTransforms.Add(model, transforms);

        return transforms;
    }

    private static void ReadLegacyBoneTransforms(BinaryReader reader)
    {
        // The AA2Unlimited hook that used BnTr matrices was retired.
        foreach (int _ in Rows(reader))
        {
            ReadText(reader);
            Skip(reader, LegacyTransformMatrixBytes);
        }
    }

    private void ReadBoneTransforms(BinaryReader reader, bool active)
    {
        if (active)
        {
            _frameTransformRules.Clear();
            _boneTransformRules.Clear();
        }
        foreach (int _ in Rows(reader))
        {
            var target = (TransformTarget)reader.ReadInt32();
            string model = ReadText(reader);
            string name = ReadText(reader);
            var scale = ReadTransformVector(reader);
            var rotation = ReadTransformVector(reader);
            var translation = ReadTransformVector(reader);
            if (!active || !scale.IsFinite() || !rotation.IsFinite() || !translation.IsFinite())
            {
                continue;
            }

            var selector = new TransformSelector(model, name);
            var adjustment = new AauSrt(scale, rotation, translation);
            if ((target & TransformTarget.Frame) != 0)
            {
                _frameTransformRules.TryAdd(selector, adjustment);
            }
            if ((target & TransformTarget.Bone) != 0)
            {
                _boneTransformRules.TryAdd(selector, adjustment);
            }
        }
    }

    internal static float SliderNeutral(AauSliderId id)
    {
        return SliderTable[(int)id.Group][id.Index].Operation == SliderOperation.Add ? 0 : 1;
    }

    internal void ApplySliderValues(AauSliderValue[] records)
    {
        _sliderRecords = records;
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
        if (_liveSliderTransforms is null && _frameTransformRules.Count == 0 && _boneTransformRules.Count == 0 && _sliderValues.Count == 0)
        {
            return root;
        }

        string model = Path.GetFileNameWithoutExtension(modelName);
        var group = ModelGroup(model);
        var frameTarget = new ModelTransform(model, group, TransformTarget.Frame, IncludeWildcard: true);
        var boneTarget = new ModelTransform(model, group, TransformTarget.Bone, IncludeWildcard: false);
        var frameModifiers = GetModifiers(frameTarget);
        var boneModifiers = GetModifiers(boneTarget);
        var frameSliders = GetLiveTransforms(frameTarget, frameModifiers);
        var boneSliders = GetLiveTransforms(boneTarget, boneModifiers);

        return frameModifiers.Count == 0 && boneModifiers.Count == 0 && frameSliders is not { Count: > 0 } && boneSliders is not { Count: > 0 } ? root : Apply(root);

        XxFrame Apply(XxFrame frame)
        {
            var children = frame.Children.Length > 0 ? Array.ConvertAll(
                frame.Children,
                Apply) : frame.Children;
            var bones = TransformBinds(frame.Bones, boneModifiers, boneSliders);
            var result = frame with
            {
                Children = children,
                Bones = bones
            };
            var liveSlider = frameSliders?.GetValueOrDefault(frame.Name);
            if (liveSlider is null && !frameModifiers.ContainsKey(frame.Name))
                return result;

            // Animation tracks still bind to the original child beneath the adjustment.
            string parentName = "artf_" + frame.Name;

            return new XxFrame(
                parentName,
                frameModifiers.GetValueOrDefault(frame.Name, Transform3D.Identity),
                [],
                [],
                [result])
            {
                AauTransformParent = true,
                LiveSliderTransform = liveSlider
            };
        }
    }

    internal XxBone[] ApplyBoneTransforms(XxBone[] bones, string modelName)
    {
        if (bones.Length == 0 || (_liveSliderTransforms is null && _boneTransformRules.Count == 0 && _sliderValues.Count == 0))
        {
            return bones;
        }

        string model = Path.GetFileNameWithoutExtension(modelName);
        var target = new ModelTransform(model, ModelGroup(model), TransformTarget.Bone, IncludeWildcard: true);
        var modifiers = GetModifiers(target);

        return TransformBinds(bones, modifiers, GetLiveTransforms(target, modifiers));
    }

    private static XxBone[] TransformBinds(XxBone[] bones, Dictionary<string, Transform3D> modifiers, Dictionary<string, AauSliderTransform>? sliders)
    {
        if (bones.Length == 0 || (modifiers.Count == 0 && sliders is not { Count: > 0 }))
            return bones;

        return Array.ConvertAll(bones, TransformBind);

        XxBone TransformBind(XxBone bone)
        {
            if (sliders?.GetValueOrDefault(bone.Name) is { } slider)
                return bone with
                {
                    LiveSliderTransform = slider
                };

            // Godot stores the transpose of the native row-vector matrix.
            return modifiers.TryGetValue(bone.Name, out var modifier) ? bone with
            {
                Bind = bone.Bind * modifier
            } : bone;
        }
    }

    private Dictionary<string, Transform3D> GetModifiers(ModelTransform model)
    {
        var rules = model.Target == TransformTarget.Frame ? _frameTransformRules : _boneTransformRules;
        var adjustments = new Dictionary<string, AauSrt>(StringComparer.Ordinal);
        foreach (var (selector, adjustment) in rules)
        {
            if (selector.Model.Length == 0)
            {
                if (model.IncludeWildcard)
                {
                    var wildcard = AauSrt.Identity.Adjust(adjustment, SliderOperation.Add);
                    adjustments.TryAdd(selector.Name, wildcard);
                }
            }
            else if (selector.Model == model.Model)
            {
                adjustments[selector.Name] = AauSrt.Identity.Adjust(adjustment, SliderOperation.Add);
            }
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

        bool keepFrameInvertible = HasLiveSliders && model.Target == TransformTarget.Frame;

        return adjustments.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.Transform(keepFrameInvertible),
            StringComparer.Ordinal);
    }

    private static Vector3 ReadTransformVector(BinaryReader reader)
    {
        float x = reader.ReadSingle();
        float y = reader.ReadSingle();
        float z = reader.ReadSingle();

        return new Vector3(x, y, z);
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
