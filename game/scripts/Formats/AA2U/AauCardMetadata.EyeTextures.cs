using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private readonly record struct EyeTextureBlock(ExternalTextureKind Kind, int Start, int End);

    private readonly List<EyeTextureBlock> _eyeTextureBlocks = [];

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

        _eyeTextureBlocks.Add(new EyeTextureBlock(kind, start, (int)reader.BaseStream.Position));
        ReferenceAsset(kind == ExternalTextureKind.Highlight ? BlobKind.Highlight : BlobKind.Eye, texture);
    }

    internal static byte[] WriteEyeTextures(ReadOnlySpan<byte> originalChunk, AauEyeEdits edits)
    {
        var metadata = originalChunk.IsEmpty ? NewMetadata() : originalChunk[TagPrefixBytes..^TagBytes].ToArray();
        var parsed = ReadMetadata(metadata);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        var copied = 0;
        foreach (var block in parsed._eyeTextureBlocks)
        {
            if (edits.Texture(block.Kind) is null)
                continue;

            writer.Write(metadata.AsSpan(copied, block.Start - copied));
            copied = block.End;
        }

        writer.Write(metadata.AsSpan(copied, parsed._parsedEnd - copied));
        WriteEyeTexture(writer, "NLtE"u8, edits.LeftIris);
        WriteEyeTexture(writer, "NRtE"u8, edits.RightIris);
        WriteEyeTexture(writer, "NXhE"u8, edits.Highlight);
        writer.Write(metadata.AsSpan(parsed._parsedEnd));
        var metadataLength = (int)stream.Length;
        if (metadataLength == VersionTagBytes)
            return [];

        var chunk = new byte[metadataLength + PngChunkOverheadBytes];
        WriteMetadataChunk(chunk, stream.GetBuffer().AsSpan(0, metadataLength));

        return chunk;
    }

    internal static IReadOnlyList<string> ReadReferencedAssetPaths(ReadOnlySpan<byte> chunk)
    {
        if (chunk.IsEmpty)
            return [];

        var parsed = new AauCardMetadata();
        using var reader = new BinaryReader(new MemoryStream(chunk[TagPrefixBytes..^TagBytes].ToArray(), false));
        try
        {
            parsed.ReadTags(reader);

            return parsed._assetReferences.ToArray();
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            return [];
        }
    }

    private static AauCardMetadata ReadMetadata(byte[] metadata)
    {
        using var reader = new BinaryReader(new MemoryStream(metadata, false));
        var parsed = new AauCardMetadata();
        parsed.ReadTags(reader);
        if (parsed._assetVersion is not (LegacyModuleVersion or SupportedVersion))
            throw new InvalidDataException("Could not read this card's AA2U appearance metadata.");

        return parsed;
    }

    private static void WriteEyeTexture(BinaryWriter writer, ReadOnlySpan<byte> tag, string? name)
    {
        if (string.IsNullOrEmpty(name))
            return;

        writer.Write(tag);
        WriteAauText(writer, name);
    }
}
