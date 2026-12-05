using System.Buffers.Binary;
using System.Text;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private readonly record struct ArchiveRulePath(string Archive, string Member);

    private AauFileOverrideKind? _editedFileKind;
    private List<TagRange>? _fileRuleBlocks;

    private void TrackFileRules(BinaryReader reader, AauFileOverrideKind kind, int start)
    {
        if (kind == _editedFileKind && !SkipAppearance)
            (_fileRuleBlocks ??= []).Add(new(start, (int)reader.BaseStream.Position));
    }

    internal static byte[] RewriteFileRules(byte[] card, AauFileOverrideKind kind, IReadOnlyList<AauFileOverride> rules)
    {
        var preview = RosterCard.PreviewLength(card);
        var original = RosterCard.AauChunkMemory(card, preview);
        var edit = new AauCardMetadata { _editedFileKind = kind };
        var parsed = original.IsEmpty ? edit : ReadCard(card, preview, false, edit);
        if (parsed is null || !original.IsEmpty && parsed._assetVersion is not (LegacyModuleVersion or SupportedVersion))
            throw new InvalidDataException("Could not edit AA2U file rules.");

        var metadata = original.IsEmpty ? NewMetadata() : original[TagPrefixBytes..^TagBytes];
        var rewritten = parsed.ReplaceRuleBlocks(metadata, kind, rules);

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
            foreach (var block in _fileRuleBlocks)
            {
                writer.Write(metadata.Span[copied..block.Start]);
                copied = block.End;
            }
        writer.Write(metadata.Span[copied..]);

        return stream.GetBuffer().AsMemory(0, (int)stream.Length);
    }

    internal static byte[] ReplaceMetadata(byte[] card, int preview, ReadOnlySpan<byte> metadata)
    {
        var original = RosterCard.AauChunk(card.AsSpan(0, preview));
        var start = original.IsEmpty ? preview - PngChunkOverheadBytes : RosterCard.FindAauTags(card, preview) - TagPrefixBytes;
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

    internal static byte[]? CreatorSaveChunk(ReadOnlyMemory<byte> chunk, byte[]? existingCard)
    {
        ReadOnlyMemory<byte> existingChunk = existingCard is null ? default : RosterCard.AauChunkMemory(existingCard, RosterCard.PreviewLength(existingCard));
        if (chunk.Span.SequenceEqual(existingChunk.Span))
            return null;

        var metadata = chunk.IsEmpty ? default : chunk[TagPrefixBytes..^TagBytes];
        var existingMetadata = existingChunk.IsEmpty ? default : existingChunk[TagPrefixBytes..^TagBytes];
        var appearanceEnd = ReadRecognizedEnd(metadata);
        var existingAppearanceEnd = ReadRecognizedEnd(existingMetadata);
        var existingOpaque = existingMetadata.Span[existingAppearanceEnd..];
        if (metadata.Span[appearanceEnd..].SequenceEqual(existingOpaque))
            return null;

        if (existingAppearanceEnd == 0 && existingMetadata.Span.StartsWith("sreV"u8))
            return existingChunk.ToArray();

        var metadataLength = appearanceEnd + existingOpaque.Length;
        if (metadataLength == 0)
            return [];

        var rewritten = new byte[TagPrefixBytes + metadataLength + TagBytes];
        var payload = rewritten.AsSpan(TagPrefixBytes, metadataLength);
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
        var parsed = new AauCardMetadata { _moduleReader = new AauModuleReader(reader, discardPrograms: true) };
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

    internal static byte[] MigrateFileRules(ReadOnlyMemory<byte> chunk, List<AauFileOverride> legacy)
    {
        ReadOnlyMemory<byte> metadata = chunk.IsEmpty ? NewMetadata() : chunk[TagPrefixBytes..^TagBytes];
        int contentStart = EndOfBlobList(metadata.Span, allowLegacy: true);
        int version = BinaryPrimitives.ReadInt32LittleEndian(metadata.Span[TagBytes..]);
        var styles = chunk.IsEmpty ? null : ReadStyleLayout(chunk) ?? throw new InvalidDataException("Could not migrate file overrides for this card's AA2U styles.");
        var kinds = legacy.ToLookup(static rule => rule.Kind);
        using var output = new MemoryStream();
        using var writer = new BinaryWriter(output);
        int copied = 0;
        if (styles is null)
            MergeStyle(contentStart, metadata.Length);
        else
            foreach (var style in styles.Records)
                MergeStyle(style.Start < 0 ? contentStart : style.Start + TagBytes + StyleNameBytes, style.End);

        writer.Write(metadata.Span[copied..]);

        return CreateMetadataChunk(output.GetBuffer().AsSpan(0, (int)output.Length));

        void MergeStyle(int start, int end)
        {
            writer.Write(metadata.Span[copied..start]);
            var contents = metadata[start..end];
            foreach (var group in kinds)
            {
                var parsed = new AauCardMetadata { _assetVersion = version, _editedFileKind = group.Key };
                using var reader = new BinaryReader(BinaryFormat.Open(contents));
                parsed.ReadTags(reader);
                var merged = group.ToList();
                foreach (var rule in parsed.ImportedFileOverrides)
                    if (rule.Kind == group.Key)
                        merged.Add(rule);
                contents = parsed.ReplaceRuleBlocks(contents, group.Key, merged);
            }
            writer.Write(contents.Span);
            copied = end;
        }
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
