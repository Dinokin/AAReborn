using AAReborn.Characters.Appearance;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private readonly record struct NamedTextureBlock(MetadataTag Tag, int Start, int End);

    private List<NamedTextureBlock>? _namedTextureBlocks;

    private void ReadNamedTexture(BinaryReader reader, MetadataTag tag, int start)
    {
        var texture = ReadAppearanceText(reader);
        if (SkipAppearance)
            return;

        switch (tag)
        {
            case MetadataTag.HrHl:
                _hairHighlight = texture.Replace('\\', '/');
                if (_hairHighlight.Length > 0)
                    _assetReferences.Add(NormalizeAssetPath($"{CardModelOverrides.HairHighlightDirectory}/{_hairHighlight}"));
                break;
            case MetadataTag.EtLN:
                _leftEye = texture;
                ReferenceAsset(BlobKind.Eye, texture);
                break;
            case MetadataTag.EtRN:
                _rightEye = texture;
                ReferenceAsset(BlobKind.Eye, texture);
                break;
            case MetadataTag.EhXN:
                _eyeHighlight = texture;
                ReferenceAsset(BlobKind.Highlight, texture);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(tag));
        }

        _namedTextureBlocks?.Add(new(tag, start, (int)reader.BaseStream.Position));
    }

    internal static byte[] WriteNamedTextures(ReadOnlyMemory<byte> originalChunk, AauEyeEdits? eyes, string? hairHighlight)
    {
        var metadata = originalChunk.IsEmpty ? NewMetadata() : originalChunk[TagPrefixBytes..^TagBytes];
        var parsed = new AauCardMetadata { _namedTextureBlocks = [] };
        parsed.ReadMetadata(metadata);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        var copied = 0;
        foreach (var block in parsed._namedTextureBlocks)
        {
            string? edited = block.Tag switch
            {
                MetadataTag.HrHl => hairHighlight,
                MetadataTag.EtLN => eyes?.LeftIris,
                MetadataTag.EtRN => eyes?.RightIris,
                MetadataTag.EhXN => eyes?.Highlight,
                _ => throw new InvalidDataException("Unknown named texture tag.")
            };
            if (edited is null)
                continue;

            writer.Write(metadata.Span.Slice(copied, block.Start - copied));
            copied = block.End;
        }

        writer.Write(metadata.Span.Slice(copied, parsed._parsedEnd - copied));
        WriteNamedTexture(writer, "lHrH"u8, hairHighlight?.Replace('/', '\\'));
        WriteNamedTexture(writer, "NLtE"u8, eyes?.LeftIris);
        WriteNamedTexture(writer, "NRtE"u8, eyes?.RightIris);
        WriteNamedTexture(writer, "NXhE"u8, eyes?.Highlight);
        writer.Write(metadata.Span.Slice(parsed._parsedEnd));

        return CreateMetadataChunk(stream.GetBuffer().AsSpan(0, (int)stream.Length));
    }

    internal readonly record struct CardAssetReferences(HashSet<string> Paths, HashSet<string> TanComponents, HashSet<string>? RemovedDecals);

    internal static AauCardMetadata? AddReferencedAssetPaths(ReadOnlyMemory<byte> chunk, IReadOnlyList<string> nativeEyes, CardAssetReferences references)
    {
        if (chunk.IsEmpty)
        {
            references.Paths.UnionWith(nativeEyes);
            return null;
        }

        var parsed = new AauCardMetadata { _optionalTanComponents = references.TanComponents, _omittedBlobReferences = references.RemovedDecals };
        using var reader = new BinaryReader(BinaryFormat.Open(chunk[TagPrefixBytes..^TagBytes]));
        if (references.RemovedDecals is { Count: > 0 })
            parsed._moduleReader = new(reader, discardPrograms: true);
        try
        {
            parsed.ReadTags(reader);
            if (parsed._parsedEnd < reader.BaseStream.Length)
                references.RemovedDecals?.Clear();
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            references.Paths.UnionWith(nativeEyes);
            references.RemovedDecals?.Clear();
            return null;
        }
        foreach (string path in parsed._assetReferences)
            AddPath(path);
        foreach (string path in nativeEyes)
            AddPath(path);

        return parsed;

        void AddPath(string path)
        {
            // Named texture rules already contribute their replacement files to the asset list.
            if (!path.StartsWith("texture/", StringComparison.OrdinalIgnoreCase) || !parsed._textures.ContainsKey(Path.GetFileName(path)))
                references.Paths.Add(path);
        }
    }

    private void ReadMetadata(ReadOnlyMemory<byte> metadata)
    {
        using var reader = new BinaryReader(BinaryFormat.Open(metadata));
        ReadTags(reader);
        if (_assetVersion is not (LegacyModuleVersion or SupportedVersion))
            throw new InvalidDataException("Could not read this card's AA2U appearance metadata.");
    }

    private static void WriteNamedTexture(BinaryWriter writer, ReadOnlySpan<byte> tag, string? name)
    {
        if (string.IsNullOrEmpty(name))
            return;

        writer.Write(tag);
        WriteAauText(writer, name);
    }
}
