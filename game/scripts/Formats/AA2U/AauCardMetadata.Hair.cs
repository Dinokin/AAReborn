using AAReborn.Characters.Appearance;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private const int ExtraHairRecordBytes = 4;
    private readonly Dictionary<int, AauExtraHair[]> _extraHair = [];

    internal IReadOnlyList<AauExtraHair> ExtraHair(int kind)
    {
        return _extraHair.GetValueOrDefault(kind) ?? [];
    }

    private void ReadExtraHair(BinaryReader reader, int kind)
    {
        var count = ReadCount(reader);
        if (SkipAppearance)
        {
            Skip(reader, count * ExtraHairRecordBytes);
            return;
        }

        var parts = new AauExtraHair[count];
        for (var index = 0; index < count; index++)
        {
            // AAUnlimited selects the hair kind from the enclosing tag.
            reader.ReadByte();
            var slot = reader.ReadByte();
            var flip = reader.ReadByte();
            var adjustment = reader.ReadByte();
            parts[index] = new AauExtraHair(slot, flip, adjustment);
        }

        _extraHair[kind] = parts;
    }
}
