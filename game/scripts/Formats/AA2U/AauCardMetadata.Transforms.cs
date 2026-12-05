using Godot;
using AAReborn.Characters.Appearance;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private const int LegacyTransformMatrixBytes = 16 * sizeof(float);
    private const int TransformVectorBytes = 3 * sizeof(float);
    private const int BoneTransformBytes = 3 * TransformVectorBytes;

    private readonly Dictionary<AauTransformSelector, List<AauSrt>> _frameTransformRules = [];
    private readonly Dictionary<AauTransformSelector, List<AauSrt>> _boneTransformRules = [];

    private void ReadLegacyBoneTransforms(BinaryReader reader)
    {
        // The AA2Unlimited hook that used BnTr matrices was retired.
        for (int remaining = ReadCount(reader); remaining > 0; remaining--)
        {
            SkipText(reader, SkipAppearance);
            Skip(reader, LegacyTransformMatrixBytes);
        }
    }

    private void ReadBoneTransforms(BinaryReader reader)
    {
        if (!SkipAppearance)
        {
            _frameTransformRules.Clear();
            _boneTransformRules.Clear();
        }

        for (int remaining = ReadCount(reader); remaining > 0; remaining--)
        {
            var target = (AauTransformTarget)reader.ReadInt32();
            var model = ReadAppearanceText(reader);
            var name = ReadAppearanceText(reader);
            if (SkipAppearance)
            {
                Skip(reader, BoneTransformBytes);
                continue;
            }

            var scale = ReadTransformVector(reader);
            var rotation = ReadTransformVector(reader);
            var translation = ReadTransformVector(reader);
            if (!scale.IsFinite() || !rotation.IsFinite() || !translation.IsFinite())
                continue;

            var selector = new AauTransformSelector(model, name);
            var adjustment = new AauSrt(scale, rotation, translation);
            if ((target & AauTransformTarget.Frame) != 0)
                AppendTransform(_frameTransformRules, selector, adjustment);
            if ((target & AauTransformTarget.Bone) != 0)
                AppendTransform(_boneTransformRules, selector, adjustment);
        }
    }

    private static void AppendTransform(Dictionary<AauTransformSelector, List<AauSrt>> rules, AauTransformSelector selector, AauSrt adjustment)
    {
        // DEVIATION: original AAU card loading kept the first record per selector; keep them in order because its runtime applies the full sequence.
        if (!rules.TryGetValue(selector, out var sequence))
            rules.Add(selector, sequence = []);
        sequence.Add(adjustment);
    }

    private static Vector3 ReadTransformVector(BinaryReader reader)
    {
        var x = reader.ReadSingle();
        var y = reader.ReadSingle();
        var z = reader.ReadSingle();

        return new Vector3(x, y, z);
    }
}
