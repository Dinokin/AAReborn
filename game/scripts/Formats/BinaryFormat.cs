using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace AAReborn.Formats;

internal static class BinaryFormat
{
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