using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace AAReborn.Formats;

internal static class BinaryFormat
{
    internal static string ReadInvertedName(BinaryReader reader, int length, Encoding encoding)
    {
        const int stackLimit = 256;
        Span<byte> bytes = length <= stackLimit ? stackalloc byte[length] : new byte[length];
        reader.BaseStream.ReadExactly(bytes);

        for (var index = 0; index < bytes.Length; index++)
            bytes[index] ^= byte.MaxValue;

        return encoding.GetString(bytes.TrimEnd((byte)0));
    }

    internal static void Skip(BinaryReader reader, int byteCount)
    {
        Stream stream = reader.BaseStream;

        if (byteCount > stream.Length - stream.Position)
            throw new EndOfStreamException();

        stream.Position += byteCount;
    }

    internal static MemoryStream Open(ReadOnlyMemory<byte> bytes)
    {
        if (MemoryMarshal.TryGetArray(bytes, out ArraySegment<byte> segment) && segment.Array is { } array)
            return new MemoryStream(array, segment.Offset, segment.Count, false);

        return new MemoryStream(bytes.ToArray(), false);
    }

    internal static string ReadUnicodeName(ReadOnlySpan<byte> field)
    {
        for (var index = 0; index + sizeof(char) <= field.Length; index += sizeof(char))
        {
            if (BinaryPrimitives.ReadUInt16LittleEndian(field[index..]) == 0)
                return Encoding.Unicode.GetString(field[..index]);
        }

        return Encoding.Unicode.GetString(field);
    }
}