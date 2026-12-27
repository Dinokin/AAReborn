using System.Buffers.Binary;
using AAReborn.Formats.Images;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Formats.AA2U.Cards;

internal static class AauCardEnvelope
{
    private const int CardFooterBytes = 20;
    private const int CardFooterMarkerBytes = 8;
    private const int CardFooterBlobOffset = 8;
    private const int CardFooterTagOffset = 12;
    private const int CardFooterNativeOffset = 16;
    private const int PngChunkHeaderBytes = 8;
    private const int MinimumAauTagStart = 16;

    internal static ReadOnlySpan<byte> AauChunkFromCard(ReadOnlySpan<byte> card) => AauChunk(card[..RosterCard.PreviewLength(card)]);

    internal static ReadOnlyMemory<byte> AauChunkMemory(byte[] card, int previewLength) => card.AsMemory(FindAauChunk(card.AsSpan(0, previewLength)));

    internal static ReadOnlySpan<byte> AauChunk(ReadOnlySpan<byte> preview) => preview[FindAauChunk(preview)];

    private static Range FindAauChunk(ReadOnlySpan<byte> preview)
    {
        int end = preview.Length - PngFormat.ChunkOverheadBytes;

        for (int offset = PngFormat.Signature.Length; offset < end;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(preview[offset..]);
            int typeOffset = offset + sizeof(int);
            int chunkBytes = length + PngFormat.ChunkOverheadBytes;

            if (preview.Slice(typeOffset, PngFormat.ChunkTypeBytes).SequenceEqual("aaUd"u8))
                return offset..(offset + chunkBytes);

            offset += chunkBytes;
        }

        return ..0;
    }

    internal static void WriteAssets(BinaryWriter writer, int nativeStart, int chunkLength, ReadOnlySpan<byte> compressedAssets)
    {
        var blobStart = (int)writer.BaseStream.Length;
        int fileLength = blobStart + compressedAssets.Length + CardFooterBytes;
        int aauStart = nativeStart - chunkLength - PngFormat.ChunkOverheadBytes + PngChunkHeaderBytes;
        writer.Write(compressedAssets);
        writer.Write("MODCARD3"u8);
        writer.Write(fileLength - blobStart);
        writer.Write(fileLength - aauStart);
        writer.Write(fileLength - nativeStart);
    }

    internal static bool HasEmbeddedAssets(ReadOnlySpan<byte> card)
    {
        int footer = AssetFooterStart(card);

        return footer >= 0 && BinaryPrimitives.ReadUInt32LittleEndian(card[(footer + CardFooterBlobOffset)..]) > CardFooterBytes;
    }

    internal static int AssetFooterStart(ReadOnlySpan<byte> card)
    {
        int footer = card.Length - CardFooterBytes;

        if (footer >= 0 && card.Slice(footer, CardFooterMarkerBytes).SequenceEqual("MODCARD3"u8))
            return footer;

        return -1;
    }

    internal static AssetFooter? ReadAssetFooter(ReadOnlySpan<byte> card, int previewLength)
    {
        int footer = AssetFooterStart(card);

        if (footer < 0)
            return null;

        long blobStart = card.Length - BinaryPrimitives.ReadUInt32LittleEndian(card[(footer + CardFooterBlobOffset)..]);
        long tagStart = card.Length - BinaryPrimitives.ReadUInt32LittleEndian(card[(footer + CardFooterTagOffset)..]);
        long nativeStart = card.Length - BinaryPrimitives.ReadUInt32LittleEndian(card[(footer + CardFooterNativeOffset)..]);

        if (nativeStart != previewLength || blobStart < previewLength + sizeof(uint) || blobStart > footer || tagStart < MinimumAauTagStart || tagStart > previewLength - PngFormat.ChunkOverheadBytes || !card.Slice((int)tagStart - PngFormat.ChunkTypeBytes, PngFormat.ChunkTypeBytes).SequenceEqual("aaUd"u8))
            throw new InvalidDataException("Invalid character asset footer.");

        return new AssetFooter((int)blobStart, footer - (int)blobStart);
    }

    internal static ReadOnlySpan<byte> CompressedAssets(ReadOnlySpan<byte> card, int previewLength)
    {
        AssetFooter? footer = ReadAssetFooter(card, previewLength);

        return footer is null ? [] : card.Slice(footer.BlobStart, footer.CompressedLength);
    }

    internal static void UpdateAssetFooterAauOffset(Span<byte> card, int aauPayloadStart)
    {
        int offset = card.Length - CardFooterBytes + CardFooterTagOffset;
        BinaryPrimitives.WriteInt32LittleEndian(card[offset..], card.Length - aauPayloadStart);
    }

    internal static int FindAauTags(ReadOnlySpan<byte> card, int previewLength)
    {
        int footer = AssetFooterStart(card);

        if (footer >= 0)
        {
            int tagOffsetField = footer + CardFooterTagOffset;
            long tagStartOffset = card.Length - BinaryPrimitives.ReadUInt32LittleEndian(card[tagOffsetField..]);

            if (tagStartOffset >= MinimumAauTagStart && tagStartOffset <= previewLength - PngFormat.ChunkTypeBytes && card.Slice((int)tagStartOffset - PngFormat.ChunkTypeBytes, PngFormat.ChunkTypeBytes).SequenceEqual("aaUd"u8))
                return (int)tagStartOffset;
        }

        int chunkOffset = PngFormat.Signature.Length;

        while (chunkOffset <= previewLength - PngFormat.ChunkOverheadBytes)
        {
            uint chunkPayloadBytes = BinaryPrimitives.ReadUInt32BigEndian(card[chunkOffset..]);

            if (chunkPayloadBytes > previewLength - chunkOffset - PngFormat.ChunkOverheadBytes)
                return -1;

            int chunkTypeOffset = chunkOffset + PngFormat.ChunkTypeBytes;

            if (card.Slice(chunkTypeOffset, PngFormat.ChunkTypeBytes).SequenceEqual("aaUd"u8))
                return chunkOffset + PngChunkHeaderBytes;

            chunkOffset += (int)chunkPayloadBytes + PngFormat.ChunkOverheadBytes;
        }

        return -1;
    }

    internal static byte[] UpgradeImportedCard(ReadOnlySpan<byte> card, int consumed, byte[] native)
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

    internal sealed record AssetFooter(int BlobStart, int CompressedLength);
}