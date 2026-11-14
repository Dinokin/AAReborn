using System.Buffers.Binary;

// The original bundled def00/def01 cards are v101. AA2Edit 0x5272e0
// reads their older layout before applying the category normalizers.
internal static class CreatorNativePreset
{
    private const int MinimumHeaderLength = 0x14;
    private const int VersionOffset = 0x10;
    private const uint LegacyVersion = 101;
    private const uint CurrentVersion = 103;
    private const int ClubOffset = 0x427;
    private const int CurrentClubOffset = 0x428;
    private const int LegacyWardrobeOffset = 0xa56;
    private const int WardrobeRecords = 4;
    private const int LegacyWardrobeRecordLength = 75;
    private const int CurrentWardrobeRecordLength = 91;
    private const int TailHeaderLength = 8;
    private const int AdditionalBytes = 65;
    private const int PortraitLengthOffset = 0xbc3;
    private const int PortraitDataOffset = 0xbcb;
    private const int DeltaBaseOffset = 0xbc7;

    internal static byte[] Upgrade(byte[] card)
    {
        int header = RosterCard.PreviewLength(card);
        var source = card.AsSpan(header);
        if (source.Length < MinimumHeaderLength)
        {
            throw new InvalidDataException("Truncated creator preset.");
        }

        var versionBytes = source[VersionOffset..];
        uint version = BinaryPrimitives.ReadUInt32LittleEndian(versionBytes);
        if (version == CurrentVersion)
        {
            return card.ToArray();
        }

        if (version != LegacyVersion || source.Length < LegacyWardrobeOffset + WardrobeRecords * LegacyWardrobeRecordLength + TailHeaderLength)
        {
            throw new InvalidDataException("Unsupported original creator preset version.");
        }

        var converted = new byte[card.Length + AdditionalBytes];
        card.AsSpan(0, header).CopyTo(converted);
        var target = converted.AsSpan(header);
        source[..ClubOffset].CopyTo(target);
        var targetVersionBytes = target[VersionOffset..];
        BinaryPrimitives.WriteUInt32LittleEndian(targetVersionBytes, CurrentVersion);
        // Version 103 adds one reserved byte before club/appearance.
        var legacyClub = source[ClubOffset..LegacyWardrobeOffset];
        var currentClub = target[CurrentClubOffset..];
        legacyClub.CopyTo(currentClub);
        // Version 102 adds four pattern DWORDs at the end of every disk record.
        for (int i = 0; i < WardrobeRecords; i++)
        {
            int sourceOffset = LegacyWardrobeOffset + i * LegacyWardrobeRecordLength;
            var sourceRecord = source.Slice(sourceOffset, LegacyWardrobeRecordLength);
            int targetOffset = WardrobeFile.Offset + i * CurrentWardrobeRecordLength;
            var targetRecord = target[targetOffset..];
            sourceRecord.CopyTo(targetRecord);
        }

        int oldTail = LegacyWardrobeOffset + WardrobeRecords * LegacyWardrobeRecordLength;
        var sourceTail = source[oldTail..];
        var portraitBytes = target[PortraitLengthOffset..];
        sourceTail.CopyTo(portraitBytes);
        uint portrait = BinaryPrimitives.ReadUInt32LittleEndian(portraitBytes);
        if (portrait > target.Length - PortraitDataOffset)
        {
            throw new InvalidDataException("Truncated creator preset portrait.");
        }

        int deltaOffset = checked(DeltaBaseOffset + (int)portrait);
        var deltaBytes = target[deltaOffset..];
        uint deltaValue = (uint)(deltaOffset + sizeof(uint));
        BinaryPrimitives.WriteUInt32LittleEndian(deltaBytes, deltaValue);

        return converted;
    }
}
