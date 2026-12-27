using System.Buffers.Binary;
using System.IO.Hashing;
using AAReborn.Formats.Images;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Formats.AA2U.Cards;

internal sealed partial class AauCardMetadata
{
    private const int VersionTagBytes = 2 * sizeof(int);

    internal static byte[] ReplaceMetadata(byte[] card, int preview, ReadOnlySpan<byte> metadata)
    {
        ReadOnlySpan<byte> original = AauCardEnvelope.AauChunk(card.AsSpan(0, preview));
        int start = original.IsEmpty ? preview - PngFormat.ChunkOverheadBytes : AauCardEnvelope.FindAauTags(card, preview) - TagPrefixBytes;
        int after = start + original.Length;
        int chunkLength = metadata.Length + PngFormat.ChunkOverheadBytes;
        int delta = chunkLength - original.Length;
        var rewritten = new byte[card.Length + delta];
        WriteMetadataChunk(rewritten.AsSpan(start, chunkLength), metadata);
        card.AsSpan(0, start).CopyTo(rewritten);
        card.AsSpan(after).CopyTo(rewritten.AsSpan(after + delta));

        if (AauCardEnvelope.ReadAssetFooter(card, preview) is not null)
            AauCardEnvelope.UpdateAssetFooterAauOffset(rewritten, start + TagPrefixBytes);

        return rewritten;
    }

    internal static byte[]? CreatorSaveChunk(ReadOnlyMemory<byte> chunk, byte[]? existingCard)
    {
        ReadOnlyMemory<byte> existingChunk = existingCard is null ? default : AauCardEnvelope.AauChunkMemory(existingCard, RosterCard.PreviewLength(existingCard));

        if (chunk.Span.SequenceEqual(existingChunk.Span))
            return null;

        ReadOnlyMemory<byte> metadata = chunk.IsEmpty ? default : chunk[TagPrefixBytes..^TagBytes];
        ReadOnlyMemory<byte> existingMetadata = existingChunk.IsEmpty ? default : existingChunk[TagPrefixBytes..^TagBytes];
        int appearanceEnd = ReadRecognizedEnd(metadata);
        int existingAppearanceEnd = ReadRecognizedEnd(existingMetadata);
        ReadOnlySpan<byte> existingOpaque = existingMetadata.Span[existingAppearanceEnd..];

        if (metadata.Span[appearanceEnd..].SequenceEqual(existingOpaque))
            return null;

        if (existingAppearanceEnd == 0 && existingMetadata.Span.StartsWith("sreV"u8))
            return existingChunk.ToArray();

        int metadataLength = appearanceEnd + existingOpaque.Length;

        if (metadataLength == 0)
            return [];

        var rewritten = new byte[TagPrefixBytes + metadataLength + TagBytes];
        Span<byte> payload = rewritten.AsSpan(TagPrefixBytes, metadataLength);
        metadata.Span[..appearanceEnd].CopyTo(payload);
        existingOpaque.CopyTo(payload[appearanceEnd..]);
        WriteMetadataChunk(rewritten, payload);

        return rewritten;
    }

    private static int ReadRecognizedEnd(ReadOnlyMemory<byte> metadata)
    {
        if (metadata.IsEmpty)
            return 0;

        using var reader = new BinaryReader(BinaryFormat.Open(metadata));

        var parsed = new AauCardMetadata
        {
            _moduleReader = new AauModuleReader(reader, true)
        };

        try
        {
            parsed.ReadTags(reader);
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            // Keep the unread tail opaque.
        }

        return parsed._parsedEnd;
    }

    private static byte[] CreateMetadataChunk(ReadOnlySpan<byte> metadata)
    {
        if (metadata.Length == VersionTagBytes)
            return [];

        var chunk = new byte[metadata.Length + PngFormat.ChunkOverheadBytes];
        WriteMetadataChunk(chunk, metadata);

        return chunk;
    }

    private static void WriteMetadataChunk(Span<byte> chunk, ReadOnlySpan<byte> metadata)
    {
        BinaryPrimitives.WriteInt32BigEndian(chunk, metadata.Length);
        "aaUd"u8.CopyTo(chunk[TagBytes..]);
        metadata.CopyTo(chunk[TagPrefixBytes..]);
        uint checksum = Crc32.HashToUInt32(chunk[TagBytes..^TagBytes]);
        BinaryPrimitives.WriteUInt32LittleEndian(chunk[^TagBytes..], checksum);
    }

    internal static byte[] NewMetadata()
    {
        var version = new byte[VersionTagBytes];
        "sreV"u8.CopyTo(version);
        BinaryPrimitives.WriteInt32LittleEndian(version.AsSpan(TagBytes), SupportedVersion);

        return version;
    }
}