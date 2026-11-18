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

    private enum AauModelGroup
    {
        Invalid = -1,
        Face = 0,
        Skeleton = 1,
        Body = 2,
        Legs = 3,
        FrontHair = 4,
        SideHair = 5,
        BackHair = 6,
        ExtraHair = 7,
        FaceSliders = 8,
        Skirt = 9
    }

    private readonly record struct TransformSelector(string Model, string Name);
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

        internal Transform3D Transform()
        {
            var rotation = Basis.FromEuler(Rotation, EulerOrder.Yxz);
            var scale = Basis.FromScale(Scale);

            return new Transform3D(rotation * scale, Translation);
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

    private void ReadSliders(BinaryReader reader, bool active)
    {
        if (active)
        {
            _sliderValues.Clear();
        }
        foreach (int _ in Rows(reader))
        {
            int group = reader.ReadInt32();
            int id = reader.ReadInt32();
            float value = reader.ReadSingle();
            if (!active || (uint)group >= SliderTable.Length || (uint)id >= SliderTable[group].Length || !float.IsFinite(value))
            {
                continue;
            }

            var slider = SliderTable[group][id];
            var axes = slider.Axes;
            var scale = axes.Scale * value;
            var rotation = axes.Rotation * value;
            var translation = axes.Translation * value;
            var adjustment = new AauSrt(scale, rotation, translation);
            var entry = new SliderValue((AauModelGroup)group, slider, adjustment);
            _sliderValues.Add(entry);
        }
    }

    internal XxFrame ApplyTransforms(XxFrame root, string modelName)
    {
        if (_frameTransformRules.Count == 0 && _boneTransformRules.Count == 0 && _sliderValues.Count == 0)
        {
            return root;
        }

        string model = Path.GetFileNameWithoutExtension(modelName);
        var group = ModelGroup(model);
        var frameModifiers = GetModifiers(
            model,
            group,
            TransformTarget.Frame,
            includeWildcard: true);
        var boneModifiers = GetModifiers(
            model,
            group,
            TransformTarget.Bone,
            includeWildcard: false);

        return frameModifiers.Count == 0 && boneModifiers.Count == 0 ? root : Apply(root);

        XxFrame Apply(XxFrame frame)
        {
            var children = frame.Children.Length > 0 ? Array.ConvertAll(
                frame.Children,
                Apply) : frame.Children;
            var bones = TransformBinds(frame.Bones, boneModifiers);
            var result = frame with
            {
                Children = children,
                Bones = bones
            };
            if (!frameModifiers.TryGetValue(frame.Name, out var modifier))
            {
                return result;
            }

            // Animation tracks still bind to the original child beneath the adjustment.
            string parentName = "artf_" + frame.Name;

            return new XxFrame(
                parentName,
                modifier,
                [],
                [],
                [result])
            {
                AauTransformParent = true
            };
        }
    }

    internal XxBone[] ApplyBoneTransforms(XxBone[] bones, string modelName)
    {
        if (bones.Length == 0 || (_boneTransformRules.Count == 0 && _sliderValues.Count == 0))
        {
            return bones;
        }

        string model = Path.GetFileNameWithoutExtension(modelName);
        var group = ModelGroup(model);
        var modifiers = GetModifiers(
            model,
            group,
            TransformTarget.Bone,
            includeWildcard: true);

        return TransformBinds(bones, modifiers);
    }

    private static XxBone[] TransformBinds(XxBone[] bones, Dictionary<string, Transform3D> modifiers)
    {
        if (bones.Length == 0 || modifiers.Count == 0)
        {
            return bones;
        }

        return Array.ConvertAll(
            bones,
            bone =>
            {
                // Godot stores the transpose of the native row-vector matrix.
                return modifiers.TryGetValue(bone.Name, out var modifier) ? bone with
                {
                    Bind = bone.Bind * modifier
                } : bone;
            });
    }

    private Dictionary<string, Transform3D> GetModifiers(
        string model,
        AauModelGroup group,
        TransformTarget target,
        bool includeWildcard)
    {
        var rules = target == TransformTarget.Frame ? _frameTransformRules : _boneTransformRules;
        var adjustments = new Dictionary<string, AauSrt>(StringComparer.Ordinal);
        foreach (var (selector, adjustment) in rules)
        {
            if (selector.Model.Length == 0)
            {
                if (includeWildcard)
                {
                    var wildcard = AauSrt.Identity.Adjust(adjustment, SliderOperation.Add);
                    adjustments.TryAdd(selector.Name, wildcard);
                }
            }
            else if (selector.Model == model)
            {
                adjustments[selector.Name] = AauSrt.Identity.Adjust(adjustment, SliderOperation.Add);
            }
        }
        foreach (var slider in _sliderValues)
        {
            var definition = slider.Definition;
            if (slider.Group != group || (definition.Target & target) == 0)
            {
                continue;
            }

            var current = adjustments.GetValueOrDefault(definition.Name, AauSrt.Identity);
            adjustments[definition.Name] = current.Adjust(slider.Adjustment, definition.Operation);
        }

        return adjustments.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.Transform(),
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
