using System.Buffers.Binary;

// The original bundled def00/def01 cards are v101. AA2Edit 0x5272e0
// reads their older layout before applying the category normalizers.
internal static class CreatorNativePreset
{
    internal static byte[] Upgrade(byte[] card)
    {
        int header = RosterCard.PreviewLength(card);
        var source = card.AsSpan(header);
        if (source.Length < 0x14)
        {
            throw new InvalidDataException("Truncated creator preset.");
        }

        uint version = BinaryPrimitives.ReadUInt32LittleEndian(source[0x10..]);
        if (version == 103)
        {
            return card.ToArray();
        }

        if (version != 101 || source.Length < 0xa56 + 4 * 75 + 8)
        {
            throw new InvalidDataException("Unsupported original creator preset version.");
        }

        var converted = new byte[card.Length + 65];
        card.AsSpan(0, header).CopyTo(converted);
        var target = converted.AsSpan(header);
        source[..0x427].CopyTo(target);
        BinaryPrimitives.WriteUInt32LittleEndian(target[0x10..], 103);
        // Version 103 adds one reserved byte before club/appearance.
        source[0x427..0xa56].CopyTo(target[0x428..]);
        // Version 102 adds four pattern DWORDs at the end of every disk record.
        for (int i = 0; i < 4; i++)
        {
            source.Slice(0xa56 + i * 75, 75).CopyTo(target[(WardrobeFile.Offset + i * 91)..]);
        }

        int oldTail = 0xa56 + 4 * 75;
        source[oldTail..].CopyTo(target[0xbc3..]);
        uint portrait = BinaryPrimitives.ReadUInt32LittleEndian(target[0xbc3..]);
        if (portrait > target.Length - 0xbcb)
        {
            throw new InvalidDataException("Truncated creator preset portrait.");
        }

        int deltaOffset = checked(0xbc7 + (int)portrait);
        BinaryPrimitives.WriteUInt32LittleEndian(target[deltaOffset..], (uint)(deltaOffset + 4));

        return converted;
    }
}
