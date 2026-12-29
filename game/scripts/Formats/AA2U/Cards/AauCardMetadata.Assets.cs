using System.Buffers.Binary;
using System.IO.Hashing;
using System.Text;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.Original.Textures;
using AAReborn.Rendering.Characters.Shared.Native;

namespace AAReborn.Formats.AA2U.Cards;

internal sealed partial class AauCardMetadata
{
    internal const string HairHighlightDirectory = "override/hair_highlights";
    private const int MinimumBlobBytes = sizeof(int) + TextLengthBytes + sizeof(uint);

    private readonly HashSet<string> _assetReferences = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Blob> _blobs = new(StringComparer.OrdinalIgnoreCase);
    private AauCardEnvelope.AssetFooter? _assetFooter;
    private HashSet<string>? _optionalTanComponents;
    private Lazy<byte[]>? _packedAssets;

    internal IReadOnlyDictionary<string, Blob> Blobs => _blobs;
    internal byte[] DecodedAssets => _packedAssets?.Value ?? [];
    internal IReadOnlyCollection<string> AssetReferences => _assetReferences;
    internal bool HasInlineAssets { get; private set; }

    internal ReadOnlySpan<byte> CompressedAssets(ReadOnlySpan<byte> card) => _assetFooter is null ? [] : card.Slice(_assetFooter.BlobStart, _assetFooter.CompressedLength);

    internal byte[] WithoutEmbeddedAssets(byte[] card)
    {
        if (_metadataVersion != SupportedVersion || HasInlineAssets)
            throw new InvalidDataException("Character card embedded assets could not be externalized.");

        // AAU retains its raw metadata and native card bytes, truncating at the bulk-data offset.
        return _assetFooter is null ? card : card.AsSpan(0, _assetFooter.BlobStart).ToArray();
    }

    internal static AssetBlock BuildAssetBlock(ReadOnlySpan<byte> aauChunk, IReadOnlyCollection<CharacterEmbeddedAsset> assets)
    {
        if (assets.Count == 0)
            return new AssetBlock(aauChunk.ToArray(), default);

        long decodedBytes = assets.Sum(asset => (long)asset.Bytes.Length);

        if (decodedBytes > Array.MaxLength)
            throw new InvalidDataException("Embedded character assets are too large.");

        ReadOnlySpan<byte> existing = aauChunk.IsEmpty ? [] : aauChunk[TagPrefixBytes..^TagBytes];
        int appearanceStart = existing.Length == 0 ? 0 : EndOfBlobList(existing);
        using var metadata = new MemoryStream();
        byte[] payload = GC.AllocateUninitializedArray<byte>((int)decodedBytes);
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
        uint checksum = Crc32.HashToUInt32(contents[TagBytes..]);
        writer.Write(checksum);

        ReadOnlyMemory<byte> compressed = NativeCompression.EncodeZstd(payload);

        if (compressed.IsEmpty)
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
        ReadOnlySpan<char> relative = normalized;
        var count = 0;

        foreach (Range component in relative.Split('/'))
        {
            ReadOnlySpan<char> part = relative[component];

            if (part.IsEmpty || part[^1] is '.' or ' ' || part.ContainsAny(":*?\"<>|"))
                throw new InvalidDataException("Invalid character asset path.");

            foreach (char character in part)
            {
                if (char.IsControl(character))
                    throw new InvalidDataException("Invalid character asset path.");
            }

            count++;
        }

        bool allowed = normalized.StartsWith("override/", StringComparison.OrdinalIgnoreCase) || (count == 3 && (normalized.StartsWith("texture/eye/", StringComparison.OrdinalIgnoreCase) || normalized.StartsWith("texture/hilight/", StringComparison.OrdinalIgnoreCase)));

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
                foreach (string extension in TextureFormat.Extensions)
                    _optionalTanComponents.Add(stem + extension);
        }
    }

    private static Lazy<byte[]> PackedAssets(ReadOnlyMemory<byte> compressed, int decodedSize)
    {
        // Model lookups prefer installed files. Only unpack the card if a lookup falls through.
        return new Lazy<byte[]>(Decode);

        byte[] Decode()
        {
            byte[] decoded = GC.AllocateUninitializedArray<byte>(decodedSize);

            return NativeCompression.DecodeZstd(compressed.Span, decoded) ? decoded : [];
        }
    }

    private int ReadBlobs(BinaryReader reader, int decodedSize)
    {
        for (int remaining = ReadCount(reader, MinimumBlobBytes); remaining > 0; remaining--)
        {
            int storedBlobKind = reader.ReadInt32();
            string name = ReadText(reader, SkipAssets);
            uint blobByteCount = reader.ReadUInt32();

            if (SkipAssets)
                continue;

            if (blobByteCount > Array.MaxLength - decodedSize)
                throw new InvalidDataException("Invalid card blob extent.");

            var kind = (BlobKind)storedBlobKind;
            string path = AssetPath(kind, name);
            _assetReferences.Add(path);
            _blobs.TryAdd(path, new Blob(path, decodedSize, (int)blobByteCount));

            decodedSize += (int)blobByteCount;
        }

        return decodedSize;
    }

    private void SkipFiles(BinaryReader reader)
    {
        for (int remaining = ReadCount(reader, MinimumBlobBytes); remaining > 0; remaining--)
        {
            BinaryFormat.Skip(reader, sizeof(uint));
            ReadText(reader, true);
            int inlineFileByteCount = ReadCount(reader, sizeof(byte));
            HasInlineAssets |= !SkipAssets && inlineFileByteCount > 0;
            BinaryFormat.Skip(reader, inlineFileByteCount);
        }
    }

    internal static void ValidateCardAssets(CharacterEmbeddedAsset[] assets)
    {
        foreach (CharacterEmbeddedAsset asset in assets)
            ValidateCardAsset(asset);
    }

    internal static string ValidateCardAsset(CharacterEmbeddedAsset asset)
    {
        if (asset?.Bytes is null || string.IsNullOrEmpty(asset.Path))
            throw new InvalidDataException("Invalid embedded character asset.");

        return NormalizeAssetPath(asset.Path);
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

    internal readonly record struct AssetBlock(byte[] Chunk, ReadOnlyMemory<byte> Compressed);

    private enum BlobKind
    {
        Eye = 0,
        Highlight = 1,
        Override = 2
    }

    internal readonly record struct Blob(string Path, int DecodedOffset, int Length);

    internal readonly record struct CardAssetReferences(HashSet<string> Paths, HashSet<string> TanComponents);
}