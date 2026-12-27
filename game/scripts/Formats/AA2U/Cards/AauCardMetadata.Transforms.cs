using AAReborn.Characters.Appearance;
using Godot;

namespace AAReborn.Formats.AA2U.Cards;

internal sealed partial class AauCardMetadata
{
    private const int LegacyTransformMatrixBytes = 16 * sizeof(float);
    private const int TransformVectorBytes = 3 * sizeof(float);
    private const int BoneTransformBytes = 3 * TransformVectorBytes;
    private const int MinimumTransformBytes = sizeof(int) + 2 * TextLengthBytes + BoneTransformBytes;

    private readonly Dictionary<AauTransformSelector, List<AauSrt>> _boneTransformRules = [];
    private readonly Dictionary<AauTransformSelector, List<AauSrt>> _frameTransformRules = [];

    internal IReadOnlyDictionary<AauTransformSelector, List<AauSrt>> FrameTransformRules => _frameTransformRules;
    internal IReadOnlyDictionary<AauTransformSelector, List<AauSrt>> BoneTransformRules => _boneTransformRules;

    private void ReadLegacyBoneTransforms(BinaryReader reader)
    {
        // The AA2Unlimited hook that used BnTr matrices was retired.
        for (int remaining = ReadCount(reader, TextLengthBytes + LegacyTransformMatrixBytes); remaining > 0; remaining--)
        {
            ReadText(reader, true);
            BinaryFormat.Skip(reader, LegacyTransformMatrixBytes);
        }
    }

    private void ReadBoneTransforms(BinaryReader reader)
    {
        if (!SkipAppearance)
        {
            _frameTransformRules.Clear();
            _boneTransformRules.Clear();
        }

        int count = ReadCount(reader, MinimumTransformBytes);
        ModelRuleBlock? block = BeginModelRules(MetadataTag.BnT2, reader, count);

        for (int remaining = count; remaining > 0; remaining--)
        {
            int start = block is null ? 0 : (int)reader.BaseStream.Position;
            var target = (AauTransformTarget)reader.ReadInt32();
            string model = ReadAppearanceText(reader);
            string name = ReadAppearanceText(reader);

            if (SkipAppearance)
            {
                BinaryFormat.Skip(reader, BoneTransformBytes);

                continue;
            }

            Vector3 scale = ReadTransformVector(reader);
            Vector3 rotation = ReadTransformVector(reader);
            Vector3 translation = ReadTransformVector(reader);

            if (!scale.IsFinite() || !rotation.IsFinite() || !translation.IsFinite())
                continue;

            var selector = new AauTransformSelector(model, name);
            var adjustment = new AauSrt(scale, rotation, translation);
            AauTransformTarget transformTarget = target & (AauTransformTarget.Frame | AauTransformTarget.Bone);

            if (block is not null && transformTarget is AauTransformTarget.Frame or AauTransformTarget.Bone)
            {
                AauModelRuleKind kind = transformTarget == AauTransformTarget.Frame ? AauModelRuleKind.Frame : AauModelRuleKind.Bone;

                block.Rows.Add(new ModelRuleRow(new AauModelRule(kind, model, name, "")
                {
                    Transform = adjustment
                }, new TagRange(start, (int)reader.BaseStream.Position)));
            }

            if ((target & AauTransformTarget.Frame) != 0)
                AppendTransform(_frameTransformRules, selector, adjustment);

            if ((target & AauTransformTarget.Bone) != 0)
                AppendTransform(_boneTransformRules, selector, adjustment);
        }

        if (block is not null)
            block.End = (int)reader.BaseStream.Position;
    }

    private static Vector3 ReadTransformVector(BinaryReader reader)
    {
        float x = reader.ReadSingle();
        float y = reader.ReadSingle();
        float z = reader.ReadSingle();

        return new Vector3(x, y, z);
    }

    private static void WriteTransformVector(BinaryWriter writer, Vector3 vector)
    {
        writer.Write(vector.X);
        writer.Write(vector.Y);
        writer.Write(vector.Z);
    }

    private static void WriteTransform(BinaryWriter writer, AauSrt transform)
    {
        WriteTransformVector(writer, transform.Scale);
        WriteTransformVector(writer, transform.Rotation);
        WriteTransformVector(writer, transform.Translation);
    }

    private static void AppendTransform(Dictionary<AauTransformSelector, List<AauSrt>> rules, AauTransformSelector selector, AauSrt adjustment)
    {
        // DEVIATION: original AAU card loading kept the first record per selector; keep them in order because its runtime applies the full sequence.
        if (!rules.TryGetValue(selector, out List<AauSrt>? sequence))
            rules.Add(selector, sequence = []);

        sequence.Add(adjustment);
    }
}