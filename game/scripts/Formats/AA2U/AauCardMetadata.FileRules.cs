using System.Buffers.Binary;
using System.Text;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private readonly record struct FileRuleBlock(int Start, int End);
    private readonly record struct FileRuleGroup(int Style, AauFileOverrideKind Kind);
    private readonly record struct ArchiveRulePath(string Archive, string Member);
    private readonly Dictionary<FileRuleGroup, FileRuleBlock> _fileRuleBlocks = [];

    private void TrackFileRules(
        BinaryReader reader,
        int style,
        AauFileOverrideKind kind,
        int start)
    {
        _fileRuleBlocks[new FileRuleGroup(style, kind)] = new(start, (int)reader.BaseStream.Position);
    }

    internal static byte[] RewriteFileRules(
        byte[] card,
        int style,
        AauFileOverrideKind kind,
        IReadOnlyList<AauFileOverride> rules)
    {
        int preview = RosterCard.PreviewLength(card);
        var original = RosterCard.AauChunk(card.AsSpan(0, preview));
        var parsed = original.IsEmpty ? new AauCardMetadata() : ReadStyle(card, preview, style, loadAssets: false);
        if (parsed is null || style < 0 || style >= parsed.Styles.Count || rules.Count > MaximumRows)
            throw new InvalidDataException("Could not edit AA2U file rules.");

        byte[] metadata = original.IsEmpty ? NewMetadata() : original[TagPrefixBytes..^TagBytes].ToArray();
        int insert = parsed._styleInsertionOffsets.GetValueOrDefault(style, metadata.Length);
        var group = new FileRuleGroup(style, kind);
        var block = parsed._fileRuleBlocks.GetValueOrDefault(group, new(insert, insert));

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
        int tagStart = RosterCard.FindAauTags(card, preview);
        int start = original.IsEmpty ? preview - PngChunkOverheadBytes : tagStart - TagPrefixBytes;
        int after = start + original.Length;
        int chunkLength = metadata.Length + PngChunkOverheadBytes;
        int delta = chunkLength - original.Length;
        byte[] rewritten = new byte[card.Length + delta];
        WriteMetadataChunk(rewritten.AsSpan(start, chunkLength), metadata);
        card.AsSpan(0, start).CopyTo(rewritten);
        card.AsSpan(after).CopyTo(rewritten.AsSpan(after + delta));
        if (RosterCard.ReadAssetFooter(card, preview) is not null)
        {
            RosterCard.UpdateAssetFooterAauOffset(rewritten, start + TagPrefixBytes);
        }

        return rewritten;
    }

    internal static byte[]? CreatorSaveChunk(ReadOnlySpan<byte> chunk, byte[]? existingCard)
    {
        ReadOnlySpan<byte> existingChunk = existingCard is null ? [] : RosterCard.AauChunk(existingCard.AsSpan(0, RosterCard.PreviewLength(existingCard)));
        if (chunk.SequenceEqual(existingChunk))
            return null;

        ReadOnlySpan<byte> metadata = chunk.IsEmpty ? [] : chunk[TagPrefixBytes..^TagBytes];
        ReadOnlySpan<byte> existingMetadata = existingChunk.IsEmpty ? [] : existingChunk[TagPrefixBytes..^TagBytes];
        int appearanceEnd = ReadAppearanceEnd(metadata);
        int existingAppearanceEnd = ReadAppearanceEnd(existingMetadata);
        ReadOnlySpan<byte> existingOpaque = existingMetadata[existingAppearanceEnd..];
        if (metadata[appearanceEnd..].SequenceEqual(existingOpaque))
            return null;

        if (existingAppearanceEnd == 0 && existingMetadata.StartsWith("sreV"u8))
            return existingChunk.ToArray();

        int metadataLength = appearanceEnd + existingOpaque.Length;
        if (metadataLength == 0)
            return [];

        byte[] rewritten = new byte[TagPrefixBytes + metadataLength + TagBytes];
        var payload = rewritten.AsSpan(TagPrefixBytes, metadataLength);
        metadata[..appearanceEnd].CopyTo(payload);
        existingOpaque.CopyTo(payload[appearanceEnd..]);
        WriteMetadataChunk(rewritten, payload);

        return rewritten;
    }

    private static int ReadAppearanceEnd(ReadOnlySpan<byte> metadata)
    {
        if (metadata.IsEmpty)
            return 0;

        var parsed = new AauCardMetadata();
        using var stream = new MemoryStream(metadata.ToArray(), writable: false);
        using var reader = new BinaryReader(stream);
        try
        {
            parsed.ReadTags(reader, 0);
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            // Only the successfully read prefix can be carried into a new card.
        }

        return parsed._styleInsertionOffsets.Values.DefaultIfEmpty().Max();
    }

    private static void WriteMetadataChunk(Span<byte> chunk, ReadOnlySpan<byte> metadata)
    {
        BinaryPrimitives.WriteInt32BigEndian(chunk, metadata.Length);
        "aaUd"u8.CopyTo(chunk[TagBytes..]);
        metadata.CopyTo(chunk[TagPrefixBytes..]);
        uint checksum = RosterCard.AppearanceChecksum(chunk[TagBytes..^TagBytes]);
        BinaryPrimitives.WriteUInt32LittleEndian(chunk[^TagBytes..], checksum);
    }

    internal static byte[] NewMetadata()
    {
        byte[] version = new byte[VersionTagBytes];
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
        foreach (var rule in rules)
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
        var path = SplitArchivePath(text);
        WriteAauText(writer, path.Archive);
        WriteAauText(writer, path.Member);
    }

    private static ArchiveRulePath SplitArchivePath(string text)
    {
        int separator = text.LastIndexOf('/');

        return separator < 0 ? new("", text) : new(text[..separator], text[(separator + 1)..]);
    }

    private static void WriteAauText(BinaryWriter writer, string text)
    {
        byte[] bytes = Encoding.Unicode.GetBytes(text);
        writer.Write(text.Length);
        writer.Write(bytes);
    }
}
