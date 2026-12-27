using System.Buffers.Binary;
using System.Text;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Textures;
using Godot;
using FileAccess = Godot.FileAccess;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private const int VersionTagBytes = 2 * sizeof(int);
    private readonly HashSet<string> _assetReferences = new(StringComparer.OrdinalIgnoreCase);
    private RosterCard.AssetFooter? _assetFooter;
    private int _assetVersion;

    private HashSet<string>? _optionalTanComponents;

    internal ReadOnlySpan<byte> CompressedAssets(ReadOnlySpan<byte> card) => _assetFooter is null ? [] : card.Slice(_assetFooter.BlobStart, _assetFooter.CompressedLength);

    internal byte[] WithoutEmbeddedAssets(byte[] card)
    {
        if (_assetVersion != SupportedVersion || HasInlineAssets)
            throw new InvalidDataException("Character card embedded assets could not be externalized.");

        // AAU retains its raw metadata and native card bytes, truncating at the bulk-data offset.
        return _assetFooter is null ? card : card.AsSpan(0, _assetFooter.BlobStart).ToArray();
    }

    internal static AssetBlock BuildAssetBlock(ReadOnlySpan<byte> aauChunk, IReadOnlyCollection<CharacterEmbeddedAsset> assets)
    {
        if (assets.Count == 0)
            return new AssetBlock(aauChunk.ToArray(), []);

        long decodedBytes = assets.Sum(asset => (long)asset.Bytes.Length);

        if (decodedBytes > Array.MaxLength)
            throw new InvalidDataException("Embedded character assets are too large.");

        ReadOnlySpan<byte> existing = aauChunk.IsEmpty ? [] : aauChunk[TagPrefixBytes..^TagBytes];
        int appearanceStart = existing.Length == 0 ? 0 : EndOfBlobList(existing);
        using var metadata = new MemoryStream();
        var payload = new byte[(int)decodedBytes];
        var payloadOffset = 0;
        using var writer = new BinaryWriter(metadata);
        writer.Write(0);
        writer.Write("aaUd"u8);
        writer.Write("sreV"u8);
        writer.Write(SupportedVersion);
        writer.Write("bolB"u8);
        writer.Write(assets.Count);

        foreach (CharacterEmbeddedAsset asset in assets)
        {
            string path = NormalizeAssetPath(asset.Path);
            int separator = path.LastIndexOf('/');

            BlobKind kind = path[..separator].ToLowerInvariant() switch
            {
                "texture/eye" => BlobKind.Eye,
                "texture/hilight" => BlobKind.Highlight,
                _ => BlobKind.Override
            };

            string name = kind == BlobKind.Override ? path["override/".Length..] : path[(separator + 1)..];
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
        Span<byte> contents = metadata.GetBuffer().AsSpan(0, (int)metadata.Length);
        BinaryPrimitives.WriteInt32BigEndian(contents, payloadBytes);
        uint checksum = RosterCard.PngChecksum(contents[TagBytes..]);
        writer.Write(checksum);

        byte[] compressed = payload.Compress(FileAccess.CompressionMode.Zstd);

        if (compressed.Length == 0)
            throw new InvalidDataException("Could not compress embedded character assets.");

        return new AssetBlock(metadata.ToArray(), compressed);
    }

    private static int EndOfBlobList(ReadOnlySpan<byte> payload, bool allowLegacy = false)
    {
        if (payload.Length < VersionTagBytes || !payload.StartsWith("sreV"u8))
            throw new InvalidDataException("Could not read the AAU metadata header.");

        int version = BinaryPrimitives.ReadInt32LittleEndian(payload[TagBytes..]);

        if (version != SupportedVersion && (!allowLegacy || version != LegacyModuleVersion))
            throw new InvalidDataException("The AAU metadata cannot be rewritten with embedded assets.");

        if (!payload[VersionTagBytes..].StartsWith("bolB"u8))
            return VersionTagBytes;

        ReadOnlySpan<byte> remaining = payload[(VersionTagBytes + TagBytes)..];
        int count = ReadBoundedCount(ref remaining, MinimumBlobBytes);

        for (var index = 0; index < count; index++)
        {
            Advance(ref remaining, sizeof(int));
            int length = ReadBoundedCount(ref remaining, sizeof(char));
            Advance(ref remaining, length * sizeof(char));
            Advance(ref remaining, sizeof(uint));
        }

        return payload.Length - remaining.Length;
    }

    private static int ReadBoundedCount(ref ReadOnlySpan<byte> remaining, int minimumBytes)
    {
        ReadOnlySpan<byte> field = remaining;
        Advance(ref remaining, sizeof(int));
        int count = BinaryPrimitives.ReadInt32LittleEndian(field);

        return count >= 0 && count <= remaining.Length / minimumBytes ? count : throw new InvalidDataException("Invalid card appearance count.");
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

        if (parts.Any(part => part.Length == 0 || part is "." or ".." || part.EndsWith('.') || part.EndsWith(' ') || part.Any(char.IsControl) || part.AsSpan().IndexOfAny("\0:*?\"<>|") >= 0))
            throw new InvalidDataException("Invalid character asset path.");

        bool allowed = (parts[0].Equals("override", StringComparison.OrdinalIgnoreCase) && parts.Length >= 2) || (parts.Length == 3 && parts[0].Equals("texture", StringComparison.OrdinalIgnoreCase) && (parts[1].Equals("eye", StringComparison.OrdinalIgnoreCase) || parts[1].Equals("hilight", StringComparison.OrdinalIgnoreCase)));

        if (!allowed)
            throw new InvalidDataException("Character assets must be inside the original override or eye texture folders.");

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

    private void ReferenceTan(string tan)
    {
        if (tan.Length == 0)
            return;

        for (var component = 0; component < TanComponentCount; component++)
        {
            string stem = AssetPath(BlobKind.Override, $"tan/{tan}/{component:D2}");

            if (_optionalTanComponents is null)
                _assetReferences.Add(stem + ".bmp");
            else
                foreach (string extension in CharacterTextureFormat.Extensions)
                    _optionalTanComponents.Add(stem + extension);
        }
    }

    internal sealed record AssetBlock(byte[] Chunk, byte[] Compressed);
}