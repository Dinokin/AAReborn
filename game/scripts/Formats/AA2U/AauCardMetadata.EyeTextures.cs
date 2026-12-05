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
        WriteNamedTexture(writer, "NLtE"u8, edits.LeftIris);
        WriteNamedTexture(writer, "NRtE"u8, edits.RightIris);
        WriteNamedTexture(writer, "NXhE"u8, edits.Highlight);
        writer.Write(metadata.Span.Slice(parsed._parsedEnd));
        return CreateMetadataChunk(stream.GetBuffer().AsSpan(0, (int)stream.Length));
    }

    internal readonly record struct CardAssetReferences(HashSet<string> Paths, HashSet<string> TanComponents, HashSet<string>? RemovedDecals);

    internal static void AddReferencedAssetPaths(ReadOnlyMemory<byte> chunk, IReadOnlyList<string> nativeEyes, CardAssetReferences references)
    {
        if (chunk.IsEmpty)
        {
            references.Paths.UnionWith(nativeEyes);
            return;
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
            return;
        }
        foreach (string path in parsed._assetReferences)
            AddPath(path);
        foreach (string path in nativeEyes)
            AddPath(path);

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
