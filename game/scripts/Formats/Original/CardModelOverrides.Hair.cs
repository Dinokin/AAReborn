internal sealed record AauExtraHair(byte Slot, byte Flip, byte Adjustment);

internal sealed partial class CardModelOverrides
{
    private const int ExtraHairRecordSize = 4;
    private readonly Dictionary<int, AauExtraHair[]> _extraHair = [];

    internal IReadOnlyList<AauExtraHair> ExtraHair(int kind)
    {
        return _extraHair.GetValueOrDefault(kind) ?? [];
    }

    private void ReadExtraHair(BinaryReader reader, int kind, bool selectedStyle)
    {
        int count = ReadCount(reader);
        if (!selectedStyle)
        {
            int bytes = count * ExtraHairRecordSize;
            Skip(reader, bytes);
            return;
        }

        var parts = new AauExtraHair[count];
        for (int index = 0; index < count; index++)
        {
            // AAUnlimited selects the hair kind from the enclosing tag.
            reader.ReadByte();
            byte slot = reader.ReadByte();
            byte flip = reader.ReadByte();
            byte adjustment = reader.ReadByte();
            parts[index] = new AauExtraHair(slot, flip, adjustment);
        }

        _extraHair[kind] = parts;
    }
}
