using System.Buffers.Binary;
using System.Text;
using AAReborn.AssetLoading.Cache;

namespace AAReborn.Formats.Original.Archives;

internal sealed class PpAssetIndex
{
    private const int Sb3HeaderPrefixSize = 8;
    private const int Sb3NameSize = 32;
    private const int RetailFlagOffset = 12;
    private const int RetailDirectoryOffset = 17;
    private const int RetailNameSize = 260;
    private const int RetailEntrySize = 288;
    private const int ShiftJisCodePage = 932;
    private const int HeaderCipherLaneMask = 7;
    private const int HeaderCipherLaneShift = 3;

    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;
    private readonly AssetByteCache _cache;

    private readonly ArchiveFileCache _files;
    private readonly string[] _packNames;
    private readonly Dictionary<string, Pack> _packs;

    internal PpAssetIndex(ArchiveFileCache files, AssetByteCache cache)
    {
        _files = files;
        _cache = cache;
        _packs = new Dictionary<string, Pack>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        List<string> names = [];

        foreach (string path in files.PpPaths)
        {
            _packs.Add(Path.GetFileName(path), new Pack(path));

            if (path.EndsWith(".pp", OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                names.Add(Path.GetFileNameWithoutExtension(path));
        }

        names.Sort(StringComparer.Ordinal);
        _packNames = [.. names];
    }

    internal IEnumerable<string> Packs(string prefix)
    {
        return _packNames.Where(name => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    internal IEnumerable<string> MemberNames(string prefix, bool exact = false)
    {
        foreach (string pack in Packs(prefix))
        {
            if ((!exact || pack.Equals(prefix, StringComparison.OrdinalIgnoreCase)) && _packs[pack + ".pp"].Directory(_files) is { } archive)
                foreach (string member in archive.Members.Keys)
                    yield return member;
        }
    }

    internal byte[]? Read(string pack, string member, bool shareBytes = false)
    {
        if (_packs.Count == 0)
            return null;

        if (!pack.EndsWith(".pp", StringComparison.OrdinalIgnoreCase))
            pack += ".pp";

        if (!_packs.TryGetValue(pack, out Pack? source))
            return null;

        try
        {
            Archive? archive = source.Directory(_files);

            if (archive is null || !archive.Members.TryGetValue(member, out Member entry) || entry.Size > Array.MaxLength)
                return null;

            var key = new AssetByteCache.Key(AssetByteCache.Source.ArchiveMember, source.Path, entry.ArchiveOffset);

            return shareBytes ? _cache.ReadShared(key, (int)entry.Size, ReadMember) : _cache.Read(key, (int)entry.Size, ReadMember);

            byte[] ReadMember()
            {
                using ArchiveFileCache.ArchiveFile file = _files.Open(source.Path);
                byte[] bytes = file.ReadBytes(entry.ArchiveOffset, (int)entry.Size);

                if (archive.IsRetail)
                    DecodeRetailPayload(bytes);
                else
                    DecodeSb3(bytes);

                return bytes;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static Archive? ReadDirectory(ArchiveFileCache.ArchiveFile file)
    {
        FileStream stream = file.Stream;
        stream.Position = 0;

        if (file.Length < Sb3HeaderPrefixSize)
            return null;

        Span<byte> prefix = stackalloc byte[Sb3HeaderPrefixSize];
        stream.ReadExactly(prefix);
        bool isRetail = prefix.SequenceEqual("[PPVER]\0"u8);
        Dictionary<string, Member>? members = isRetail ? ReadRetailDirectory(file) : ReadSb3Directory(file, prefix);

        return members is null ? null : new Archive(isRetail, members);
    }

    private static Dictionary<string, Member>? ReadSb3Directory(ArchiveFileCache.ArchiveFile file, ReadOnlySpan<byte> prefix)
    {
        FileStream stream = file.Stream;
        int memberCount = BinaryPrimitives.ReadInt32LittleEndian(prefix);
        ReadOnlySpan<byte> declaredSizeField = prefix[sizeof(int)..];
        uint declaredSize = BinaryPrimitives.ReadUInt32LittleEndian(declaredSizeField);
        long sizeTable = Sb3HeaderPrefixSize + (long)memberCount * Sb3NameSize;
        long payloadOffset = sizeTable + (long)memberCount * sizeof(uint);
        long archiveLength = stream.Length;

        if (memberCount <= 0 || payloadOffset > archiveLength || declaredSize != archiveLength - payloadOffset)
            return null;

        var members = new Dictionary<string, Member>(StringComparer.OrdinalIgnoreCase);
        const int BatchMembers = 128;
        Span<byte> names = stackalloc byte[BatchMembers * Sb3NameSize];
        Span<byte> sizes = stackalloc byte[BatchMembers * sizeof(uint)];

        for (var first = 0; first < memberCount;)
        {
            int count = Math.Min(BatchMembers, memberCount - first);
            stream.Position = sizeTable + (long)first * sizeof(uint);
            stream.ReadExactly(sizes[..(count * sizeof(uint))]);
            stream.Position = Sb3HeaderPrefixSize + (long)first * Sb3NameSize;
            stream.ReadExactly(names[..(count * Sb3NameSize)]);

            for (var index = 0; index < count; index++)
            {
                uint memberByteCount = BinaryPrimitives.ReadUInt32LittleEndian(sizes[(index * sizeof(uint))..]);

                if (memberByteCount > archiveLength - payloadOffset)
                    return null;

                Span<byte> name = names.Slice(index * Sb3NameSize, Sb3NameSize);
                DecodeSb3(name);
                members.TryAdd(ReadName(name), new Member(payloadOffset, memberByteCount));
                payloadOffset += memberByteCount;
            }

            first += count;
        }

        if (payloadOffset != archiveLength)
            return null;

        file.Source.RememberDirectory(sizeTable + (long)memberCount * sizeof(uint), archiveLength);

        return members;
    }

    private static Dictionary<string, Member>? ReadRetailDirectory(ArchiveFileCache.ArchiveFile file)
    {
        FileStream stream = file.Stream;
        long archiveLength = stream.Length;

        if (archiveLength < RetailDirectoryOffset + sizeof(uint))
            return null;

        // The flag, count, directory and footer each start a separate header cipher stream.
        stream.Position = RetailFlagOffset;
        Span<byte> flag = stackalloc byte[1];
        Span<byte> headerFieldBytes = stackalloc byte[sizeof(uint)];
        stream.ReadExactly(flag);
        DecodeRetailHeader(flag, 0);
        stream.ReadExactly(headerFieldBytes);
        DecodeRetailHeader(headerFieldBytes, 0);
        int memberCount = BinaryPrimitives.ReadInt32LittleEndian(headerFieldBytes);
        long headerSize = RetailDirectoryOffset + (long)memberCount * RetailEntrySize + sizeof(uint);

        if (flag[0] != 1 || memberCount <= 0 || headerSize > archiveLength)
            return null;

        stream.Position = headerSize - sizeof(uint);
        stream.ReadExactly(headerFieldBytes);
        DecodeRetailHeader(headerFieldBytes, 0);

        if (BinaryPrimitives.ReadUInt32LittleEndian(headerFieldBytes) != headerSize)
            return null;

        stream.Position = RetailDirectoryOffset;
        var members = new Dictionary<string, Member>(StringComparer.OrdinalIgnoreCase);
        Span<byte> directoryEntryBytes = stackalloc byte[RetailEntrySize];

        for (var i = 0; i < memberCount; i++)
        {
            stream.ReadExactly(directoryEntryBytes);
            long recordOffset = (long)i * RetailEntrySize;
            DecodeRetailHeader(directoryEntryBytes, recordOffset);
            Span<byte> sizeField = directoryEntryBytes[RetailNameSize..];
            uint memberByteCount = BinaryPrimitives.ReadUInt32LittleEndian(sizeField);
            Span<byte> offsetField = directoryEntryBytes[(RetailNameSize + sizeof(uint))..];
            uint memberArchiveOffset = BinaryPrimitives.ReadUInt32LittleEndian(offsetField);

            if (memberArchiveOffset < headerSize || memberArchiveOffset > archiveLength || memberByteCount > archiveLength - memberArchiveOffset)
                return null;

            Span<byte> name = directoryEntryBytes[..RetailNameSize];
            string memberName = ReadName(name);
            var entry = new Member(memberArchiveOffset, memberByteCount);
            members.TryAdd(memberName, entry);
        }

        file.Source.RememberDirectory(headerSize, archiveLength);

        return members;
    }

    private static string ReadName(ReadOnlySpan<byte> bytes)
    {
        int nullTerminatorIndex = bytes.IndexOf((byte)0);

        ReadOnlySpan<byte> name = nullTerminatorIndex < 0 ? bytes : bytes[..nullTerminatorIndex];

        return ShiftJis.GetString(name);
    }

    private static void DecodeSb3(Span<byte> bytes)
    {
        for (var i = 0; i < bytes.Length; i++)
            bytes[i] = unchecked((byte)-bytes[i]);
    }

    private static void DecodeRetailHeader(Span<byte> bytes, long position)
    {
        // Each of the eight byte lanes advances modulo 256 once per round.
        ReadOnlySpan<byte> laneInitialValues =
        [
            0xfa,
            0x49,
            0x7b,
            0x1c,
            0xf9,
            0x4d,
            0x83,
            0x0a
        ];

        ReadOnlySpan<byte> step =
        [
            0x3a,
            0xe3,
            0x87,
            0xc2,
            0xbd,
            0x1e,
            0xa6,
            0xfe
        ];

        for (var i = 0; i < bytes.Length; i++, position++)
        {
            var lane = (int)(position & HeaderCipherLaneMask);
            int round = (int)((position >> HeaderCipherLaneShift) & byte.MaxValue) + 1;
            bytes[i] ^= unchecked((byte)(laneInitialValues[lane] + round * step[lane]));
        }
    }

    private static void DecodeRetailPayload(Span<byte> bytes)
    {
        // AA2 restarts the payload key for each member and leaves an incomplete final word as-is.
        ReadOnlySpan<byte> key =
        [
            0x4d,
            0x2d,
            0xbf,
            0x6a,
            0x5b,
            0x4a,
            0xce,
            0x9d,
            0xf4,
            0xa5,
            0x16,
            0x87,
            0x92,
            0x9b,
            0x13,
            0x03,
            0x8f,
            0x92,
            0x3c,
            0xf0,
            0x98,
            0x81,
            0xdb,
            0x8e,
            0x5f,
            0xb4,
            0x1d,
            0x2b,
            0x90,
            0xc9,
            0x65,
            0x00
        ];

        int encodedLength = bytes.Length - bytes.Length % sizeof(uint);

        for (var i = 0; i < encodedLength; i++)
            bytes[i] ^= key[i % key.Length];
    }

    private sealed record Archive(bool IsRetail, Dictionary<string, Member> Members);
    private readonly record struct Member(long ArchiveOffset, uint Size);

    private sealed class Pack(string path)
    {
        private Archive? _directory;
        private volatile bool _indexed;
        internal string Path { get; } = path;

        internal Archive? Directory(ArchiveFileCache files)
        {
            if (!_indexed)
                lock (this)
                {
                    if (!_indexed)
                    {
                        using ArchiveFileCache.ArchiveFile file = files.Open(Path);
                        _directory = ReadDirectory(file);
                        _indexed = true;
                    }
                }

            return _directory;
        }
    }
}