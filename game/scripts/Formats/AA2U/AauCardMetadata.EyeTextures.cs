using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private readonly record struct EyeTextureBlock(ExternalTextureKind Kind, int Start, int End);

    private readonly List<EyeTextureBlock> _eyeTextureBlocks = [];

    internal static byte[] WriteEyeTextures(ReadOnlySpan<byte> originalChunk, AauEyeEdits edits)
    {
        byte[] metadata = originalChunk.IsEmpty ? NewMetadata() : originalChunk[TagPrefixBytes..^TagBytes].ToArray();
        var parsed = ReadMetadata(metadata);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        int copied = 0;
        foreach (var block in parsed._eyeTextureBlocks)
        {
            if (edits.Texture(block.Kind) is null)
                continue;

            writer.Write(metadata.AsSpan(copied, block.Start - copied));
            copied = block.End;
        }

        writer.Write(metadata.AsSpan(copied, parsed._appearanceEnd - copied));
        WriteEyeTexture(writer, "NLtE"u8, edits.LeftIris);
        WriteEyeTexture(writer, "NRtE"u8, edits.RightIris);
        WriteEyeTexture(writer, "NXhE"u8, edits.Highlight);
        writer.Write(metadata.AsSpan(parsed._appearanceEnd));
        int metadataLength = (int)stream.Length;
        if (metadataLength == VersionTagBytes)
            return [];

        byte[] chunk = new byte[metadataLength + PngChunkOverheadBytes];
        WriteMetadataChunk(chunk, stream.GetBuffer().AsSpan(0, metadataLength));

        return chunk;
    }

    internal static IReadOnlyList<string> ReadReferencedAssetPaths(ReadOnlySpan<byte> chunk)
    {
        return chunk.IsEmpty ? [] : ReadMetadata(chunk[TagPrefixBytes..^TagBytes].ToArray())._assetReferences.ToArray();
    }

    private static AauCardMetadata ReadMetadata(byte[] metadata)
    {
        using var reader = new BinaryReader(new MemoryStream(metadata, writable: false));
        var parsed = new AauCardMetadata();
        parsed.ReadTags(reader);
        if (parsed._assetVersion != SupportedVersion)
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
