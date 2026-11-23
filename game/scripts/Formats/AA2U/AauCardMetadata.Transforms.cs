using Godot;
using AAReborn.Characters.Appearance;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private const int LegacyTransformMatrixBytes = 16 * sizeof(float);

    private readonly Dictionary<AauTransformSelector, AauSrt> _frameTransformRules = [];
    private readonly Dictionary<AauTransformSelector, AauSrt> _boneTransformRules = [];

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
            var target = (AauTransformTarget)reader.ReadInt32();
            string model = ReadText(reader);
            string name = ReadText(reader);
            var scale = ReadTransformVector(reader);
            var rotation = ReadTransformVector(reader);
            var translation = ReadTransformVector(reader);
            if (!active || !scale.IsFinite() || !rotation.IsFinite() || !translation.IsFinite())
            {
                continue;
            }

            var selector = new AauTransformSelector(model, name);
            var adjustment = new AauSrt(scale, rotation, translation);
            if ((target & AauTransformTarget.Frame) != 0)
            {
                _frameTransformRules.TryAdd(selector, adjustment);
            }
            if ((target & AauTransformTarget.Bone) != 0)
            {
                _boneTransformRules.TryAdd(selector, adjustment);
            }
        }
    }

    private static Vector3 ReadTransformVector(BinaryReader reader)
    {
        float x = reader.ReadSingle();
        float y = reader.ReadSingle();
        float z = reader.ReadSingle();

        return new Vector3(x, y, z);
    }
}
