using System.Buffers.Binary;
using System.Text;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private AauFileOverrideKind? _editedFileKind;
    private List<TagRange>? _fileRuleBlocks;

    private void TrackFileRules(BinaryReader reader, AauFileOverrideKind kind, int start)
    {
        if (kind == _editedFileKind && !SkipAppearance)
            (_fileRuleBlocks ??= []).Add(new TagRange(start, (int)reader.BaseStream.Position));
    }

    internal static byte[] RewriteFileRules(byte[] card, AauFileOverrideKind kind, IReadOnlyList<AauFileOverride> rules)
    {
        int preview = RosterCard.PreviewLength(card);
        ReadOnlyMemory<byte> original = RosterCard.AauChunkMemory(card, preview);
        var edit = new AauCardMetadata { _editedFileKind = kind };
        AauCardMetadata? parsed = original.IsEmpty ? edit : ReadCard(card, preview, AssetLoadingMode.Skip, edit);

        if (parsed is null || (!original.IsEmpty && parsed._assetVersion is not (LegacyModuleVersion or SupportedVersion)))
            throw new InvalidDataException("Could not edit AA2U file rules.");

        ReadOnlyMemory<byte> metadata = original.IsEmpty ? NewMetadata() : original[TagPrefixBytes..^TagBytes];
        ReadOnlyMemory<byte> rewritten = parsed.ReplaceRuleBlocks(metadata, kind, rules);

        return ReplaceMetadata(card, preview, rewritten.Span);
    }

    private ReadOnlyMemory<byte> ReplaceRuleBlocks(ReadOnlyMemory<byte> metadata, AauFileOverrideKind kind, IReadOnlyList<AauFileOverride> rules)
    {
        if (rules.Count > MaximumRows)
            throw new InvalidDataException("Too many AA2U file overrides.");

        int insert = _fileRuleBlocks?[0].Start ?? (_parsedEnd == 0 ? metadata.Length : _parsedEnd);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(metadata.Span[..insert]);

        if (rules.Count > 0)
            WriteFileRules(writer, kind, rules);

        int copied = insert;

        if (_fileRuleBlocks is not null)
            foreach (TagRange block in _fileRuleBlocks)
            {
                writer.Write(metadata.Span[copied..block.Start]);
                copied = block.End;
            }

        writer.Write(metadata.Span[copied..]);

        return stream.GetBuffer().AsMemory(0, (int)stream.Length);
    }

    internal static byte[] ReplaceMetadata(byte[] card, int preview, ReadOnlySpan<byte> metadata)
    {
        ReadOnlySpan<byte> original = RosterCard.AauChunk(card.AsSpan(0, preview));
        int start = original.IsEmpty ? preview - PngChunkOverheadBytes : RosterCard.FindAauTags(card, preview) - TagPrefixBytes;
        int after = start + original.Length;
        int chunkLength = metadata.Length + PngChunkOverheadBytes;
        int delta = chunkLength - original.Length;
        var rewritten = new byte[card.Length + delta];
        WriteMetadataChunk(rewritten.AsSpan(start, chunkLength), metadata);
        card.AsSpan(0, start).CopyTo(rewritten);
        card.AsSpan(after).CopyTo(rewritten.AsSpan(after + delta));

        if (RosterCard.ReadAssetFooter(card, preview) is not null)
            RosterCard.UpdateAssetFooterAauOffset(rewritten, start + TagPrefixBytes);

        return rewritten;
    }

    internal static byte[]? CreatorSaveChunk(ReadOnlyMemory<byte> chunk, byte[]? existingCard)
    {
        ReadOnlyMemory<byte> existingChunk = existingCard is null ? default : RosterCard.AauChunkMemory(existingCard, RosterCard.PreviewLength(existingCard));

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
        var parsed = new AauCardMetadata { _moduleReader = new AauModuleReader(reader, true) };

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
        uint checksum = RosterCard.PngChecksum(chunk[TagBytes..^TagBytes]);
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
        ReadOnlySpan<byte> tag = kind switch
        {
            AauFileOverrideKind.ArchiveReplacement => "TvOA"u8,
            AauFileOverrideKind.TextureReplacement => "TrvO"u8,
            AauFileOverrideKind.ObjectReplacement => "rvOO"u8,
            AauFileOverrideKind.ArchiveRedirect => "rdRA"u8,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        writer.Write(tag);
        writer.Write(rules.Count);

        foreach (AauFileOverride rule in rules)
        {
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
    }

    private static void WriteArchivePath(BinaryWriter writer, string text)
    {
        ArchiveRulePath path = SplitArchivePath(text);
        WriteAauText(writer, path.Archive);
        WriteAauText(writer, path.Member);
    }

    private static ArchiveRulePath SplitArchivePath(string text)
    {
        int separator = text.LastIndexOf('/');

        return separator < 0 ? new ArchiveRulePath("", text) : new ArchiveRulePath(text[..separator], text[(separator + 1)..]);
    }

    private static void WriteAauText(BinaryWriter writer, string text)
    {
        byte[] bytes = Encoding.Unicode.GetBytes(text);
        writer.Write(text.Length);
        writer.Write(bytes);
    }

    private readonly record struct ArchiveRulePath(string Archive, string Member);
}