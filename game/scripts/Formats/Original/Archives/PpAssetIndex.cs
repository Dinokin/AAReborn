using System.Buffers.Binary;
using System.Text;
using AAReborn.Storage.Installation;
using Microsoft.Win32.SafeHandles;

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

    private readonly IInstallationFiles _files;
    private readonly Dictionary<string, Archive> archives = new(StringComparer.OrdinalIgnoreCase);

    private readonly record struct Member(long ArchiveOffset, uint Size);

    private sealed record Archive(
        long Length,
        DateTime Modified,
        ArchiveFileVersion? Version,
        bool IsRetail,
        Dictionary<string, Member> Members);

    public PpAssetIndex(string installationRoot) : this(new DesktopInstallationFiles(Path.Combine(installationRoot, "data")))
    {
    }

    internal PpAssetIndex(IInstallationFiles files)
    {
        _files = files;
    }

    internal IEnumerable<string> Packs(string prefix)
    {
        return _files.FilesIn(_files.DataDirectory)
            .Where(path => path.EndsWith(".pp", OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            .Select(
                path => Path.GetFileNameWithoutExtension(path))
            .Where(
                name => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal);
    }

    public byte[]? Read(string pack, string member)
    {
        return Read(pack, member, null);
    }

    internal byte[]? Read(string pack, string member, ArchiveFileCache? handles)
    {
        if (string.IsNullOrWhiteSpace(pack) || pack.IndexOfAny(['/', '\\', ':']) >= 0)
        {
            return null;
        }
        var invalidFileNameCharacters = Path.GetInvalidFileNameChars();
        if (pack.IndexOfAny(invalidFileNameCharacters) >= 0)
        {
            return null;
        }

        if (!pack.EndsWith(".pp", StringComparison.OrdinalIgnoreCase))
        {
            pack += ".pp";
        }

        try
        {
            string archivePath = Path.Combine(_files.DataDirectory, pack);
            using var file = ArchiveFileCache.Open(_files, archivePath, handles);
            Archive? archive;
            lock (archives)
            {
                var modified = File.GetLastWriteTimeUtc(file.Handle);
                if (!archives.TryGetValue(pack, out archive) || archive.Length != RandomAccess.GetLength(file.Handle) || archive.Modified != modified || archive.Version != file.Version)
                {
                    lock (file)
                        archive = ReadDirectory(file, modified);

                    if (archive is null)
                    {
                        archives.Remove(pack);

                        return null;
                    }

                    archives[pack] = archive;
                }
            }

            if (!archive.Members.TryGetValue(member, out var entry) || entry.Size > Array.MaxLength)
            {
                return null;
            }

            var bytes = file.ReadBytes(entry.ArchiveOffset, (int)entry.Size);
            if (archive.IsRetail)
            {
                DecodeRetailPayload(bytes);
            }
            else
            {
                DecodeSb3(bytes);
            }

            return bytes;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static Archive? ReadDirectory(ArchiveFileCache.ArchiveFile file, DateTime modified)
    {
        // The lease owns the descriptor. Only the directory scan needs a buffered stream.
        using var stream = new FileStream(new SafeFileHandle(file.Handle.DangerousGetHandle(), ownsHandle: false), FileAccess.Read);
        stream.Position = 0;
        if (stream.Length < Sb3HeaderPrefixSize)
        {
            return null;
        }

        Span<byte> prefix = stackalloc byte[Sb3HeaderPrefixSize];
        stream.ReadExactly(prefix);
        bool isRetail = prefix.SequenceEqual("[PPVER]\0"u8);
        var members = isRetail ? ReadRetailDirectory(stream) : ReadSb3Directory(stream, prefix);

        return members is null ? null : new Archive(
            stream.Length,
            modified,
            file.Version,
            isRetail,
            members);
    }

    private static Dictionary<string, Member>? ReadSb3Directory(FileStream stream, ReadOnlySpan<byte> prefix)
    {
        int memberCount = BinaryPrimitives.ReadInt32LittleEndian(prefix);
        var declaredSizeField = prefix[sizeof(int)..];
        uint declaredSize = BinaryPrimitives.ReadUInt32LittleEndian(declaredSizeField);
        long sizeTable = Sb3HeaderPrefixSize + (long)memberCount * Sb3NameSize;
        long payloadOffset = sizeTable + (long)memberCount * sizeof(uint);
        long archiveLength = stream.Length;
        if (memberCount <= 0 || payloadOffset > archiveLength || declaredSize != archiveLength - payloadOffset)
        {
            return null;
        }

        var members = new Dictionary<string, Member>(StringComparer.OrdinalIgnoreCase);
        Span<byte> name = stackalloc byte[Sb3NameSize];
        Span<byte> sizeBytes = stackalloc byte[sizeof(uint)];
        for (int i = 0; i < memberCount; i++)
        {
            stream.Position = sizeTable + (long)i * sizeof(uint);
            stream.ReadExactly(sizeBytes);
            uint memberByteCount = BinaryPrimitives.ReadUInt32LittleEndian(sizeBytes);
            if (memberByteCount > archiveLength - payloadOffset)
            {
                return null;
            }

            stream.Position = Sb3HeaderPrefixSize + (long)i * Sb3NameSize;
            stream.ReadExactly(name);
            DecodeSb3(name);
            global::System.Collections.Generic.Dictionary<string, global::AAReborn.Formats.Original.Archives.PpAssetIndex.Member> memberIndex = members;
            string memberName = ReadName(name);
            var entry = new Member(payloadOffset, memberByteCount);
            memberIndex.TryAdd(memberName, entry);
            payloadOffset += memberByteCount;
        }

        return payloadOffset == archiveLength ? members : null;
    }

    private static Dictionary<string, Member>? ReadRetailDirectory(FileStream stream)
    {
        long archiveLength = stream.Length;
        if (archiveLength < RetailDirectoryOffset + sizeof(uint))
        {
            return null;
        }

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
        {
            return null;
        }

        stream.Position = headerSize - sizeof(uint);
        stream.ReadExactly(headerFieldBytes);
        DecodeRetailHeader(headerFieldBytes, 0);
        if (BinaryPrimitives.ReadUInt32LittleEndian(headerFieldBytes) != headerSize)
        {
            return null;
        }

        stream.Position = RetailDirectoryOffset;
        var members = new Dictionary<string, Member>(StringComparer.OrdinalIgnoreCase);
        Span<byte> directoryEntryBytes = stackalloc byte[RetailEntrySize];
        for (int i = 0; i < memberCount; i++)
        {
            stream.ReadExactly(directoryEntryBytes);
            long recordOffset = (long)i * RetailEntrySize;
            DecodeRetailHeader(directoryEntryBytes, recordOffset);
            var sizeField = directoryEntryBytes[RetailNameSize..];
            uint memberByteCount = BinaryPrimitives.ReadUInt32LittleEndian(sizeField);
            var offsetField = directoryEntryBytes[(RetailNameSize + sizeof(uint))..];
            uint memberArchiveOffset = BinaryPrimitives.ReadUInt32LittleEndian(offsetField);
            if (memberArchiveOffset < headerSize || memberArchiveOffset > archiveLength || memberByteCount > archiveLength - memberArchiveOffset)
            {
                return null;
            }

            global::System.Collections.Generic.Dictionary<string, global::AAReborn.Formats.Original.Archives.PpAssetIndex.Member> memberIndex = members;
            var name = directoryEntryBytes[..RetailNameSize];
            string memberName = ReadName(name);
            var entry = new Member(memberArchiveOffset, memberByteCount);
            memberIndex.TryAdd(memberName, entry);
        }

        return members;
    }

    private static string ReadName(ReadOnlySpan<byte> bytes)
    {
        int nullTerminatorIndex = bytes.IndexOf((byte)0);

        var name = nullTerminatorIndex < 0 ? bytes : bytes[..nullTerminatorIndex];

        return ShiftJis.GetString(name);
    }

    private static void DecodeSb3(Span<byte> bytes)
    {
        for (int i = 0; i < bytes.Length; i++)
        {
            bytes[i] = unchecked((byte)-bytes[i]);
        }
    }

    private static void DecodeRetailHeader(Span<byte> bytes, long position)
    {
        // Each of the eight byte lanes advances modulo 256 once per round.
        ReadOnlySpan<byte> laneInitialValues = [0xfa, 0x49, 0x7b, 0x1c, 0xf9, 0x4d, 0x83, 0x0a];
        ReadOnlySpan<byte> step = [0x3a, 0xe3, 0x87, 0xc2, 0xbd, 0x1e, 0xa6, 0xfe];
        for (int i = 0; i < bytes.Length; i++, position++)
        {
            int lane = (int)(position & HeaderCipherLaneMask);
            int round = (int)((position >> HeaderCipherLaneShift) & byte.MaxValue) + 1;
            bytes[i] ^= unchecked((byte)(laneInitialValues[lane] + round * step[lane]));
        }
    }

    private static void DecodeRetailPayload(Span<byte> bytes)
    {
        // AA2 restarts the payload key for each member and leaves an incomplete final word as-is.
        ReadOnlySpan<byte> key =
        [
            0x4d, 0x2d, 0xbf, 0x6a, 0x5b, 0x4a, 0xce, 0x9d,
            0xf4, 0xa5, 0x16, 0x87, 0x92, 0x9b, 0x13, 0x03,
            0x8f, 0x92, 0x3c, 0xf0, 0x98, 0x81, 0xdb, 0x8e,
            0x5f, 0xb4, 0x1d, 0x2b, 0x90, 0xc9, 0x65, 0x00,
        ];
        int encodedLength = bytes.Length - bytes.Length % sizeof(uint);
        for (int i = 0; i < encodedLength; i++)
        {
            bytes[i] ^= key[i % key.Length];
        }
    }
}
