using System.Buffers.Binary;
using AAReborn.Formats.Images;

namespace AAReborn.Formats.Original.Cards;

public static partial class RosterCard
{
    internal static int PreviewLength(ReadOnlySpan<byte> bytes)
    {
        if (!bytes.StartsWith(PngFormat.HeaderPrefix))
            throw new InvalidDataException("Missing card preview PNG.");

        int chunkOffset = PngFormat.Signature.Length;

        while (bytes.Length - chunkOffset >= PngFormat.ChunkOverheadBytes)
        {
            ReadOnlySpan<byte> sizeField = bytes[chunkOffset..];
            uint chunkPayloadBytes = BinaryPrimitives.ReadUInt32BigEndian(sizeField);

            if (chunkPayloadBytes > bytes.Length - chunkOffset - PngFormat.ChunkOverheadBytes)
                break;

            int typeOffset = chunkOffset + sizeof(uint);
            bool isEndChunk = bytes.Slice(typeOffset, PngFormat.ChunkTypeBytes).SequenceEqual("IEND"u8);
            chunkOffset += (int)chunkPayloadBytes + PngFormat.ChunkOverheadBytes;

            if (isEndChunk && chunkPayloadBytes == 0)
                return chunkOffset;
        }

        throw new InvalidDataException("Truncated card preview PNG.");
    }

    private static void WriteCardPreview(BinaryWriter writer, ReadOnlySpan<byte> preview, ReadOnlySpan<byte> aauChunk)
    {
        WritePreviewArtwork(writer, preview);
        writer.Write(aauChunk);
        writer.Write(preview[^PngFormat.ChunkOverheadBytes..]);
    }

    private static void WritePreviewArtwork(BinaryWriter writer, ReadOnlySpan<byte> preview)
    {
        writer.Write(preview[..PngFormat.Signature.Length]);
        int endChunkOffset = preview.Length - PngFormat.ChunkOverheadBytes;

        for (int chunkOffset = PngFormat.Signature.Length; chunkOffset < endChunkOffset;)
        {
            int chunkPayloadBytes = BinaryPrimitives.ReadInt32BigEndian(preview[chunkOffset..]);
            int typeOffset = chunkOffset + sizeof(int);
            ReadOnlySpan<byte> chunkType = preview.Slice(typeOffset, PngFormat.ChunkTypeBytes);
            int chunkBytes = chunkPayloadBytes + PngFormat.ChunkOverheadBytes;

            if (!chunkType.SequenceEqual("aaUd"u8))
                writer.Write(preview.Slice(chunkOffset, chunkBytes));

            chunkOffset += chunkBytes;
        }
    }
}