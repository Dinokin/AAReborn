using System.Buffers.Binary;
using Godot;

internal static class CharacterBitmap
{
    public static Error Load(Image image, byte[] bytes)
    {
        // Some outfit mods store 32-bit ARGB rather than BGRA. Their BITFIELDS
        // masks are authoritative; the generic BMP loader reads these as BGRA.
        if (bytes.Length >= 54 && bytes.AsSpan().StartsWith("BM"u8) && ReadInt(30) is 3 or 6)
        {
            return LoadBitfields(image, bytes);
        }
        // AAUnlimited highlight maps can use Windows BI_RLE8, which Godot's BMP reader does not handle.
        if (bytes.Length < 54 || !bytes.AsSpan().StartsWith("BM"u8) || ReadInt(30) != 1 ||
            BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(28)) != 8)
        {
            return image.LoadBmpFromBuffer(bytes);
        }

        int width = ReadInt(18);
        int height = ReadInt(22);
        int data = ReadInt(10);
        long palette = 14L + ReadInt(14);
        int colors = ReadInt(46);
        if (colors == 0)
        {
            colors = 256;
        }

        if (width is <= 0 or > 4096 || height is <= 0 or > 4096 || colors is < 1 or > 256 ||
            palette < 54 || data < palette + 4 * colors || data > bytes.Length)
        {
            return Error.FileCorrupt;
        }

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
                {
                    return ExpandPalette();
                }

                if (value == 2)
                {
                    if (data > bytes.Length - 2)
                    {
                        return Error.FileCorrupt;
                    }

                    x += bytes[data++];
                    y += bytes[data++];
                    if (x > width || y > height)
                    {
                        return Error.FileCorrupt;
                    }

                    continue;
                }
            }
            int length = count == 0 ? value : count;
            int literalBytes = count == 0 ? length + (length & 1) : 0;
            if (x + length > width || y >= height || literalBytes > bytes.Length - data)
            {
                return Error.FileCorrupt;
            }

            var row = indices.AsSpan((height - 1 - y) * width + x, length);
            if (count == 0)
            {
                bytes.AsSpan(data, length).CopyTo(row);
            }
            else
            {
                row.Fill((byte)value);
            }

            x += length;
            data += literalBytes;
        }

        return Error.FileCorrupt;

        int ReadInt(int offset)
        {
            return BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset, 4));
        }

        Error ExpandPalette()
        {
            var rgb = new byte[indices.Length * 3];
            for (int i = 0; i < indices.Length; i++)
            {
                if (indices[i] >= colors)
                {
                    return Error.FileCorrupt;
                }

                int entry = (int)palette + indices[i] * 4;
                rgb[i * 3] = bytes[entry + 2];
                rgb[i * 3 + 1] = bytes[entry + 1];
                rgb[i * 3 + 2] = bytes[entry];
            }
            image.SetData(
                width,
                height,
                false,
                Image.Format.Rgb8,
                rgb);

            return Error.Ok;
        }
    }

    private static Error LoadBitfields(Image image, byte[] bytes)
    {
        int ReadInt(int offset)
        {
            return BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset, 4));
        }

        uint ReadMask(int offset)
        {
            return BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset, 4));
        }

        int header = ReadInt(14), offset = ReadInt(10), width = ReadInt(18), signedHeight = ReadInt(22);
        int depth = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(28, 2));
        int height = signedHeight == int.MinValue ? 0 : Math.Abs(signedHeight);
        bool alpha = header >= 56 || ReadInt(30) == 6;
        int maskEnd = alpha ? 70 : 66;
        long stride = ((long)width * depth + 31) / 32 * 4;
        if (header < 40 || width is <= 0 or > 4096 || height is <= 0 or > 4096 || depth is not (16 or 32) ||
            BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(26, 2)) != 1 ||
            bytes.Length < maskEnd || offset < Math.Max(14L + header, maskEnd) ||
            offset + stride * height > bytes.Length)
        {
            return Error.FileCorrupt;
        }

        uint red = ReadMask(54), green = ReadMask(58), blue = ReadMask(62), opacity = alpha ? ReadMask(66) : 0;
        uint all = red | green | blue | opacity;
        if (!ValidMask(red) || !ValidMask(green) || !ValidMask(blue) || (opacity != 0 && !ValidMask(opacity)) ||
            (red & (green | blue | opacity)) != 0 || (green & (blue | opacity)) != 0 || (blue & opacity) != 0 ||
            (depth == 16 && all > ushort.MaxValue))
        {
            return Error.FileCorrupt;
        }

        var rgba = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            int source = checked(offset + (int)stride * (signedHeight > 0 ? height - y - 1 : y));
            for (int x = 0; x < width; x++)
            {
                uint pixel = depth == 32 ? ReadMask(source + x * 4) :
                    BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(source + x * 2, 2));
                int target = (y * width + x) * 4;
                rgba[target] = Channel(pixel, red);
                rgba[target + 1] = Channel(pixel, green);
                rgba[target + 2] = Channel(pixel, blue);
                rgba[target + 3] = opacity == 0 ? (byte)255 : Channel(pixel, opacity);
            }
        }
        image.SetData(
            width,
            height,
            false,
            Image.Format.Rgba8,
            rgba);

        return Error.Ok;

        static bool ValidMask(uint mask)
        {
            if (mask == 0)
            {
                return false;
            }

            uint bits = mask >> System.Numerics.BitOperations.TrailingZeroCount(mask);

            return (bits & (bits + 1)) == 0;
        }

        static byte Channel(uint pixel, uint mask)
        {
            int shift = System.Numerics.BitOperations.TrailingZeroCount(mask);
            uint maximum = mask >> shift;

            return (byte)(((ulong)((pixel & mask) >> shift) * 255 + maximum / 2) / maximum);
        }
    }
}
