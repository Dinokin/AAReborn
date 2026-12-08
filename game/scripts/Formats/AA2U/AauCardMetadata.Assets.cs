using System.Buffers.Binary;
using System.Text;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Textures;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private const int VersionTagBytes = 2 * sizeof(int);
    internal sealed record AssetBlock(byte[] Chunk, byte[] Compressed);
    private readonly HashSet<string> _assetReferences = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string>? _omittedBlobReferences;
    private int _assetVersion;
    private bool _hasInlineAssets;
    private RosterCard.AssetFooter? _assetFooter;

    internal byte[] WithoutEmbeddedAssets(byte[] card)
    {
        if (_assetVersion != SupportedVersion || _hasInlineAssets)
            throw new InvalidDataException("Character card embedded assets could not be externalized.");

        // AAU retains its raw metadata and native card bytes, truncating at the bulk-data offset.
        return _assetFooter is null ? card : card.AsSpan(0, _assetFooter.BlobStart).ToArray();
    }

    internal static AssetBlock BuildAssetBlock(ReadOnlySpan<byte> aauChunk, IReadOnlyCollection<CharacterEmbeddedAsset> assets)
    {
        if (assets.Count == 0)
        {
            return new(aauChunk.ToArray(), []);
        }
        long decodedBytes = assets.Sum(
            asset => (long)asset.Bytes.Length);
        if (assets.Count > MaximumRows || decodedBytes > MaximumDecodedBytes)
        {
            throw new InvalidDataException("Embedded character assets are too large.");
        }

        ReadOnlySpan<byte> existing = aauChunk.IsEmpty ? [] : aauChunk[TagPrefixBytes..^TagBytes];
        int appearanceStart = existing.Length == 0 ? 0 : EndOfBlobList(existing);
        using var metadata = new MemoryStream();
        var payload = new byte[(int)decodedBytes];
        int payloadOffset = 0;
        using var writer = new BinaryWriter(metadata);
        writer.Write(0);
        writer.Write("aaUd"u8);
        writer.Write("sreV"u8);
        writer.Write(SupportedVersion);
        writer.Write("bolB"u8);
        writer.Write(assets.Count);
        foreach (var asset in assets)
        {
            string path = NormalizeAssetPath(asset.Path);
            int separator = path.LastIndexOf('/');
            BlobKind kind = path[..separator].ToLowerInvariant() switch
            {
                "texture/eye" => BlobKind.Eye,
                "texture/hilight" => BlobKind.Highlight,
                _ => BlobKind.Override
            };
            string name = kind == BlobKind.Override ? path[("override/".Length)..] : path[(separator + 1)..];
            name = name.Replace('/', '\\');
            byte[] nameBytes = Encoding.Unicode.GetBytes(name);
            writer.Write((int)kind);
            writer.Write(name.Length);
            writer.Write(nameBytes);
            writer.Write(asset.Bytes.Length);
            asset.Bytes.CopyTo(payload, payloadOffset);
            payloadOffset += asset.Bytes.Length;
        }
        writer.Write(existing[appearanceStart..]);

        int payloadBytes = (int)metadata.Length - TagPrefixBytes;
        var contents = metadata.GetBuffer().AsSpan(0, (int)metadata.Length);
        BinaryPrimitives.WriteInt32BigEndian(contents, payloadBytes);
        uint checksum = RosterCard.AppearanceChecksum(contents[TagBytes..]);
        writer.Write(checksum);

        byte[] compressed = Godot.GD.Compress(payload, Godot.FileAccess.CompressionMode.Zstd);
        if (compressed.Length == 0)
        {
            throw new InvalidDataException("Could not compress embedded character assets.");
        }

        return new(metadata.ToArray(), compressed);
    }

    internal static byte[] RemoveBlobPaths(byte[] chunk, HashSet<string> paths)
    {
        if (chunk.Length == 0)
            return chunk;

        var metadata = chunk.AsMemory(TagPrefixBytes, chunk.Length - PngChunkOverheadBytes);
        if (metadata.Length < VersionTagBytes + TagBytes || !metadata.Span[VersionTagBytes..].StartsWith("bolB"u8))
            return chunk;

        using var reader = new BinaryReader(BinaryFormat.Open(metadata));
        reader.BaseStream.Position = VersionTagBytes + TagBytes;
        int count = ReadCount(reader);
        using var retained = new MemoryStream();
        retained.Write(metadata.Span[..(int)reader.BaseStream.Position]);
        int retainedCount = 0;
        for (int index = 0; index < count; index++)
        {
            int start = (int)reader.BaseStream.Position;
            var kind = (BlobKind)reader.ReadInt32();
            string name = ReadText(reader, skip: false);
            reader.ReadUInt32();
            if (paths.Contains(AssetPath(kind, name)))
                continue;

            retained.Write(metadata.Span[start..(int)reader.BaseStream.Position]);
            retainedCount++;
        }
        if (retainedCount == count)
            return chunk;

        retained.Write(metadata.Span[(int)reader.BaseStream.Position..]);
        var payload = retained.GetBuffer().AsSpan(0, (int)retained.Length);
        BinaryPrimitives.WriteInt32LittleEndian(payload[(VersionTagBytes + TagBytes)..], retainedCount);

        return CreateMetadataChunk(payload);
    }

    private static int EndOfBlobList(ReadOnlySpan<byte> payload, bool allowLegacy = false)
    {
        if (payload.Length < VersionTagBytes || !payload.StartsWith("sreV"u8))
            throw new InvalidDataException("Could not read the AAU metadata header.");

        int version = BinaryPrimitives.ReadInt32LittleEndian(payload[TagBytes..]);
        if (version != SupportedVersion && (!allowLegacy || version != LegacyModuleVersion))
            throw new InvalidDataException("The AAU metadata cannot be rewritten with embedded assets.");
        if (!payload[VersionTagBytes..].StartsWith("bolB"u8))
        {
            return VersionTagBytes;
        }

        var remaining = payload[(VersionTagBytes + TagBytes)..];
        int count = ReadBoundedCount(ref remaining, MaximumRows);
        for (int index = 0; index < count; index++)
        {
            Advance(ref remaining, sizeof(int));
            int length = ReadBoundedCount(ref remaining, MaximumTextCharacters);
            Advance(ref remaining, length * sizeof(char));
            Advance(ref remaining, sizeof(uint));
        }

        return payload.Length - remaining.Length;
    }

    private static int ReadBoundedCount(ref ReadOnlySpan<byte> remaining, int maximum)
    {
        var field = remaining;
        Advance(ref remaining, sizeof(int));
        int count = BinaryPrimitives.ReadInt32LittleEndian(field);

        return count >= 0 && count <= maximum ? count : throw new InvalidDataException("Invalid card appearance count.");
    }

    private static void Advance(ref ReadOnlySpan<byte> remaining, int length)
    {
        if (length > remaining.Length)
            throw new EndOfStreamException();

        remaining = remaining[length..];
    }

    internal static string NormalizeAssetPath(string path)
    {
        string normalized = path.Replace('\\', '/');
        string[] parts = normalized.Split('/');
        if (parts.Any(
            part => part.Length == 0 || part is "." or ".." || part.EndsWith('.') || part.EndsWith(' ') || part.Any(char.IsControl) || part.AsSpan().IndexOfAny("\0:*?\"<>|") >= 0))
        {
            throw new InvalidDataException("Invalid character asset path.");
        }
        bool allowed = parts[0].Equals("override", StringComparison.OrdinalIgnoreCase) && parts.Length >= 2 ||
            parts.Length == 3 && parts[0].Equals("texture", StringComparison.OrdinalIgnoreCase) &&
            (parts[1].Equals("eye", StringComparison.OrdinalIgnoreCase) || parts[1].Equals("hilight", StringComparison.OrdinalIgnoreCase));
        if (!allowed)
        {
            throw new InvalidDataException("Character assets must be inside the original override or eye texture folders.");
        }

        return normalized;
    }

    private static string AssetPath(BlobKind kind, string name)
    {
        string root = kind switch
        {
            BlobKind.Eye => "texture/eye/",
            BlobKind.Highlight => "texture/hilight/",
            BlobKind.Override => "override/",
            _ => throw new InvalidDataException("Unknown character asset kind.")
        };
        string path = root + name;

        return NormalizeAssetPath(path);
    }

    private void ReferenceAsset(BlobKind kind, string name)
    {
        if (name.Length > 0)
        {
            string path = AssetPath(kind, name);
            _assetReferences.Add(path);
        }
    }

    private HashSet<string>? _optionalTanComponents;

    private void ReferenceTan(string tan)
    {
        if (tan.Length == 0)
        {
            return;
        }
        for (int component = 0; component < TanComponentCount; component++)
        {
            string stem = AssetPath(BlobKind.Override, $"tan/{tan}/{component:D2}");
            if (_optionalTanComponents is null)
                _assetReferences.Add(stem + ".bmp");
            else
                foreach (string extension in CharacterTextureFormat.Extensions)
                    _optionalTanComponents.Add(stem + extension);
        }
    }
}
