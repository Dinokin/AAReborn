using System.Buffers.Binary;
using AAReborn.Characters;

namespace AAReborn.Formats.Original.Cards;

public static partial class RosterCard
{
    private const int CardFooterBytes = 20;
    private const int CardFooterMarkerBytes = 8;
    private const int CardFooterBlobOffset = 8;
    private const int CardFooterTagOffset = 12;
    private const int CardFooterNativeOffset = 16;
    private const int PngChunkHeaderBytes = 8;
    private const int MinimumAauTagStart = 16;

    internal sealed record AssetFooter(int BlobStart, int CompressedLength);

    internal static byte[] WriteStandalone(RosterMember member, ReadOnlySpan<byte> preview, ReadOnlySpan<byte> aauChunk, ReadOnlySpan<byte> compressedAssets)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        WriteAppearancePreview(writer, member, preview, aauChunk);
        int nativeStart = (int)stream.Length;
        var native = member.NativeCard!.AsSpan(preview.Length);
        writer.Write(native);
        if (!aauChunk.IsEmpty)
        {
            int blobStart = (int)stream.Length;
            int fileLength = blobStart + compressedAssets.Length + CardFooterBytes;
            int aauStart = nativeStart - aauChunk.Length - PngChunkOverheadBytes + PngChunkHeaderBytes;
            writer.Write(compressedAssets);
            writer.Write("MODCARD3"u8);
            writer.Write(fileLength - blobStart);
            writer.Write(fileLength - aauStart);
            writer.Write(fileLength - nativeStart);
        }

        return stream.ToArray();
    }

    internal static bool HasEmbeddedAssets(ReadOnlySpan<byte> card)
    {
        int footer = AssetFooterStart(card);

        return footer >= 0 && BinaryPrimitives.ReadUInt32LittleEndian(card[(footer + CardFooterBlobOffset)..]) > CardFooterBytes;
    }

    private static int AssetFooterStart(ReadOnlySpan<byte> card)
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

        long blobStart = card.Length - (long)BinaryPrimitives.ReadUInt32LittleEndian(card[(footer + CardFooterBlobOffset)..]);
        long tagStart = card.Length - (long)BinaryPrimitives.ReadUInt32LittleEndian(card[(footer + CardFooterTagOffset)..]);
        long nativeStart = card.Length - (long)BinaryPrimitives.ReadUInt32LittleEndian(card[(footer + CardFooterNativeOffset)..]);
        if (nativeStart != previewLength || blobStart < previewLength + sizeof(uint) || blobStart > footer ||
            tagStart < MinimumAauTagStart || tagStart > previewLength - PngChunkOverheadBytes ||
            !card.Slice((int)tagStart - PngChunkTypeBytes, PngChunkTypeBytes).SequenceEqual("aaUd"u8))
            throw new InvalidDataException("Invalid character asset footer.");

        return new((int)blobStart, footer - (int)blobStart);
    }

    internal static ReadOnlySpan<byte> CompressedAssets(ReadOnlySpan<byte> card, int previewLength)
    {
        var footer = ReadAssetFooter(card, previewLength);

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
            long tagStartOffset = card.Length - (long)BinaryPrimitives.ReadUInt32LittleEndian(card[tagOffsetField..]);
            if (tagStartOffset >= MinimumAauTagStart && tagStartOffset <= previewLength - PngChunkTypeBytes && card.Slice((int)tagStartOffset - PngChunkTypeBytes, PngChunkTypeBytes).SequenceEqual("aaUd"u8))
            {
                return (int)tagStartOffset;
            }
        }

        int chunkOffset = PngSignatureBytes;
        while (chunkOffset <= previewLength - PngChunkOverheadBytes)
        {
            uint chunkPayloadBytes = BinaryPrimitives.ReadUInt32BigEndian(card[chunkOffset..]);
            if (chunkPayloadBytes > previewLength - chunkOffset - PngChunkOverheadBytes)
            {
                return -1;
            }
            int chunkTypeOffset = chunkOffset + PngChunkTypeBytes;
            if (card.Slice(chunkTypeOffset, PngChunkTypeBytes).SequenceEqual("aaUd"u8))
            {
                return chunkOffset + PngChunkHeaderBytes;
            }
            chunkOffset += (int)chunkPayloadBytes + PngChunkOverheadBytes;
        }

        return -1;
    }
}
