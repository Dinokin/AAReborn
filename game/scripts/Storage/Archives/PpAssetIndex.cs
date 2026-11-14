using System.Buffers.Binary;
using System.Text;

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

    private readonly string dataDirectory;
    private readonly Dictionary<string, Archive> archives = new(StringComparer.OrdinalIgnoreCase);

    private readonly record struct Member(long Offset, uint Size);

    private sealed record Archive(
        long Length,
        DateTime Modified,
        bool IsRetail,
        Dictionary<string, Member> Members);

    public PpAssetIndex(string installationRoot)
    {
        dataDirectory = Path.Combine(installationRoot, "data");
    }

    internal IEnumerable<string> Packs(string prefix)
    {
        return Directory.EnumerateFiles(dataDirectory, "*.pp")
            .Select(
                path => Path.GetFileNameWithoutExtension(path))
            .Where(
                name => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal);
    }

    public byte[]? Read(string pack, string member)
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
            string archivePath = Path.Combine(dataDirectory, pack);
            using var stream = File.OpenRead(archivePath);
            Archive? archive;
            lock (archives)
            {
                var modified = File.GetLastWriteTimeUtc(stream.SafeFileHandle);
                if (!archives.TryGetValue(pack, out archive) || archive.Length != stream.Length || archive.Modified != modified)
                {
                    archive = ReadDirectory(stream, modified);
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

            stream.Position = entry.Offset;
            var bytes = new byte[(int)entry.Size];
            stream.ReadExactly(bytes);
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

    private static Archive? ReadDirectory(FileStream stream, DateTime modified)
    {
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
            isRetail,
            members);
    }

    private static Dictionary<string, Member>? ReadSb3Directory(FileStream stream, ReadOnlySpan<byte> prefix)
    {
        int count = BinaryPrimitives.ReadInt32LittleEndian(prefix);
        var declaredSizeField = prefix[sizeof(int)..];
        uint declaredSize = BinaryPrimitives.ReadUInt32LittleEndian(declaredSizeField);
        long sizeTable = Sb3HeaderPrefixSize + (long)count * Sb3NameSize;
        long payloadOffset = sizeTable + (long)count * sizeof(uint);
        long length = stream.Length;
        if (count <= 0 || payloadOffset > length || declaredSize != length - payloadOffset)
        {
            return null;
        }

        var members = new Dictionary<string, Member>(StringComparer.OrdinalIgnoreCase);
        Span<byte> name = stackalloc byte[Sb3NameSize];
        Span<byte> sizeBytes = stackalloc byte[sizeof(uint)];
        for (int i = 0; i < count; i++)
        {
            stream.Position = sizeTable + (long)i * sizeof(uint);
            stream.ReadExactly(sizeBytes);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(sizeBytes);
            if (size > length - payloadOffset)
            {
                return null;
            }

            stream.Position = Sb3HeaderPrefixSize + (long)i * Sb3NameSize;
            stream.ReadExactly(name);
            DecodeSb3(name);
            global::System.Collections.Generic.Dictionary<string, global::PpAssetIndex.Member> receiverMembers = members;
            string computedKey = ReadName(name);
            var entry = new Member(payloadOffset, size);
            receiverMembers.TryAdd(computedKey, entry);
            payloadOffset += size;
        }

        return payloadOffset == length ? members : null;
    }

    private static Dictionary<string, Member>? ReadRetailDirectory(FileStream stream)
    {
        long length = stream.Length;
        if (length < RetailDirectoryOffset + sizeof(uint))
        {
            return null;
        }

        // The flag, count, directory and footer each start a separate header cipher stream.
        stream.Position = RetailFlagOffset;
        Span<byte> flag = stackalloc byte[1];
        Span<byte> field = stackalloc byte[sizeof(uint)];
        stream.ReadExactly(flag);
        DecodeRetailHeader(flag, 0);
        stream.ReadExactly(field);
        DecodeRetailHeader(field, 0);
        int count = BinaryPrimitives.ReadInt32LittleEndian(field);
        long headerSize = RetailDirectoryOffset + (long)count * RetailEntrySize + sizeof(uint);
        if (flag[0] != 1 || count <= 0 || headerSize > length)
        {
            return null;
        }

        stream.Position = headerSize - sizeof(uint);
        stream.ReadExactly(field);
        DecodeRetailHeader(field, 0);
        if (BinaryPrimitives.ReadUInt32LittleEndian(field) != headerSize)
        {
            return null;
        }

        stream.Position = RetailDirectoryOffset;
        var members = new Dictionary<string, Member>(StringComparer.OrdinalIgnoreCase);
        Span<byte> record = stackalloc byte[RetailEntrySize];
        for (int i = 0; i < count; i++)
        {
            stream.ReadExactly(record);
            long recordOffset = (long)i * RetailEntrySize;
            DecodeRetailHeader(record, recordOffset);
            var sizeField = record[RetailNameSize..];
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(sizeField);
            var offsetField = record[(RetailNameSize + sizeof(uint))..];
            uint offset = BinaryPrimitives.ReadUInt32LittleEndian(offsetField);
            if (offset < headerSize || offset > length || size > length - offset)
            {
                return null;
            }

            global::System.Collections.Generic.Dictionary<string, global::PpAssetIndex.Member> receiverMembers2 = members;
            var name = record[..RetailNameSize];
            string computedKey2 = ReadName(name);
            var entry = new Member(offset, size);
            receiverMembers2.TryAdd(computedKey2, entry);
        }

        return members;
    }

    private static string ReadName(ReadOnlySpan<byte> bytes)
    {
        int end = bytes.IndexOf((byte)0);

        var name = end < 0 ? bytes : bytes[..end];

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
        ReadOnlySpan<byte> start = [0xfa, 0x49, 0x7b, 0x1c, 0xf9, 0x4d, 0x83, 0x0a];
        ReadOnlySpan<byte> step = [0x3a, 0xe3, 0x87, 0xc2, 0xbd, 0x1e, 0xa6, 0xfe];
        for (int i = 0; i < bytes.Length; i++, position++)
        {
            int lane = (int)(position & HeaderCipherLaneMask);
            int round = (int)((position >> HeaderCipherLaneShift) & byte.MaxValue) + 1;
            bytes[i] ^= unchecked((byte)(start[lane] + round * step[lane]));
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
