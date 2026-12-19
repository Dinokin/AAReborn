using System.Buffers.Binary;

namespace AAReborn.Formats.Original.Cards;

public static partial class RosterCard
{
    private const int LegacyClubOffset = NativeClubOffset - 1;
    private const int LegacyWardrobeOffset = WardrobeFile.Offset - 1;
    private const int GarmentFlagBytes = 3;
    private const int ShadowSettingBytes = 4 * sizeof(uint);

    private static int WardrobeRecordBytes(NativeVersion version)
    {
        return version switch
        {
            NativeVersion.V100 => WardrobeFile.RecordSize - ShadowSettingBytes - GarmentFlagBytes,
            NativeVersion.V101 => WardrobeFile.RecordSize - ShadowSettingBytes,
            NativeVersion.V102 or NativeVersion.V103 => WardrobeFile.RecordSize,
            _ => throw new InvalidDataException($"Unsupported character card version {(uint)version}.")
        };
    }

    internal static byte[] UpgradeNative(ReadOnlySpan<byte> card, NativeCardLayout layout)
    {
        int recordBytes = WardrobeRecordBytes(layout.Version);
        int legacyPortraitOffset = LegacyWardrobeOffset + WardrobeFile.SlotCount * recordBytes;
        int added = NativePortraitLengthOffset - legacyPortraitOffset;
        var upgraded = new byte[checked(card.Length + added)];
        card[..(layout.PreviewBytes + LegacyClubOffset)].CopyTo(upgraded);
        ReadOnlySpan<byte> source = card[layout.PreviewBytes..];
        Span<byte> target = upgraded.AsSpan(layout.PreviewBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(target[NativeVersionOffset..], (uint)NativeVersion.V103);
        source[LegacyClubOffset..LegacyWardrobeOffset].CopyTo(target[NativeClubOffset..]);

        for (var slot = 0; slot < WardrobeFile.SlotCount; slot++)
        {
            int sourceOffset = LegacyWardrobeOffset + slot * recordBytes;
            Span<byte> outfit = target.Slice(WardrobeFile.Offset + slot * WardrobeFile.RecordSize, WardrobeFile.RecordSize);
            source.Slice(sourceOffset, recordBytes).CopyTo(outfit);

            // AA2Play 0x538F30 and AA2Edit 0x5272E0 initialize absent garment flags to 0,1,1 and shadow settings to zero.
            if (layout.Version == NativeVersion.V100)
            {
                outfit[recordBytes + 1] = 1;
                outfit[recordBytes + 2] = 1;
            }
        }

        source[legacyPortraitOffset..].CopyTo(target[NativePortraitLengthOffset..]);
        BinaryPrimitives.WriteInt32LittleEndian(target[^NativeLengthBytes..], target.Length);

        return upgraded;
    }

    private static byte[] UpgradeImportedCard(ReadOnlySpan<byte> card, int consumed, byte[] native)
    {
        int added = native.Length - consumed;
        var upgraded = new byte[checked(card.Length + added)];
        native.CopyTo(upgraded, 0);
        card[consumed..].CopyTo(upgraded.AsSpan(native.Length));
        int footer = AssetFooterStart(card);

        if (footer >= consumed)
        {
            // AAU measures offsets from EOF. Only the PNG tag and native header precede the inserted bytes.
            Span<byte> offsets = upgraded.AsSpan(footer + added);
            IncreaseOffset(offsets[CardFooterTagOffset..], added);
            IncreaseOffset(offsets[CardFooterNativeOffset..], added);
        }

        return upgraded;

        static void IncreaseOffset(Span<byte> field, int addedBytes)
        {
            uint distance = BinaryPrimitives.ReadUInt32LittleEndian(field);

            if (distance > int.MaxValue - addedBytes)
                throw new InvalidDataException("Invalid character asset footer.");

            BinaryPrimitives.WriteUInt32LittleEndian(field, distance + (uint)addedBytes);
        }
    }

    internal enum NativeVersion : uint
    {
        V100 = 100,
        V101 = 101,
        V102 = 102,
        V103 = 103
    }
}