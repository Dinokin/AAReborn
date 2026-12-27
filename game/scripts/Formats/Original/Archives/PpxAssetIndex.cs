using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using AAReborn.AssetLoading;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Native;

namespace AAReborn.Formats.Original.Archives;

internal sealed class PpxAssetIndex
{
    private const int MaxPayloadBytes = 128 * 1024 * 1024;
    private const int ArchiveVersion = 8;
    private const int ArchiveMagicBytes = 4;
    private const int MaximumChunks = 1_000_000;
    private const int ChunkRecordBytes = 33;
    private const int MaximumMembers = 2_000_000;
    private const int MinimumMemberRecordBytes = 44;
    private const int StackNameBufferBytes = 256;
    private const byte UncompressedChunk = 0;
    private const byte ZstandardChunk = 2;

    private const int MaxCameraPrefetchBytes = 64 * 1024;
    private const int MaxScratchBytes = 32 * 1024 * 1024;
    private const int MaxScratchBuffers = 3;

    private static readonly StringComparer ArchiveOrder = StringComparer.Create(CultureInfo.GetCultureInfo("en-150"), false);
    private readonly AssetByteCache _cache;

    private readonly ArchiveDirectory _directory;
    private readonly ArchiveFileCache _files;
    private readonly List<DecodeBuffer> _scratch = new(MaxScratchBuffers);
    private int _scratchGeneration;

    internal PpxAssetIndex(ArchiveFileCache files, AssetByteCache cache, CancellationToken cancellation)
    {
        _files = files;
        _cache = cache;
        var members = new Dictionary<MemberKey, Member>();
        var aliases = new Dictionary<MemberKey, Member>();

        foreach (string archive in files.PpxPaths.OrderBy(Path.GetFileName, ArchiveOrder))
        {
            cancellation.ThrowIfCancellationRequested();

            try
            {
                IndexArchive(archive, members, aliases, cancellation);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or OverflowException)
            {
                var archiveIndexFailureMessage = $"Cannot index PPX archive '{Path.GetFileName(archive)}'. {error.Message}";

                throw new InvalidDataException(archiveIndexFailureMessage, error);
            }
        }

        // An emulated member name takes precedence over an alias with the same name.
        var redirects = new Dictionary<MemberKey, MemberKey>();

        foreach ((MemberKey key, Member alias) in aliases)
        {
            if (!members.ContainsKey(key))
                redirects.Add(key, alias.EmulatedKey);
        }

        _directory = new ArchiveDirectory(members, redirects);
    }

    internal IEnumerable<string> FindPacks(string packPrefix, string member) => _directory.FindPacks(packPrefix, NormalizeName(member));

    internal IEnumerable<string> MemberNames(string packPrefix, bool exact = false)
    {
        foreach (MemberKey key in _directory.Members.Keys)
        {
            if (exact ? key.Pack.Equals(packPrefix, StringComparison.OrdinalIgnoreCase) : key.Pack.StartsWith(packPrefix, StringComparison.OrdinalIgnoreCase))
                yield return key.Name;
        }

        foreach (MemberKey key in _directory.Aliases.Keys)
        {
            if (exact ? key.Pack.Equals(packPrefix, StringComparison.OrdinalIgnoreCase) : key.Pack.StartsWith(packPrefix, StringComparison.OrdinalIgnoreCase))
                yield return key.Name;
        }
    }

    internal bool HasBackgroundOverride(string pack, string member)
    {
        var key = new MemberKey(NormalizePack(pack), NormalizeName(member));

        // The standalone pack replaces stock PPeX artwork only. Redirects and later archives belong to mods.
        return _directory.Aliases.ContainsKey(key) || (_directory.Members.TryGetValue(key, out Member? entry) && !entry.Chunk.ArchiveName.Equals("00_Data.ppx", StringComparison.OrdinalIgnoreCase));
    }

    private Member? ResolveMember(string pack, string member)
    {
        var key = new MemberKey(NormalizePack(pack), NormalizeName(member));

        if (_directory.Aliases.TryGetValue(key, out MemberKey canonical))
            key = canonical;

        return _directory.Members.GetValueOrDefault(key);
    }

    internal UInt128? MemberDigest(string pack, string member) => ResolveMember(pack, member)?.Md5;

    internal MemberRead Read(string pack, string member, bool shareBytes = false)
    {
        if (ResolveMember(pack, member) is not { } indexedMember)
            return default;

        try
        {
            if (indexedMember.Size > MaxPayloadBytes)
                throw new InvalidDataException("PPX member exceeds the runtime size limit.");

            var fileKey = new AssetByteCache.Key(AssetByteCache.Source.ArchiveMember, indexedMember.Chunk.ArchivePath, indexedMember.Ordinal);

            byte[] Load() => ReadMember(indexedMember);

            byte[] bytes = shareBytes ? _cache.ReadShared(fileKey, (int)indexedMember.Size, Load) : _cache.Read(fileKey, (int)indexedMember.Size, Load);

            return new MemberRead(bytes, indexedMember.Md5);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MemberKey key = indexedMember.EmulatedKey;

            throw new InvalidDataException($"Cannot read '{key.Pack}/{key.Name}' from PPX archive '{indexedMember.Chunk.ArchiveName}', chunk {indexedMember.Chunk.Id}. {error.Message}", error);
        }
    }

    private byte[] ReadMember(Member member)
    {
        if (member.Type is not (0 or 11 or 12))
            throw new InvalidDataException($"Unsupported PPX member type {member.Type}.");

        Chunk chunk = member.Chunk;
        var length = (int)member.Size;
        byte[] bytes;

        switch (chunk.Compression)
        {
            case UncompressedChunk:
                bytes = ReadBytes(chunk.ArchivePath, chunk.ArchiveOffset + (long)member.ChunkOffset, length);

                break;
            case ZstandardChunk:
                if (chunk.CompressedBytes is <= 0 or > MaxPayloadBytes || chunk.DecodedBytes is 0 or > MaxPayloadBytes)
                    throw new InvalidDataException("PPX compressed chunk exceeds the runtime size limit or is empty.");

                bytes = ReadCompressedMember(member, length);

                break;
            default:
                throw new InvalidDataException($"Unsupported PPX chunk compression {chunk.Compression}.");
        }

        if (!ChecksumMatches(member, bytes))
            throw new InvalidDataException("PPX member checksum mismatch.");

        return bytes;
    }

    private static bool ChecksumMatches(Member member, ReadOnlySpan<byte> bytes)
    {
        Span<byte> hash = stackalloc byte[MD5.HashSizeInBytes];
        MD5.HashData(bytes, hash);

        return BinaryPrimitives.ReadUInt128LittleEndian(hash) == member.Md5;
    }

    private void IndexArchive(string path, Dictionary<MemberKey, Member> members, Dictionary<MemberKey, Member> aliases, CancellationToken cancellation)
    {
        using ArchiveFileCache.ArchiveFile file = _files.Open(path);
        FileStream stream = file.Stream;
        stream.Position = 0;
        using var reader = new BinaryReader(stream, Encoding.Unicode, true);

        if (!reader.ReadBytes(ArchiveMagicBytes).AsSpan().SequenceEqual("PPEX"u8) || reader.ReadUInt16() != ArchiveVersion)
            throw new InvalidDataException("Expected a PPX version 8 header.");

        int titleBytes = ReadNameLength(reader);

        if (titleBytes > stream.Length - stream.Position)
            throw new EndOfStreamException("Unexpected end of PPX archive table.");

        stream.Position += titleBytes;
        var chunkTableOffset = checked((long)reader.ReadUInt64());
        var memberTableOffset = checked((long)reader.ReadUInt64());
        long payloadStart = stream.Position;

        if (chunkTableOffset < payloadStart || chunkTableOffset > stream.Length - sizeof(uint) || memberTableOffset < chunkTableOffset + sizeof(uint) || memberTableOffset > stream.Length - sizeof(uint))
            throw new InvalidDataException("PPX table offset is outside the archive.");

        stream.Position = chunkTableOffset;
        uint chunkCount = reader.ReadUInt32();

        if (chunkCount > MaximumChunks || chunkCount * (long)ChunkRecordBytes > memberTableOffset - stream.Position)
            throw new InvalidDataException("Invalid PPX chunk table size.");

        string archiveName = Path.GetFileName(path);
        var chunks = new Dictionary<uint, Chunk>();

        for (var order = 0; order < chunkCount; order++)
        {
            cancellation.ThrowIfCancellationRequested();
            uint chunkId = reader.ReadUInt32();
            byte compression = reader.ReadByte();
            reader.ReadUInt32(); // Chunk CRC. Reads verify the stored member checksum.
            var chunkArchiveOffset = checked((long)reader.ReadUInt64());
            var compressedByteCount = checked((long)reader.ReadUInt64());
            ulong decoded = reader.ReadUInt64();
            bool invalidChunk = chunkArchiveOffset < payloadStart || chunkArchiveOffset > chunkTableOffset || compressedByteCount > chunkTableOffset - chunkArchiveOffset || (compression == UncompressedChunk && (ulong)compressedByteCount != decoded);

            if (!invalidChunk)
            {
                var chunk = new Chunk(path, archiveName, chunkId, order, compression, chunkArchiveOffset, compressedByteCount, decoded);
                invalidChunk = !chunks.TryAdd(chunkId, chunk);
            }

            if (invalidChunk)
            {
                var invalidChunkMessage = $"Invalid PPX chunk {chunkId} extent or duplicate chunk ID.";

                throw new InvalidDataException(invalidChunkMessage);
            }
        }

        stream.Position = memberTableOffset;
        uint memberCount = reader.ReadUInt32();

        if (memberCount > MaximumMembers || memberCount * (long)MinimumMemberRecordBytes > stream.Length - stream.Position)
            throw new InvalidDataException("Invalid PPX member table size.");

        var packNames = new Dictionary<string, string>(StringComparer.Ordinal);
        Span<byte> checksum = stackalloc byte[MD5.HashSizeInBytes];

        for (var ordinal = 0; ordinal < memberCount; ordinal++)
        {
            cancellation.ThrowIfCancellationRequested();
            string storedPackName = ReadName(reader);

            if (!packNames.TryGetValue(storedPackName, out string? pack))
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

            if (!chunks.TryGetValue(chunkId, out Chunk? chunk) || memberChunkOffset > chunk.DecodedBytes || memberByteCount > chunk.DecodedBytes - memberChunkOffset)
            {
                var invalidMemberExtentMessage = $"PPX member '{pack}/{emulated.Name}' is outside its decoded chunk.";

                throw new InvalidDataException(invalidMemberExtentMessage);
            }

            var indexedMember = new Member(emulated, chunk, type, md5, memberChunkOffset, memberByteCount, ordinal);
            Select(members, emulated, indexedMember);

            if (type == 0 && chunk.Compression == ZstandardChunk && memberByteCount is > 0 and <= MaxCameraPrefetchBytes && emulated.Name.EndsWith(".icf", StringComparison.Ordinal))
                (chunk.Cameras ??= []).Add(indexedMember);

            if (storedName != emulated.Name)
            {
                var aliasKey = new MemberKey(pack, storedName);
                Select(aliases, aliasKey, indexedMember);
            }
        }

        file.Source.RememberDirectory(payloadStart, chunkTableOffset);
    }

    private static void Select(Dictionary<MemberKey, Member> index, MemberKey key, Member source)
    {
        // PPeX loads later archives over earlier ones, then walks chunks in table order.
        if (!index.TryGetValue(key, out Member? existing) || existing.Chunk.ArchivePath != source.Chunk.ArchivePath || existing.Chunk.Order <= source.Chunk.Order)
            index[key] = source;
    }

    private byte[] ReadCompressedMember(Member member, int length)
    {
        Chunk chunk = member.Chunk;
        // Readers already waiting for this chunk share the decode. Only the last reader returns the buffer.
        Interlocked.Increment(ref chunk.Readers);

        lock (chunk)
        {
            try
            {
                chunk.Decoded ??= DecodeChunk(chunk);

                // Small camera presets share a multi-megabyte block. Reuse this decode without evicting requested assets.
                if (chunk.Cameras is { } cameras && member.EmulatedKey.Name.EndsWith(".icf", StringComparison.Ordinal))
                {
                    int remaining = MaxCameraPrefetchBytes;

                    foreach (Member camera in cameras)
                    {
                        if (ReferenceEquals(camera, member))
                            continue;

                        remaining -= (int)camera.Size;

                        if (remaining < 0)
                            break;

                        ReadOnlySpan<byte> preset = chunk.Decoded.Bytes.Slice((int)camera.ChunkOffset, (int)camera.Size);

                        var key = new AssetByteCache.Key(AssetByteCache.Source.ArchiveMember, chunk.ArchivePath, camera.Ordinal);

                        if (_cache.CanOffer(key, preset.Length) && ChecksumMatches(camera, preset))
                            _cache.Offer(key, preset);
                    }
                }

                return chunk.Decoded.Bytes.Slice((int)member.ChunkOffset, length).ToArray();
            }
            finally
            {
                if (Interlocked.Decrement(ref chunk.Readers) == 0 && chunk.Decoded is { } buffer)
                {
                    chunk.Decoded = null;
                    ReturnBuffer(buffer);
                }
            }
        }
    }

    internal void TrimScratch(bool memoryPressure)
    {
        lock (_scratch)
        {
            if (memoryPressure)
            {
                // Active readers finish with their current buffer, then release it instead of refilling the pool.
                _scratchGeneration++;
                _scratch.Clear();

                return;
            }

            for (int index = _scratch.Count - 1; index >= 0; index--)
            {
                DecodeBuffer buffer = _scratch[index];

                if (buffer.Idle)
                    _scratch.RemoveAt(index);
                else
                    buffer.Idle = true;
            }
        }
    }

    private unsafe void ReturnBuffer(DecodeBuffer buffer)
    {
        if (buffer.Managed is null)
        {
            NativeMemory.Free(buffer.Oversized);

            return;
        }

        lock (_scratch)
        {
            if (buffer.Generation == _scratchGeneration && _scratch.Count < MaxScratchBuffers)
            {
                buffer.Idle = false;
                _scratch.Add(buffer);
            }
        }
    }

    private DecodeBuffer TakeBuffer(Chunk chunk)
    {
        // Concurrent readers need separate storage. Prefer a buffer that still has this chunk decoded.
        lock (_scratch)
        {
            if (_scratch.Count == 0)
                return new DecodeBuffer
                {
                    Generation = _scratchGeneration
                };

            int index = _scratch.Count - 1;

            while (index > 0 && !_scratch[index].Contains(chunk))
                index--;

            DecodeBuffer buffer = _scratch[index];
            _scratch.RemoveAt(index);

            return buffer;
        }
    }

    private unsafe DecodeBuffer DecodeChunk(Chunk chunk)
    {
        var decodedSize = (int)chunk.DecodedBytes;
        var compressedSize = (int)chunk.CompressedBytes;
        int required = decodedSize + compressedSize;
        DecodeBuffer buffer;

        if (required > MaxScratchBytes)
        {
            buffer = new DecodeBuffer();
            buffer.Oversized = NativeMemory.Alloc((nuint)required);
            buffer.Length = required;
        }
        else
        {
            buffer = TakeBuffer(chunk);

            if (buffer.Select(chunk, required))
                return buffer;
        }

        try
        {
            Span<byte> bytes = buffer.Storage;
            Span<byte> compressed = bytes.Slice(buffer.AtEnd ? bytes.Length - required : decodedSize, compressedSize);

            using (ArchiveFileCache.ArchiveFile file = _files.Open(chunk.ArchivePath))
            {
                file.ReadExactly(chunk.ArchiveOffset, compressed);
            }

            if (!NativeAnimation.DecodeZstd(compressed, buffer.Bytes[..decodedSize]))
                throw new InvalidDataException("PPX Zstandard decode length mismatch.");

            return buffer;
        }
        catch
        {
            NativeMemory.Free(buffer.Oversized);

            throw;
        }
    }

    private byte[] ReadBytes(string path, long archiveOffset, int byteCount)
    {
        using ArchiveFileCache.ArchiveFile file = _files.Open(path);
        long length = file.Length;

        if (archiveOffset > length || byteCount > length - archiveOffset)
            throw new InvalidDataException("PPX payload no longer fits in its archive.");

        return file.ReadBytes(archiveOffset, byteCount);
    }

    private static int ReadNameLength(BinaryReader reader)
    {
        int nameByteCount = reader.ReadUInt16();

        if (nameByteCount % sizeof(char) != 0)
            throw new InvalidDataException("Invalid PPX UTF-16 name length.");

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
        if (reader.BaseStream.ReadAtLeast(destination, destination.Length, false) != destination.Length)
            throw new EndOfStreamException("Unexpected end of PPX archive table.");
    }

    private static string NormalizePack(string pack)
    {
        pack = NormalizeName(pack);

        const string extension = ".pp";

        return pack.EndsWith(extension, StringComparison.Ordinal) ? pack[..^extension.Length] : pack;
    }

    private static string NormalizeName(string name) => name.Trim().ToLowerInvariant();

    internal readonly record struct MemberRead(byte[]? Bytes, UInt128 Md5);

    private sealed unsafe class DecodeBuffer
    {
        internal int Generation;
        internal bool Idle;
        internal int Length;
        internal byte[]? Managed;
        internal void* Oversized;
        private Chunk? _current;
        private Chunk? _previous;
        internal bool AtEnd { get; private set; }
        internal Span<byte> Storage => Managed is null ? new Span<byte>(Oversized, Length) : Managed;
        internal Span<byte> Bytes => AtEnd ? Storage[^(int)_current!.DecodedBytes..] : Storage;

        internal bool Contains(Chunk chunk) => ReferenceEquals(_current, chunk) || ReferenceEquals(_previous, chunk);

        internal bool Select(Chunk chunk, int required)
        {
            if (ReferenceEquals(_current, chunk))
                return true;

            if (ReferenceEquals(_previous, chunk))
            {
                _previous = _current;
                _current = chunk;
                AtEnd = !AtEnd;

                return true;
            }

            // Character textures and ramps alternate between chunks. Keep decoded bytes
            // at opposite ends and reuse the gap for compressed input.
            if (Managed is null || Managed.Length < required)
            {
                Managed = GC.AllocateUninitializedArray<byte>((int)BitOperations.RoundUpToPowerOf2((uint)required));
                _current = null;
            }

            _previous = _current is not null && (int)_current.DecodedBytes <= Managed.Length - required ? _current : null;
            AtEnd = _previous is not null && !AtEnd;
            _current = chunk;

            return false;
        }
    }

    private readonly record struct MemberKey(string Pack, string Name);

    private sealed record Chunk(string ArchivePath, string ArchiveName, uint Id, int Order, byte Compression, long ArchiveOffset, long CompressedBytes, ulong DecodedBytes)
    {
        internal List<Member>? Cameras;
        internal DecodeBuffer? Decoded;
        internal int Readers;
    }

    private sealed record Member(MemberKey EmulatedKey, Chunk Chunk, ushort Type, UInt128 Md5, ulong ChunkOffset, ulong Size, int Ordinal);

    private sealed record ArchiveDirectory(IReadOnlyDictionary<MemberKey, Member> Members, IReadOnlyDictionary<MemberKey, MemberKey> Aliases)
    {
        private readonly Member[] _membersByName = SortMembers(Members);

        internal IEnumerable<string> FindPacks(string packPrefix, string name)
        {
            var start = 0;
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
            Member[] sorted = members.Values.ToArray();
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
}