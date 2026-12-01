using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private readonly record struct EyeTextureBlock(ExternalTextureKind Kind, int Start, int End);

    private List<EyeTextureBlock>? _eyeTextureBlocks;

    private void ReadEyeTexture(BinaryReader reader, ExternalTextureKind kind, int start)
    {
        var texture = ReadAppearanceText(reader);
        if (SkipAppearance)
            return;

        switch (kind)
        {
            case ExternalTextureKind.LeftEye:
                _leftEye = texture;
                break;
            case ExternalTextureKind.RightEye:
                _rightEye = texture;
                break;
            case ExternalTextureKind.Highlight:
                _eyeHighlight = texture;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }

        _eyeTextureBlocks?.Add(new EyeTextureBlock(kind, start, (int)reader.BaseStream.Position));
        ReferenceAsset(kind == ExternalTextureKind.Highlight ? BlobKind.Highlight : BlobKind.Eye, texture);
    }

    internal static byte[] WriteEyeTextures(ReadOnlyMemory<byte> originalChunk, AauEyeEdits edits)
    {
        var metadata = originalChunk.IsEmpty ? NewMetadata() : originalChunk[TagPrefixBytes..^TagBytes];
        var parsed = new AauCardMetadata { _eyeTextureBlocks = [] };
        parsed.ReadMetadata(metadata);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        var copied = 0;
        foreach (var block in parsed._eyeTextureBlocks)
        {
            if (edits.Texture(block.Kind) is null)
                continue;

            writer.Write(metadata.Span.Slice(copied, block.Start - copied));
            copied = block.End;
        }

        writer.Write(metadata.Span.Slice(copied, parsed._parsedEnd - copied));
        WriteEyeTexture(writer, "NLtE"u8, edits.LeftIris);
        WriteEyeTexture(writer, "NRtE"u8, edits.RightIris);
        WriteEyeTexture(writer, "NXhE"u8, edits.Highlight);
        writer.Write(metadata.Span.Slice(parsed._parsedEnd));
        return CreateMetadataChunk(stream.GetBuffer().AsSpan(0, (int)stream.Length));
    }

    internal static IReadOnlyCollection<string> ReadReferencedAssetPaths(ReadOnlyMemory<byte> chunk)
    {
        if (chunk.IsEmpty)
            return [];

        var parsed = new AauCardMetadata();
        using var reader = new BinaryReader(BinaryFormat.Open(chunk[TagPrefixBytes..^TagBytes]));
        try
        {
            parsed.ReadTags(reader);

            return parsed._assetReferences;
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            return [];
        }
    }

    private void ReadMetadata(ReadOnlyMemory<byte> metadata)
    {
        using var reader = new BinaryReader(BinaryFormat.Open(metadata));
        ReadTags(reader);
        if (_assetVersion is not (LegacyModuleVersion or SupportedVersion))
            throw new InvalidDataException("Could not read this card's AA2U appearance metadata.");
    }

    private static void WriteEyeTexture(BinaryWriter writer, ReadOnlySpan<byte> tag, string? name)
    {
        if (string.IsNullOrEmpty(name))
            return;

        writer.Write(tag);
        WriteAauText(writer, name);
    }
}
