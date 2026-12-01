using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AAReborn.Storage.Installation;
using Godot;
using FileAccess = Godot.FileAccess;

namespace AAReborn.Formats.Original.Archives;

internal sealed class PpxAssetIndex : IDisposable
{
    private const int MaxPayloadBytes = 128 * 1024 * 1024;
    private const int CacheBudgetBytes = 64 * 1024 * 1024;
    private const int CacheEntryLimit = 8;
    private const int MemberCacheBudgetBytes = 32 * 1024 * 1024;
    private const int MaximumCachedMemberBytes = 4 * 1024 * 1024;
    private const int MemberCacheEntryLimit = 512;
    private const int ArchiveVersion = 8;
    private const int ArchiveMagicBytes = 4;
    private const int MaximumChunks = 1_000_000;
    private const int ChunkRecordBytes = 33;
    private const int MaximumMembers = 2_000_000;
    private const int MinimumMemberRecordBytes = 44;
    private const int StackNameBufferBytes = 256;
    private const byte UncompressedChunk = 0;
    private const byte ZstandardChunk = 2;
    private static readonly StringComparer ArchiveOrder =
        StringComparer.Create(CultureInfo.GetCultureInfo("en-150"), ignoreCase: false);

    private readonly record struct MemberKey(string Pack, string Name);
    private sealed record Chunk(
        string ArchivePath,
        string ArchiveName,
        uint Id,
        int Order,
        byte Compression,
        long ArchiveOffset,
        long CompressedBytes,
        ulong DecodedBytes);
    private sealed record Member(
        MemberKey EmulatedKey,
        Chunk Chunk,
        ushort Type,
        UInt128 Md5,
        ulong ChunkOffset,
        ulong Size);
    private sealed record CachedMember(MemberKey Key, byte[] Bytes);
    private sealed record ArchiveDirectory(IReadOnlyDictionary<MemberKey, Member> Members, IReadOnlyDictionary<MemberKey, MemberKey> Aliases)
    {
        private readonly Member[] _membersByName = SortMembers(Members);

        internal IEnumerable<string> FindPacks(string packPrefix, string name)
        {
            int start = 0;
            int end = _membersByName.Length;
            while (start < end)
            {
                int middle = start + (end - start) / 2;
                if (string.CompareOrdinal(_membersByName[middle].EmulatedKey.Name, name) < 0)
                    start = middle + 1;
                else
                    end = middle;
            }

            for (int index = start; index < _membersByName.Length && _membersByName[index].EmulatedKey.Name == name; index++)
            {
                string pack = _membersByName[index].EmulatedKey.Pack;
                if (pack.StartsWith(packPrefix, StringComparison.OrdinalIgnoreCase))
                    yield return pack;
            }
        }

        private static Member[] SortMembers(IReadOnlyDictionary<MemberKey, Member> members)
        {
            var sorted = members.Values.ToArray();
            Array.Sort(sorted, CompareMembers);

            return sorted;
        }

        private static int CompareMembers(Member left, Member right)
        {
            int byName = string.CompareOrdinal(left.EmulatedKey.Name, right.EmulatedKey.Name);
            if (byName != 0)
                return byName;

            int byArchive = ArchiveOrder.Compare(right.Chunk.ArchiveName, left.Chunk.ArchiveName);

            return byArchive != 0 ? byArchive : string.CompareOrdinal(left.EmulatedKey.Pack, right.EmulatedKey.Pack);
        }
    }

    private volatile ArchiveDirectory? archiveDirectory;
    private readonly IInstallationFiles _files;
    private readonly LinkedList<(Chunk Chunk, byte[] Bytes)> decodedChunks = new();
    private readonly Dictionary<MemberKey, LinkedListNode<CachedMember>> decodedMembers = [];
    private readonly LinkedList<CachedMember> memberUsage = new();
    private readonly object sync = new();
    private int cacheBytes;
    private int memberCacheBytes;

    internal PpxAssetIndex(IInstallationFiles files)
    {
        _files = files;
        var members = new Dictionary<MemberKey, Member>();
        var aliases = new Dictionary<MemberKey, Member>();
        foreach (string archive in files.FilesIn(files.DataDirectory)
                     .Where(
                         path => path.EndsWith(".ppx", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(
                         path => Path.GetFileName(path),
                         ArchiveOrder))
        {
            try
            {
                IndexArchive(archive, members, aliases);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                                               InvalidDataException or OverflowException)
            {
                string archiveIndexFailureMessage = $"Cannot index PPX archive '{Path.GetFileName(archive)}'. {error.Message}";
                throw new InvalidDataException(archiveIndexFailureMessage, error);
            }
        }

        // Readers share the completed directory. Only decoded data is mutable.
        var redirects = new Dictionary<MemberKey, MemberKey>();
        foreach (var (key, alias) in aliases)
            if (!members.ContainsKey(key))
                redirects.Add(key, alias.EmulatedKey);

        archiveDirectory = new(members, redirects);
    }

    internal PpxAssetIndex(PpxAssetIndex source)
    {
        _files = source._files;
        archiveDirectory = source.archiveDirectory;
        ObjectDisposedException.ThrowIf(archiveDirectory is null, source);
    }

    internal IEnumerable<string> FindPacks(string packPrefix, string member)
    {
        string name = NormalizeName(member);
        var directory = archiveDirectory;
        if (directory is null)
            return [];

        return directory.FindPacks(packPrefix, name);
    }

    internal byte[]? Read(string pack, string member, ArchiveFileCache? handles)
    {
        string normalizedPack = NormalizePack(pack);
        string normalizedMember = NormalizeName(member);
        var key = new MemberKey(normalizedPack, normalizedMember);
        lock (sync)
        {
            var directory = archiveDirectory;
            ObjectDisposedException.ThrowIf(directory is null, this);
            if (directory.Aliases.TryGetValue(key, out var canonical))
                key = canonical;

            if (decodedMembers.TryGetValue(key, out var cachedMember))
            {
                memberUsage.Remove(cachedMember);
                memberUsage.AddFirst(cachedMember);

                return (byte[])cachedMember.Value.Bytes.Clone();
            }

            if (!directory.Members.TryGetValue(key, out var indexedMember))
            {
                return null;
            }

            var chunk = indexedMember.Chunk;
            try
            {
                if (indexedMember.Type is not (0 or 11 or 12))
                {
                    string unsupportedMemberTypeMessage = $"Unsupported PPX member type {indexedMember.Type}.";
                    throw new InvalidDataException(unsupportedMemberTypeMessage);
                }

                if (indexedMember.Size > MaxPayloadBytes)
                {
                    throw new InvalidDataException("PPX member exceeds the runtime size limit.");
                }

                int memberByteCount = (int)indexedMember.Size;
                byte[] memberBytes;
                switch (chunk.Compression)
                {
                    case UncompressedChunk:
                        long archiveOffset = chunk.ArchiveOffset + (long)indexedMember.ChunkOffset;
                        memberBytes = ReadBytes(chunk.ArchivePath, archiveOffset, memberByteCount, handles);
                        break;
                    case ZstandardChunk:
                        var decoded = ReadDecodedChunk(chunk, handles);
                        int offsetInChunk = (int)indexedMember.ChunkOffset;
                        memberBytes = decoded.AsSpan(offsetInChunk, memberByteCount).ToArray();
                        break;
                    default:
                        string message = $"Unsupported PPX chunk compression {chunk.Compression}.";
                        throw new InvalidDataException(message);
                }

                Span<byte> hash = stackalloc byte[MD5.HashSizeInBytes];
                MD5.HashData(memberBytes, hash);
                if (BinaryPrimitives.ReadUInt128LittleEndian(hash) != indexedMember.Md5)
                {
                    throw new InvalidDataException("PPX member checksum mismatch.");
                }

                if (chunk.Compression == ZstandardChunk && memberBytes.Length <= MaximumCachedMemberBytes)
                    CacheMember(key, memberBytes);

                return memberBytes;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                string memberReadFailureMessage = $"Cannot read '{key.Pack}/{key.Name}' from PPX archive " +
                    $"'{Path.GetFileName(chunk.ArchivePath)}', chunk {chunk.Id}. {error.Message}";
                throw new InvalidDataException(memberReadFailureMessage, error);
            }
        }
    }

    private void CacheMember(MemberKey key, byte[] bytes)
    {
        // Avatars reuse small members from chunks that do not fit together in the chunk cache.
        while (memberUsage.Last is { } oldest &&
               (decodedMembers.Count >= MemberCacheEntryLimit || memberCacheBytes > MemberCacheBudgetBytes - bytes.Length))
        {
            memberCacheBytes -= oldest.Value.Bytes.Length;
            decodedMembers.Remove(oldest.Value.Key);
            memberUsage.RemoveLast();
        }

        var cachedMember = memberUsage.AddFirst(new CachedMember(key, (byte[])bytes.Clone()));
        decodedMembers.Add(key, cachedMember);
        memberCacheBytes += bytes.Length;
    }

    private void IndexArchive(string path, Dictionary<MemberKey, Member> members, Dictionary<MemberKey, Member> aliases)
    {
        using var stream = _files.OpenRead(path);
        using var reader = new BinaryReader(stream, Encoding.Unicode);
        if (!reader.ReadBytes(ArchiveMagicBytes)
            .AsSpan()
            .SequenceEqual("PPEX"u8) || reader.ReadUInt16() != ArchiveVersion)
        {
            throw new InvalidDataException("Expected a PPX version 8 header.");
        }

        int titleBytes = ReadNameLength(reader);
        if (titleBytes > stream.Length - stream.Position)
            throw new EndOfStreamException("Unexpected end of PPX archive table.");

        stream.Position += titleBytes;
        long chunkTableOffset = checked((long)reader.ReadUInt64());
        long memberTableOffset = checked((long)reader.ReadUInt64());
        long payloadStart = stream.Position;
        if (chunkTableOffset < payloadStart || chunkTableOffset > stream.Length - sizeof(uint) ||
            memberTableOffset < chunkTableOffset + sizeof(uint) || memberTableOffset > stream.Length - sizeof(uint))
        {
            throw new InvalidDataException("PPX table offset is outside the archive.");
        }

        stream.Position = chunkTableOffset;
        uint chunkCount = reader.ReadUInt32();
        if (chunkCount > MaximumChunks || chunkCount * (long)ChunkRecordBytes > memberTableOffset - stream.Position)
        {
            throw new InvalidDataException("Invalid PPX chunk table size.");
        }

        string archiveName = Path.GetFileName(path);
        var chunks = new Dictionary<uint, Chunk>();
        for (int order = 0; order < chunkCount; order++)
        {
            uint chunkId = reader.ReadUInt32();
            byte compression = reader.ReadByte();
            reader.ReadUInt32(); // Chunk CRC. Reads verify the stored member checksum.
            long chunkArchiveOffset = checked((long)reader.ReadUInt64());
            long compressedByteCount = checked((long)reader.ReadUInt64());
            ulong decoded = reader.ReadUInt64();
            bool invalidChunk = chunkArchiveOffset < payloadStart || chunkArchiveOffset > chunkTableOffset || compressedByteCount > chunkTableOffset - chunkArchiveOffset ||
                (compression == UncompressedChunk && (ulong)compressedByteCount != decoded);
            if (!invalidChunk)
            {
                var chunk = new Chunk(
                    path,
                    archiveName,
                    chunkId,
                    order,
                    compression,
                    chunkArchiveOffset,
                    compressedByteCount,
                    decoded);
                invalidChunk = !chunks.TryAdd(chunkId, chunk);
            }
            if (invalidChunk)
            {
                string invalidChunkMessage = $"Invalid PPX chunk {chunkId} extent or duplicate chunk ID.";
                throw new InvalidDataException(invalidChunkMessage);
            }
        }

        stream.Position = memberTableOffset;
        uint memberCount = reader.ReadUInt32();
        if (memberCount > MaximumMembers || memberCount * (long)MinimumMemberRecordBytes > stream.Length - stream.Position)
        {
            throw new InvalidDataException("Invalid PPX member table size.");
        }

        var packNames = new Dictionary<string, string>(StringComparer.Ordinal);
        Span<byte> checksum = stackalloc byte[MD5.HashSizeInBytes];
        for (int ordinal = 0; ordinal < memberCount; ordinal++)
        {
            string storedPackName = ReadName(reader);
            if (!packNames.TryGetValue(storedPackName, out var pack))
            {
                pack = NormalizePack(storedPackName);
                packNames.Add(storedPackName, pack);
            }

            string storedName = NormalizeName(ReadName(reader));
            var emulated = new MemberKey(pack, NormalizeName(ReadName(reader)));
            ushort type = reader.ReadUInt16();
            ReadExactly(reader, checksum);
            UInt128 md5 = BinaryPrimitives.ReadUInt128LittleEndian(checksum);
            uint chunkId = reader.ReadUInt32();
            ulong memberChunkOffset = reader.ReadUInt64();
            ulong memberByteCount = reader.ReadUInt64();
            if (!chunks.TryGetValue(chunkId, out var chunk) || memberChunkOffset > chunk.DecodedBytes ||
                memberByteCount > chunk.DecodedBytes - memberChunkOffset)
            {
                string invalidMemberExtentMessage = $"PPX member '{pack}/{emulated.Name}' is outside its decoded chunk.";
                throw new InvalidDataException(invalidMemberExtentMessage);
            }

            var indexedMember = new Member(
                emulated,
                chunk,
                type,
                md5,
                memberChunkOffset,
                memberByteCount);
            Select(members, emulated, indexedMember);
            if (storedName != emulated.Name)
            {
                var aliasKey = new MemberKey(pack, storedName);
                Select(aliases, aliasKey, indexedMember);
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

    private byte[] ReadDecodedChunk(Chunk chunk, ArchiveFileCache? handles)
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

        string archivePath = chunk.ArchivePath;
        long chunkArchiveOffset = chunk.ArchiveOffset;
        int compressedByteCount = (int)chunk.CompressedBytes;
        var compressed = ReadBytes(archivePath, chunkArchiveOffset, compressedByteCount, handles);
        long decodedByteCount = (long)chunk.DecodedBytes;
        var decoded = GD.Decompress(compressed, decodedByteCount, FileAccess.CompressionMode.Zstd);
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

    private byte[] ReadBytes(string path, long archiveOffset, int byteCount, ArchiveFileCache? handles)
    {
        using var file = ArchiveFileCache.Open(_files, path, handles);
        long length = RandomAccess.GetLength(file.Handle);
        if (archiveOffset > length || byteCount > length - archiveOffset)
        {
            throw new InvalidDataException("PPX payload no longer fits in its archive.");
        }

        return file.ReadBytes(archiveOffset, byteCount);
    }

    private static int ReadNameLength(BinaryReader reader)
    {
        int nameByteCount = reader.ReadUInt16();
        if (nameByteCount % sizeof(char) != 0)
        {
            throw new InvalidDataException("Invalid PPX UTF-16 name length.");
        }

        return nameByteCount;
    }

    private static string ReadName(BinaryReader reader)
    {
        int nameByteCount = ReadNameLength(reader);
        Span<byte> bytes = nameByteCount <= StackNameBufferBytes ? stackalloc byte[nameByteCount] : new byte[nameByteCount];
        ReadExactly(reader, bytes);

        return Encoding.Unicode.GetString(bytes);
    }

    private static void ReadExactly(BinaryReader reader, Span<byte> destination)
    {
        if (reader.BaseStream.ReadAtLeast(destination, destination.Length, throwOnEndOfStream: false) != destination.Length)
            throw new EndOfStreamException("Unexpected end of PPX archive table.");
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

    internal void ClearDecodedCache()
    {
        lock (sync)
            ClearDecodedData();
    }

    private void ClearDecodedData()
    {
        decodedChunks.Clear();
        decodedMembers.Clear();
        memberUsage.Clear();
        cacheBytes = 0;
        memberCacheBytes = 0;
    }

    public void Dispose()
    {
        lock (sync)
        {
            archiveDirectory = null;
            ClearDecodedData();
        }
    }
}
