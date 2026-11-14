using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Godot;
using FileAccess = Godot.FileAccess;

internal sealed class PpxAssetIndex : IDisposable
{
    private const int MaxPayloadBytes = 128 * 1024 * 1024;
    private const int CacheBudgetBytes = 64 * 1024 * 1024;
    private const int CacheEntryLimit = 8;
    private const int ArchiveVersion = 8;
    private const int ArchiveMagicBytes = 4;
    private const int MaximumChunks = 1_000_000;
    private const int ChunkRecordBytes = 33;
    private const int MaximumMembers = 2_000_000;
    private const int MinimumMemberRecordBytes = 44;
    private const byte UncompressedChunk = 0;
    private const byte ZstandardChunk = 2;
    private static readonly StringComparer ArchiveOrder =
        StringComparer.Create(CultureInfo.GetCultureInfo("en-150"), ignoreCase: false);

    private readonly record struct MemberKey(string Pack, string Name);
    private sealed record Chunk(
        string ArchivePath,
        uint Id,
        int Order,
        byte Compression,
        long Offset,
        long CompressedBytes,
        ulong DecodedBytes);
    private sealed record Member(
        MemberKey EmulatedKey,
        Chunk Chunk,
        ushort Type,
        byte[] Md5,
        ulong Offset,
        ulong Size);

    private readonly Dictionary<MemberKey, Member> members = [];
    private readonly Dictionary<MemberKey, Member> aliases = [];
    private readonly LinkedList<(Chunk Chunk, byte[] Bytes)> decodedChunks = new();
    private readonly object sync = new();
    private int cacheBytes;
    private bool disposed;

    public PpxAssetIndex(string installationRoot)
    {
        string computedPath1 = Path.GetFullPath(installationRoot);
        string dataPath = Path.Combine(computedPath1, "data");
        foreach (string archive in Directory.EnumerateFiles(dataPath)
                     .Where(
                         path => path.EndsWith(".ppx", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(
                         path => Path.GetFileName(path),
                         ArchiveOrder))
        {
            try
            {
                IndexArchive(archive);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                                               InvalidDataException or OverflowException)
            {
                string computedMessage4 = $"Cannot index PPX archive '{Path.GetFileName(archive)}'. {error.Message}";
                throw new InvalidDataException(computedMessage4, error);
            }
        }
    }

    internal IEnumerable<string> FindPacks(string packPrefix, string member)
    {
        string name = NormalizeName(member);

        return members.Values
            .Where(
                entry => entry.EmulatedKey.Name == name &&
                entry.EmulatedKey.Pack.StartsWith(packPrefix, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(
                entry => Path.GetFileName(entry.Chunk.ArchivePath),
                ArchiveOrder)
            .ThenBy(
                entry => entry.EmulatedKey.Pack,
                StringComparer.Ordinal)
            .Select(
                entry => entry.EmulatedKey.Pack);
    }

    public byte[]? Read(string pack, string member)
    {
        string normalizedPack = NormalizePack(pack);
        string normalizedMember = NormalizeName(member);
        var key = new MemberKey(normalizedPack, normalizedMember);
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (aliases.TryGetValue(key, out var alias) && !members.ContainsKey(key))
            {
                key = alias.EmulatedKey;
            }

            if (!members.TryGetValue(key, out var source))
            {
                return null;
            }

            var chunk = source.Chunk;
            try
            {
                if (source.Type is not (0 or 11 or 12))
                {
                    string computedMessage5 = $"Unsupported PPX member type {source.Type}.";
                    throw new InvalidDataException(computedMessage5);
                }

                if (source.Size > MaxPayloadBytes)
                {
                    throw new InvalidDataException("PPX member exceeds the runtime size limit.");
                }

                int size = (int)source.Size;
                byte[] bytes;
                switch (chunk.Compression)
                {
                    case UncompressedChunk:
                        long offset = chunk.Offset + (long)source.Offset;
                        bytes = ReadBytes(chunk.ArchivePath, offset, size);
                        break;
                    case ZstandardChunk:
                        var decoded = ReadDecodedChunk(chunk);
                        int offsetInChunk = (int)source.Offset;
                        bytes = decoded.AsSpan(offsetInChunk, size).ToArray();
                        break;
                    default:
                        string message = $"Unsupported PPX chunk compression {chunk.Compression}.";
                        throw new InvalidDataException(message);
                }

                Span<byte> hash = stackalloc byte[MD5.HashSizeInBytes];
                MD5.HashData(bytes, hash);
                if (!hash.SequenceEqual(source.Md5))
                {
                    throw new InvalidDataException("PPX member checksum mismatch.");
                }

                return bytes;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                string computedMessage6 = $"Cannot read '{key.Pack}/{key.Name}' from PPX archive " +
                    $"'{Path.GetFileName(chunk.ArchivePath)}', chunk {chunk.Id}. {error.Message}";
                throw new InvalidDataException(computedMessage6, error);
            }
        }
    }

    private void IndexArchive(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream, Encoding.Unicode);
        if (!reader.ReadBytes(ArchiveMagicBytes)
            .AsSpan()
            .SequenceEqual("PPEX"u8) || reader.ReadUInt16() != ArchiveVersion)
        {
            throw new InvalidDataException("Expected a PPX version 8 header.");
        }

        ReadName(reader); // Display title.
        long chunkTable = checked((long)reader.ReadUInt64());
        long fileTable = checked((long)reader.ReadUInt64());
        long payloadStart = stream.Position;
        if (chunkTable < payloadStart || chunkTable > stream.Length - sizeof(uint) ||
            fileTable < chunkTable + sizeof(uint) || fileTable > stream.Length - sizeof(uint))
        {
            throw new InvalidDataException("PPX table offset is outside the archive.");
        }

        stream.Position = chunkTable;
        uint chunkCount = reader.ReadUInt32();
        if (chunkCount > MaximumChunks || chunkCount * (long)ChunkRecordBytes > fileTable - stream.Position)
        {
            throw new InvalidDataException("Invalid PPX chunk table size.");
        }

        var chunks = new Dictionary<uint, Chunk>();
        for (int order = 0; order < chunkCount; order++)
        {
            uint id = reader.ReadUInt32();
            byte compression = reader.ReadByte();
            reader.ReadUInt32(); // Chunk CRC. Reads verify the stored member checksum.
            long offset = checked((long)reader.ReadUInt64());
            long compressed = checked((long)reader.ReadUInt64());
            ulong decoded = reader.ReadUInt64();
            bool invalidChunk = offset < payloadStart || offset > chunkTable || compressed > chunkTable - offset ||
                (compression == UncompressedChunk && (ulong)compressed != decoded);
            if (!invalidChunk)
            {
                var chunk = new Chunk(
                    path,
                    id,
                    order,
                    compression,
                    offset,
                    compressed,
                    decoded);
                invalidChunk = !chunks.TryAdd(id, chunk);
            }
            if (invalidChunk)
            {
                string computedMessage7 = $"Invalid PPX chunk {id} extent or duplicate chunk ID.";
                throw new InvalidDataException(computedMessage7);
            }
        }

        stream.Position = fileTable;
        uint memberCount = reader.ReadUInt32();
        if (memberCount > MaximumMembers || memberCount * (long)MinimumMemberRecordBytes > stream.Length - stream.Position)
        {
            throw new InvalidDataException("Invalid PPX member table size.");
        }

        for (int ordinal = 0; ordinal < memberCount; ordinal++)
        {
            string computedPack = ReadName(reader);
            string pack = NormalizePack(computedPack);
            string computedName = ReadName(reader);
            string storedName = NormalizeName(computedName);
            string computedPack2 = pack;
            string computedName16 = ReadName(reader);
            string computedName2 = NormalizeName(computedName16);
            var emulated = new MemberKey(computedPack2, computedName2);
            ushort type = reader.ReadUInt16();
            byte[] md5 = ReadExactly(reader, MD5.HashSizeInBytes);
            uint chunkId = reader.ReadUInt32();
            ulong offset = reader.ReadUInt64();
            ulong size = reader.ReadUInt64();
            if (!chunks.TryGetValue(chunkId, out var chunk) || offset > chunk.DecodedBytes ||
                size > chunk.DecodedBytes - offset)
            {
                string computedMessage8 = $"PPX member '{pack}/{emulated.Name}' is outside its decoded chunk.";
                throw new InvalidDataException(computedMessage8);
            }

            var source = new Member(
                emulated,
                chunk,
                type,
                md5,
                offset,
                size);
            Select(members, emulated, source);
            if (storedName != emulated.Name)
            {
                var aliasKey = new MemberKey(pack, storedName);
                Select(aliases, aliasKey, source);
            }
        }
    }

    private static void Select(Dictionary<MemberKey, Member> index, MemberKey key, Member source)
    {
        // PPeX loads later archives over earlier ones, then walks chunks in table order.
        if (!index.TryGetValue(key, out var existing) ||
            existing.Chunk.ArchivePath != source.Chunk.ArchivePath || existing.Chunk.Order <= source.Chunk.Order)
        {
            index[key] = source;
        }
    }

    private byte[] ReadDecodedChunk(Chunk chunk)
    {
        for (var entry = decodedChunks.First; entry != null; entry = entry.Next)
        {
            if (!ReferenceEquals(entry.Value.Chunk, chunk))
            {
                continue;
            }

            decodedChunks.Remove(entry);
            decodedChunks.AddFirst(entry);

            return entry.Value.Bytes;
        }

        if (chunk.CompressedBytes is <= 0 or > MaxPayloadBytes || chunk.DecodedBytes is 0 or > MaxPayloadBytes)
        {
            throw new InvalidDataException("PPX compressed chunk exceeds the runtime size limit or is empty.");
        }

        string computedPath = chunk.ArchivePath;
        long computedOffset = chunk.Offset;
        int computedSize = (int)chunk.CompressedBytes;
        var compressed = ReadBytes(computedPath, computedOffset, computedSize);
        byte[] computedInstance = compressed;
        long computedBufferSize = (long)chunk.DecodedBytes;
        var decoded = GD.Decompress(computedInstance, computedBufferSize, FileAccess.CompressionMode.Zstd);
        if ((ulong)decoded.Length != chunk.DecodedBytes)
        {
            throw new InvalidDataException("PPX Zstandard decode length mismatch.");
        }

        if (decoded.Length <= CacheBudgetBytes)
        {
            while (decodedChunks.Last is { } last &&
                   (decodedChunks.Count >= CacheEntryLimit || cacheBytes > CacheBudgetBytes - decoded.Length))
            {
                cacheBytes -= last.Value.Bytes.Length;
                decodedChunks.RemoveLast();
            }
            var decodedEntry = (chunk, decoded);
            decodedChunks.AddFirst(decodedEntry);
            cacheBytes += decoded.Length;
        }

        return decoded;
    }

    private static byte[] ReadBytes(string path, long offset, int size)
    {
        using var stream = File.OpenRead(path);
        if (offset > stream.Length || size > stream.Length - offset)
        {
            throw new InvalidDataException("PPX payload no longer fits in its archive.");
        }

        stream.Position = offset;
        var bytes = new byte[size];
        stream.ReadExactly(bytes);

        return bytes;
    }

    private static string ReadName(BinaryReader reader)
    {
        int length = reader.ReadUInt16();
        if (length % sizeof(char) != 0)
        {
            throw new InvalidDataException("Invalid PPX UTF-16 name length.");
        }

        byte[] bytes = ReadExactly(reader, length);

        return Encoding.Unicode.GetString(bytes);
    }

    private static byte[] ReadExactly(BinaryReader reader, int size)
    {
        var bytes = reader.ReadBytes(size);
        if (bytes.Length != size)
        {
            throw new EndOfStreamException("Unexpected end of PPX archive table.");
        }

        return bytes;
    }

    private static string NormalizePack(string pack)
    {
        pack = NormalizeName(pack);

        const string extension = ".pp";

        return pack.EndsWith(extension, StringComparison.Ordinal) ? pack[..^extension.Length] : pack;
    }

    private static string NormalizeName(string name)
    {
        return name.Trim().ToLowerInvariant();
    }

    public void Dispose()
    {
        lock (sync)
        {
            disposed = true;
            decodedChunks.Clear();
            members.Clear();
            aliases.Clear();
            cacheBytes = 0;
        }
    }
}
