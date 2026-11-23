using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private readonly record struct EyeTextureBlock(int Style, ExternalTextureKind Kind, int Start, int End);

    private readonly List<EyeTextureBlock> _eyeTextureBlocks = [];

    internal static byte[] WriteEyeTextures(ReadOnlySpan<byte> originalChunk, IReadOnlyDictionary<int, AauEyeEdits> edits)
    {
        byte[] metadata = originalChunk.IsEmpty ? NewMetadata() : originalChunk[TagPrefixBytes..^TagBytes].ToArray();
        var parsed = ReadMetadata(metadata);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        int copied = 0;
        foreach (var style in edits.OrderBy(entry => entry.Key))
        {
            if (!parsed._styleInsertionOffsets.TryGetValue(style.Key, out int insertion))
                throw new InvalidDataException("Could not edit this AA2U style's eye textures.");

            foreach (var block in parsed._eyeTextureBlocks)
            {
                if (block.Style != style.Key || style.Value.Texture(block.Kind) is null)
                    continue;

                writer.Write(metadata.AsSpan(copied, block.Start - copied));
                copied = block.End;
            }

            writer.Write(metadata.AsSpan(copied, insertion - copied));
            WriteEyeTexture(writer, "NLtE"u8, style.Value.LeftIris);
            WriteEyeTexture(writer, "NRtE"u8, style.Value.RightIris);
            WriteEyeTexture(writer, "NXhE"u8, style.Value.Highlight);
            copied = insertion;
        }

        writer.Write(metadata.AsSpan(copied));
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
        parsed.ReadTags(reader, 0);
        if (parsed._assetVersion != SupportedVersion)
            throw new InvalidDataException("Could not edit this card's AA2U eye textures.");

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
