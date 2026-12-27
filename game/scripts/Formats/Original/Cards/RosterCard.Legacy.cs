using System.Buffers.Binary;

namespace AAReborn.Formats.Original.Cards;

public static partial class RosterCard
{
    private const int LegacyClubOffset = NativeClubOffset - 1;
    private const int LegacyWardrobeOffset = WardrobeFormat.Offset - 1;
    private const int GarmentFlagBytes = 3;
    private const int ShadowSettingBytes = 4 * sizeof(uint);

    private static int WardrobeRecordBytes(NativeVersion version)
    {
        return version switch
        {
            NativeVersion.V100 => WardrobeFormat.RecordSize - ShadowSettingBytes - GarmentFlagBytes,
            NativeVersion.V101 => WardrobeFormat.RecordSize - ShadowSettingBytes,
            NativeVersion.V102 or NativeVersion.V103 => WardrobeFormat.RecordSize,
            _ => throw new InvalidDataException($"Unsupported character card version {(uint)version}.")
        };
    }

    internal static byte[] UpgradeNative(ReadOnlySpan<byte> card, NativeCardLayout layout)
    {
        int recordBytes = WardrobeRecordBytes(layout.Version);
        int legacyPortraitOffset = LegacyWardrobeOffset + WardrobeFormat.SlotCount * recordBytes;
        int added = NativePortraitLengthOffset - legacyPortraitOffset;
        var upgraded = new byte[checked(card.Length + added)];
        card[..(layout.PreviewBytes + LegacyClubOffset)].CopyTo(upgraded);
        ReadOnlySpan<byte> source = card[layout.PreviewBytes..];
        Span<byte> target = upgraded.AsSpan(layout.PreviewBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(target[NativeVersionOffset..], (uint)NativeVersion.V103);
        source[LegacyClubOffset..LegacyWardrobeOffset].CopyTo(target[NativeClubOffset..]);

        for (var slot = 0; slot < WardrobeFormat.SlotCount; slot++)
        {
            int sourceOffset = LegacyWardrobeOffset + slot * recordBytes;
            Span<byte> outfit = target.Slice(WardrobeFormat.Offset + slot * WardrobeFormat.RecordSize, WardrobeFormat.RecordSize);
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

    internal enum NativeVersion : uint
    {
        V100 = 100,
        V101 = 101,
        V102 = 102,
        V103 = 103
    }
}