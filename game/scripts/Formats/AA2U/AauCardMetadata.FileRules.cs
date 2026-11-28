using System.Buffers.Binary;
using System.Text;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private readonly record struct FileRuleBlock(int Start, int End);

    private readonly record struct ArchiveRulePath(string Archive, string Member);

    private readonly Dictionary<AauFileOverrideKind, FileRuleBlock> _fileRuleBlocks = [];

    private void TrackFileRules(BinaryReader reader, AauFileOverrideKind kind, int start)
    {
        if (!SkipAppearance)
            _fileRuleBlocks[kind] = new FileRuleBlock(start, (int)reader.BaseStream.Position);
    }

    internal static byte[] RewriteFileRules(byte[] card, AauFileOverrideKind kind, IReadOnlyList<AauFileOverride> rules)
    {
        var preview = RosterCard.PreviewLength(card);
        var original = RosterCard.AauChunk(card.AsSpan(0, preview));
        var parsed = original.IsEmpty ? new AauCardMetadata() : Read(card, preview, false);
        if (parsed is null || rules.Count > MaximumRows)
            throw new InvalidDataException("Could not edit AA2U file rules.");

        var metadata = original.IsEmpty ? NewMetadata() : original[TagPrefixBytes..^TagBytes].ToArray();
        var insert = parsed._parsedEnd == 0 ? metadata.Length : parsed._parsedEnd;
        var block = parsed._fileRuleBlocks.GetValueOrDefault(kind, new FileRuleBlock(insert, insert));

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(metadata.AsSpan(0, block.Start));
        if (rules.Count > 0)
            WriteFileRules(writer, kind, rules);
        writer.Write(metadata.AsSpan(block.End));

        return ReplaceMetadata(card, preview, stream.GetBuffer().AsSpan(0, (int)stream.Length));
    }

    internal static byte[] ReplaceMetadata(byte[] card, int preview, ReadOnlySpan<byte> metadata)
    {
        var original = RosterCard.AauChunk(card.AsSpan(0, preview));
        var tagStart = RosterCard.FindAauTags(card, preview);
        var start = original.IsEmpty ? preview - PngChunkOverheadBytes : tagStart - TagPrefixBytes;
        var after = start + original.Length;
        var chunkLength = metadata.Length + PngChunkOverheadBytes;
        var delta = chunkLength - original.Length;
        var rewritten = new byte[card.Length + delta];
        WriteMetadataChunk(rewritten.AsSpan(start, chunkLength), metadata);
        card.AsSpan(0, start).CopyTo(rewritten);
        card.AsSpan(after).CopyTo(rewritten.AsSpan(after + delta));
        if (RosterCard.ReadAssetFooter(card, preview) is not null)
            RosterCard.UpdateAssetFooterAauOffset(rewritten, start + TagPrefixBytes);

        return rewritten;
    }

    internal static byte[]? CreatorSaveChunk(ReadOnlySpan<byte> chunk, byte[]? existingCard)
    {
        var existingChunk = existingCard is null ? [] : RosterCard.AauChunk(existingCard.AsSpan(0, RosterCard.PreviewLength(existingCard)));
        if (chunk.SequenceEqual(existingChunk))
            return null;

        var metadata = chunk.IsEmpty ? [] : chunk[TagPrefixBytes..^TagBytes];
        var existingMetadata = existingChunk.IsEmpty ? [] : existingChunk[TagPrefixBytes..^TagBytes];
        var appearanceEnd = ReadRecognizedEnd(metadata);
        var existingAppearanceEnd = ReadRecognizedEnd(existingMetadata);
        var existingOpaque = existingMetadata[existingAppearanceEnd..];
        if (metadata[appearanceEnd..].SequenceEqual(existingOpaque))
            return null;

        if (existingAppearanceEnd == 0 && existingMetadata.StartsWith("sreV"u8))
            return existingChunk.ToArray();

        var metadataLength = appearanceEnd + existingOpaque.Length;
        if (metadataLength == 0)
            return [];

        var rewritten = new byte[TagPrefixBytes + metadataLength + TagBytes];
        var payload = rewritten.AsSpan(TagPrefixBytes, metadataLength);
        metadata[..appearanceEnd].CopyTo(payload);
        existingOpaque.CopyTo(payload[appearanceEnd..]);
        WriteMetadataChunk(rewritten, payload);

        return rewritten;
    }

    private static int ReadRecognizedEnd(ReadOnlySpan<byte> metadata)
    {
        if (metadata.IsEmpty)
            return 0;

        using var reader = new BinaryReader(new MemoryStream(metadata.ToArray(), false));
        var parsed = new AauCardMetadata { _moduleReader = new AauModuleReader(reader) };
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

        var chunk = new byte[metadata.Length + PngChunkOverheadBytes];
        WriteMetadataChunk(chunk, metadata);

        return chunk;
    }

    private static void WriteMetadataChunk(Span<byte> chunk, ReadOnlySpan<byte> metadata)
    {
        BinaryPrimitives.WriteInt32BigEndian(chunk, metadata.Length);
        "aaUd"u8.CopyTo(chunk[TagBytes..]);
        metadata.CopyTo(chunk[TagPrefixBytes..]);
        var checksum = RosterCard.AppearanceChecksum(chunk[TagBytes..^TagBytes]);
        BinaryPrimitives.WriteUInt32LittleEndian(chunk[^TagBytes..], checksum);
    }

    internal static byte[] NewMetadata()
    {
        var version = new byte[VersionTagBytes];
        "sreV"u8.CopyTo(version);
        BinaryPrimitives.WriteInt32LittleEndian(version.AsSpan(TagBytes), SupportedVersion);

        return version;
    }

    private static void WriteFileRules(BinaryWriter writer, AauFileOverrideKind kind, IReadOnlyList<AauFileOverride> rules)
    {
        var tag = kind switch
        {
            AauFileOverrideKind.ArchiveReplacement => "TvOA"u8,
            AauFileOverrideKind.TextureReplacement => "TrvO"u8,
            AauFileOverrideKind.ObjectReplacement => "rvOO"u8,
            AauFileOverrideKind.ArchiveRedirect => "rdRA"u8,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        writer.Write(tag);
        writer.Write(rules.Count);
        foreach (var rule in rules)
            switch (kind)
            {
                case AauFileOverrideKind.ArchiveReplacement:
                    WriteArchivePath(writer, rule.InputPath);
                    WriteAauText(writer, rule.OutputPath);
                    break;
                case AauFileOverrideKind.ArchiveRedirect:
                    WriteArchivePath(writer, rule.InputPath);
                    WriteArchivePath(writer, rule.OutputPath);
                    break;
                case AauFileOverrideKind.TextureReplacement:
                case AauFileOverrideKind.ObjectReplacement:
                    WriteAauText(writer, rule.InputPath);
                    WriteAauText(writer, rule.OutputPath);
                    break;
            }
    }

    private static void WriteArchivePath(BinaryWriter writer, string text)
    {
        var path = SplitArchivePath(text);
        WriteAauText(writer, path.Archive);
        WriteAauText(writer, path.Member);
    }

    private static ArchiveRulePath SplitArchivePath(string text)
    {
        var separator = text.LastIndexOf('/');

        return separator < 0 ? new ArchiveRulePath("", text) : new ArchiveRulePath(text[..separator], text[(separator + 1)..]);
    }

    private static void WriteAauText(BinaryWriter writer, string text)
    {
        var bytes = Encoding.Unicode.GetBytes(text);
        writer.Write(text.Length);
        writer.Write(bytes);
    }
}
