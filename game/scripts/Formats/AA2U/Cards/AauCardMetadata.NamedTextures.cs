using AAReborn.Characters.Appearance.Overrides;

namespace AAReborn.Formats.AA2U.Cards;

internal sealed partial class AauCardMetadata
{
    private List<NamedTextureBlock>? _namedTextureBlocks;

    internal string HairHighlight { get; private set; } = "";
    internal string LeftEye { get; private set; } = "";
    internal string RightEye { get; private set; } = "";
    internal string EyeHighlight { get; private set; } = "";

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
                    _assetReferences.Add(NormalizeAssetPath($"{HairHighlightDirectory}/{HairHighlight}"));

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

    private static void WriteNamedTexture(BinaryWriter writer, ReadOnlySpan<byte> tag, string? name)
    {
        if (string.IsNullOrEmpty(name))
            return;

        writer.Write(tag);
        WriteAauText(writer, name);
    }

    private readonly record struct NamedTextureBlock(MetadataTag Tag, int Start, int End);
}