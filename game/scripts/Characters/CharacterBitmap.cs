using System.Buffers.Binary;
using Godot;

internal static class CharacterBitmap
{
    public static Error Load(Image image, byte[] bytes)
    {
        // AAUnlimited highlight maps can use Windows BI_RLE8, which Godot's BMP reader does not handle.
        if (bytes.Length < 54 || !bytes.AsSpan().StartsWith("BM"u8) || ReadInt(30) != 1 ||
            BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(28)) != 8)
            return image.LoadBmpFromBuffer(bytes);

        int width = ReadInt(18);
        int height = ReadInt(22);
        int data = ReadInt(10);
        long palette = 14L + ReadInt(14);
        int colors = ReadInt(46);
        if (colors == 0)
            colors = 256;
        if (width is <= 0 or > 4096 || height is <= 0 or > 4096 || colors is < 1 or > 256 ||
            palette < 54 || data < palette + 4 * colors || data > bytes.Length)
            return Error.FileCorrupt;

        var indices = new byte[width * height];
        int x = 0;
        int y = 0;
        while (data < bytes.Length - 1)
        {
            int count = bytes[data++];
            int value = bytes[data++];
            if (count == 0)
            {
                if (value == 0)
                {
                    x = 0;
                    y++;
                    continue;
                }
                if (value == 1)
                    return ExpandPalette();
                if (value == 2)
                {
                    if (data > bytes.Length - 2)
                        return Error.FileCorrupt;
                    x += bytes[data++];
                    y += bytes[data++];
                    if (x > width || y > height)
                        return Error.FileCorrupt;
                    continue;
                }
            }
            int length = count == 0 ? value : count;
            int literalBytes = count == 0 ? length + (length & 1) : 0;
            if (x + length > width || y >= height || literalBytes > bytes.Length - data)
                return Error.FileCorrupt;
            var row = indices.AsSpan((height - 1 - y) * width + x, length);
            if (count == 0)
                bytes.AsSpan(data, length).CopyTo(row);
            else
                row.Fill((byte)value);
            x += length;
            data += literalBytes;
        }
        return Error.FileCorrupt;

        int ReadInt(int offset) => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset, 4));

        Error ExpandPalette()
        {
            var rgb = new byte[indices.Length * 3];
            for (int i = 0; i < indices.Length; i++)
            {
                if (indices[i] >= colors)
                    return Error.FileCorrupt;
                int entry = (int)palette + indices[i] * 4;
                rgb[i * 3] = bytes[entry + 2];
                rgb[i * 3 + 1] = bytes[entry + 1];
                rgb[i * 3 + 2] = bytes[entry];
            }
            image.SetData(width, height, false, Image.Format.Rgb8, rgb);
            return Error.Ok;
        }
    }
}
