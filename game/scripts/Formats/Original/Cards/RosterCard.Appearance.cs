using System.Buffers.Binary;

namespace AAReborn.Formats.Original.Cards;

public static partial class RosterCard
{
    private const int ChecksumTableEntries = 256;
    private const int ChecksumByteMask = ChecksumTableEntries - 1;
    private static readonly uint[] PngChecksumTable = BuildPngChecksumTable();
    internal static ReadOnlySpan<byte> AauChunkFromCard(ReadOnlySpan<byte> card)
    {
        return AauChunk(card[..PreviewLength(card)]);
    }

    internal static ReadOnlyMemory<byte> AauChunkMemory(byte[] card, int previewLength)
    {
        return card.AsMemory(FindAauChunk(card.AsSpan(0, previewLength)));
    }

    internal static ReadOnlySpan<byte> AauChunk(ReadOnlySpan<byte> preview)
    {
        return preview[FindAauChunk(preview)];
    }

    private static Range FindAauChunk(ReadOnlySpan<byte> preview)
    {
        int end = preview.Length - PngChunkOverheadBytes;
        for (int offset = PngSignatureBytes; offset < end;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(preview[offset..]);
            int typeOffset = offset + sizeof(int);
            int chunkBytes = length + PngChunkOverheadBytes;
            if (preview.Slice(typeOffset, PngChunkTypeBytes).SequenceEqual("aaUd"u8))
                return offset..(offset + chunkBytes);

            offset += chunkBytes;
        }

        return 0..0;
    }

    internal static void WriteCardPreview(
        BinaryWriter writer,
        ReadOnlySpan<byte> preview,
        ReadOnlySpan<byte> aauChunk)
    {
        WritePreviewArtwork(writer, preview);
        writer.Write(aauChunk);
        writer.Write(preview[^PngChunkOverheadBytes..]);
    }

    private static void WritePreviewArtwork(BinaryWriter writer, ReadOnlySpan<byte> preview)
    {
        writer.Write(preview[..PngSignatureBytes]);
        int endChunkOffset = preview.Length - PngChunkOverheadBytes;
        for (int chunkOffset = PngSignatureBytes; chunkOffset < endChunkOffset;)
        {
            int chunkPayloadBytes = BinaryPrimitives.ReadInt32BigEndian(preview[chunkOffset..]);
            int typeOffset = chunkOffset + sizeof(int);
            var chunkType = preview.Slice(typeOffset, PngChunkTypeBytes);
            int chunkBytes = chunkPayloadBytes + PngChunkOverheadBytes;
            if (!chunkType.SequenceEqual("aaUd"u8))
                writer.Write(preview.Slice(chunkOffset, chunkBytes));

            chunkOffset += chunkBytes;
        }
    }

    internal static uint PngChecksum(ReadOnlySpan<byte> bytes)
    {
        uint crc = uint.MaxValue;
        foreach (byte chunkByte in bytes)
        {
            uint index = (crc ^ chunkByte) & ChecksumByteMask;
            crc = (crc >> BitsPerByte) ^ PngChecksumTable[index];
        }

        return ~crc;
    }

    private static uint[] BuildPngChecksumTable()
    {
        var table = new uint[ChecksumTableEntries];
        for (uint index = 0; index < table.Length; index++)
        {
            uint crc = index;
            for (int bit = 0; bit < BitsPerByte; bit++)
            {
                crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : CrcPolynomial);
            }
            table[index] = crc;
        }

        return table;
    }
}
