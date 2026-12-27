using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private List<NamedTextureBlock>? _namedTextureBlocks;

    private void ReadNamedTexture(BinaryReader reader, MetadataTag tag, int start)
    {
        string texture = ReadAppearanceText(reader);

        if (SkipAppearance)
            return;

        switch (tag)
        {
            case MetadataTag.HrHl:
                HairHighlight = texture.Replace('\\', '/');

                if (HairHighlight.Length > 0)
                    _assetReferences.Add(NormalizeAssetPath($"{CardModelOverrides.HairHighlightDirectory}/{HairHighlight}"));

                break;
            case MetadataTag.EtLN:
                LeftEye = texture;
                ReferenceAsset(BlobKind.Eye, texture);

                break;
            case MetadataTag.EtRN:
                RightEye = texture;
                ReferenceAsset(BlobKind.Eye, texture);

                break;
            case MetadataTag.EhXN:
                EyeHighlight = texture;
                ReferenceAsset(BlobKind.Highlight, texture);

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(tag));
        }

        _namedTextureBlocks?.Add(new NamedTextureBlock(tag, start, (int)reader.BaseStream.Position));
    }

    internal static byte[] WriteNamedTextures(ReadOnlyMemory<byte> originalChunk, AauEyeEdits? eyes, string? hairHighlight)
    {
        ReadOnlyMemory<byte> metadata = originalChunk.IsEmpty ? NewMetadata() : originalChunk[TagPrefixBytes..^TagBytes];

        var parsed = new AauCardMetadata
        {
            _namedTextureBlocks = []
        };

        parsed.ReadMetadata(metadata);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        var copied = 0;

        foreach (NamedTextureBlock block in parsed._namedTextureBlocks)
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

    internal static AauCardMetadata? AddReferencedAssetPaths(ReadOnlyMemory<byte> chunk, IReadOnlyList<string> nativeEyes, CardAssetReferences references)
    {
        if (chunk.IsEmpty)
        {
            references.Paths.UnionWith(nativeEyes);

            return null;
        }

        var parsed = new AauCardMetadata
        {
            _optionalTanComponents = references.TanComponents
        };

        using var reader = new BinaryReader(BinaryFormat.Open(chunk[TagPrefixBytes..^TagBytes]));

        try
        {
            parsed.ReadTags(reader);
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            references.Paths.UnionWith(nativeEyes);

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

    private readonly record struct NamedTextureBlock(MetadataTag Tag, int Start, int End);

    internal readonly record struct CardAssetReferences(HashSet<string> Paths, HashSet<string> TanComponents);
}