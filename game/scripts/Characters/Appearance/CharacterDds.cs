using System.Buffers.Binary;
using Godot;

internal static class CharacterDds
{
    internal static Error Load(Image image, byte[] bytes)
    {
        // Legacy 2D DXT files can declare fewer mip levels than their payload contains.
        // Godot requires a complete chain when mipmaps are enabled. DDS header layout:
        // https://github.com/microsoft/DirectXTex/blob/main/DirectXTex/DDS.h
        if (bytes.Length >= 128 && bytes.AsSpan(0, 4).SequenceEqual("DDS "u8) &&
            Read(bytes, 4) == 124 && Read(bytes, 76) == 32 && Read(bytes, 112) == 0)
        {
            uint code = Read(bytes, 84);
            int blockBytes = code == 0x31545844 ? 8 : code is 0x33545844 or 0x35545844 ? 16 : 0;
            uint width = Read(bytes, 16), height = Read(bytes, 12);
            if (blockBytes != 0 && width is > 0 and <= 32768 && height is > 0 and <= 32768)
            {
                long total = 0, top = 0;
                int levels = 0;
                for (uint w = width, h = height; ; w = Math.Max(1u, w / 2), h = Math.Max(1u, h / 2))
                {
                    long size = (long)Math.Max(1u, (w + 3) / 4) * Math.Max(1u, (h + 3) / 4) * blockBytes;
                    if (levels == 0)
                    {
                        top = size;
                    }

                    total += size;
                    levels++;
                    if (w == 1 && h == 1)
                    {
                        break;
                    }
                }
                if (bytes.Length - 128 == total && Read(bytes, 28) != levels)
                {
                    bytes = (byte[])bytes.Clone();
                    Write(bytes, 28, (uint)levels);
                    Write(bytes, 8, Read(bytes, 8) | 0x20000);
                }
                else if (Read(bytes, 28) > 1 && bytes.Length - 128 >= top && bytes.Length - 128 < total)
                {
                    // A valid partial chain cannot be represented by Godot Image. Keep its
                    // original top level; the caller generates the complete smaller levels.
                    bytes = bytes.AsSpan(0, checked(128 + (int)top)).ToArray();
                    Write(bytes, 28, 1);
                    Write(bytes, 8, Read(bytes, 8) & ~0x20000u);
                    Write(bytes, 108, Read(bytes, 108) & ~0x400008u);
                }
            }
        }
        var result = image.LoadDdsFromBuffer(bytes);

        return result == Error.Ok && image.IsCompressed() ? image.Decompress() : result;
    }

    private static uint Read(byte[] bytes, int offset)
    {
        return BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset, 4));
    }

    private static void Write(byte[] bytes, int offset, uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset, 4), value);
    }
}
