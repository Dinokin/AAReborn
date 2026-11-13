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
        string dataPath = Path.Combine(Path.GetFullPath(installationRoot), "data");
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
                throw new InvalidDataException($"Cannot index PPX archive '{Path.GetFileName(archive)}'. {error.Message}", error);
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
        var key = new MemberKey(NormalizePack(pack), NormalizeName(member));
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
                    throw new InvalidDataException($"Unsupported PPX member type {source.Type}.");
                }

                if (source.Size > MaxPayloadBytes)
                {
                    throw new InvalidDataException("PPX member exceeds the runtime size limit.");
                }

                int size = (int)source.Size;
                byte[] bytes = chunk.Compression switch
                {
                    0 => ReadBytes(chunk.ArchivePath, chunk.Offset + (long)source.Offset, size),
                    2 => ReadDecodedChunk(chunk).AsSpan((int)source.Offset, size).ToArray(),
                    _ => throw new InvalidDataException($"Unsupported PPX chunk compression {chunk.Compression}.")
                };
                Span<byte> hash = stackalloc byte[16];
                MD5.HashData(bytes, hash);
                if (!hash.SequenceEqual(source.Md5))
                {
                    throw new InvalidDataException("PPX member checksum mismatch.");
                }

                return bytes;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                throw new InvalidDataException($"Cannot read '{key.Pack}/{key.Name}' from PPX archive " +
                    $"'{Path.GetFileName(chunk.ArchivePath)}', chunk {chunk.Id}. {error.Message}", error);
            }
        }
    }

    private void IndexArchive(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream, Encoding.Unicode);
        if (!reader.ReadBytes(4)
            .AsSpan()
            .SequenceEqual("PPEX"u8) || reader.ReadUInt16() != 8)
        {
            throw new InvalidDataException("Expected a PPX version 8 header.");
        }

        ReadName(reader); // Display title.
        long chunkTable = checked((long)reader.ReadUInt64());
        long fileTable = checked((long)reader.ReadUInt64());
        long payloadStart = stream.Position;
        if (chunkTable < payloadStart || chunkTable > stream.Length - 4 ||
            fileTable < chunkTable + 4 || fileTable > stream.Length - 4)
        {
            throw new InvalidDataException("PPX table offset is outside the archive.");
        }

        stream.Position = chunkTable;
        uint chunkCount = reader.ReadUInt32();
        if (chunkCount > 1_000_000 || chunkCount * 33L > fileTable - stream.Position)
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
            if (offset < payloadStart || offset > chunkTable || compressed > chunkTable - offset ||
                (compression == 0 && (ulong)compressed != decoded) ||
                !chunks.TryAdd(id, new Chunk(
                    path,
                    id,
                    order,
                    compression,
                    offset,
                    compressed,
                    decoded)))
            {
                throw new InvalidDataException($"Invalid PPX chunk {id} extent or duplicate chunk ID.");
            }
        }

        stream.Position = fileTable;
        uint memberCount = reader.ReadUInt32();
        if (memberCount > 2_000_000 || memberCount * 44L > stream.Length - stream.Position)
        {
            throw new InvalidDataException("Invalid PPX member table size.");
        }

        for (int ordinal = 0; ordinal < memberCount; ordinal++)
        {
            string pack = NormalizePack(ReadName(reader));
            string storedName = NormalizeName(ReadName(reader));
            var emulated = new MemberKey(pack, NormalizeName(ReadName(reader)));
            ushort type = reader.ReadUInt16();
            byte[] md5 = ReadExactly(reader, 16);
            uint chunkId = reader.ReadUInt32();
            ulong offset = reader.ReadUInt64();
            ulong size = reader.ReadUInt64();
            if (!chunks.TryGetValue(chunkId, out var chunk) || offset > chunk.DecodedBytes ||
                size > chunk.DecodedBytes - offset)
            {
                throw new InvalidDataException($"PPX member '{pack}/{emulated.Name}' is outside its decoded chunk.");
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
                Select(aliases, new MemberKey(pack, storedName), source);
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

        var compressed = ReadBytes(chunk.ArchivePath, chunk.Offset, (int)chunk.CompressedBytes);
        var decoded = GD.Decompress(compressed, (long)chunk.DecodedBytes, FileAccess.CompressionMode.Zstd);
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
            decodedChunks.AddFirst((chunk, decoded));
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
        if (length % 2 != 0)
        {
            throw new InvalidDataException("Invalid PPX UTF-16 name length.");
        }

        return Encoding.Unicode.GetString(ReadExactly(reader, length));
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

        return pack.EndsWith(".pp", StringComparison.Ordinal) ? pack[..^3] : pack;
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
