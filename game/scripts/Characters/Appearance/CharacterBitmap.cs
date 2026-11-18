using System.Buffers.Binary;
using Godot;

internal static class CharacterBitmap
{
    private enum Compression
    {
        Rgb = 0,
        Rle8 = 1,
        Bitfields = 3,
        AlphaBitfields = 6
    }

    private enum RleEscape : byte
    {
        EndOfLine = 0,
        EndOfBitmap = 1,
        Delta = 2
    }

    private const int MinimumHeaderBytes = 54;
    private const int CompressionOffset = 30;
    private const int DepthOffset = 28;
    private const int WidthOffset = 18;
    private const int HeightOffset = 22;
    private const int PixelDataOffset = 10;
    private const int FileHeaderBytes = 14;
    private const int ColorsOffset = 46;
    private const int PlanesOffset = 26;
    private const int AlphaDibHeaderBytes = 56;
    private const int AlphaMaskEnd = 70;
    private const int RedMaskOffset = 54;
    private const int GreenMaskOffset = 58;
    private const int BlueMaskOffset = 62;
    private const int AlphaMaskOffset = 66;
    private const int MaximumDimension = 4096;
    private const int MaximumPaletteColors = 256;
    private const int PaletteEntryBytes = 4;
    private const int RgbChannels = 3;
    private const int RgbaChannels = 4;
    private const int IndexedDepth = 8;
    private const int PackedDepth = 16;
    private const int FullDepth = 32;
    private const int MinimumDibHeaderBytes = 40;
    private const int StrideAlignmentBits = 32;
    private const int StrideAlignmentBytes = 4;

    public static Error Load(Image image, byte[] bytes)
    {
        // Some outfit mods store 32-bit ARGB rather than BGRA. Their BITFIELDS
        // masks are authoritative; the generic BMP loader reads these as BGRA.
        if (bytes.Length >= MinimumHeaderBytes && bytes.AsSpan().StartsWith("BM"u8) && (Compression)ReadInt(CompressionOffset) is Compression.Bitfields or Compression.AlphaBitfields)
        {
            return LoadBitfields(image, bytes);
        }
        if (bytes.Length < MinimumHeaderBytes || !bytes.AsSpan().StartsWith("BM"u8) || ReadUshort(DepthOffset) != IndexedDepth)
        {
            return image.LoadBmpFromBuffer(bytes);
        }

        var compression = (Compression)ReadInt(CompressionOffset);
        if (compression is not (Compression.Rgb or Compression.Rle8))
            return image.LoadBmpFromBuffer(bytes);

        int width = ReadInt(WidthOffset);
        int signedHeight = ReadInt(HeightOffset);
        int height = signedHeight == int.MinValue ? 0 : Math.Abs(signedHeight);
        int data = ReadInt(PixelDataOffset);
        long palette = (long)FileHeaderBytes + ReadInt(FileHeaderBytes);
        int colors = ReadInt(ColorsOffset);
        if (colors == 0)
        {
            colors = MaximumPaletteColors;
        }

        if (width is <= 0 or > MaximumDimension || height is <= 0 or > MaximumDimension || colors is < 1 or > MaximumPaletteColors ||
            palette < MinimumHeaderBytes || data < palette + PaletteEntryBytes * colors || data > bytes.Length)
        {
            return Error.FileCorrupt;
        }

        var indices = new byte[width * height];
        if (compression == Compression.Rgb)
        {
            int stride = (width + StrideAlignmentBytes - 1) / StrideAlignmentBytes * StrideAlignmentBytes;
            if (stride * height > bytes.Length - data)
                return Error.FileCorrupt;

            for (int row = 0; row < height; row++)
            {
                int sourceRow = signedHeight < 0 ? row : height - 1 - row;
                int sourceOffset = data + sourceRow * stride;
                var input = bytes.AsSpan(sourceOffset, width);
                var output = indices.AsSpan(row * width, width);
                input.CopyTo(output);
            }

            return ExpandPalette();
        }
        if (signedHeight < 0)
            return Error.FileCorrupt;

        int x = 0;
        int y = 0;
        while (data < bytes.Length - 1)
        {
            int count = bytes[data++];
            int value = bytes[data++];
            bool literal = false;
            if (count == 0)
            {
                switch ((RleEscape)value)
                {
                    case RleEscape.EndOfLine:
                        x = 0;
                        y++;
                        continue;
                    case RleEscape.EndOfBitmap:
                        return ExpandPalette();
                    case RleEscape.Delta:
                        if (!MoveCursor())
                        {
                            return Error.FileCorrupt;
                        }
                        continue;
                    default:
                        literal = true;
                        break;
                }
            }
            int length = literal ? value : count;
            int literalBytes = literal ? length + (length & 1) : 0;
            if (x + length > width || y >= height || literalBytes > bytes.Length - data)
            {
                return Error.FileCorrupt;
            }

            int rowOffset = (height - 1 - y) * width + x;
            var row = indices.AsSpan(rowOffset, length);
            if (literal)
            {
                bytes.AsSpan(data, length).CopyTo(row);
            }
            else
            {
                byte repeatedIndex = (byte)value;
                row.Fill(repeatedIndex);
            }

            x += length;
            data += literalBytes;
        }

        return Error.FileCorrupt;

        bool MoveCursor()
        {
            if (data > bytes.Length - sizeof(ushort))
            {
                return false;
            }

            x += bytes[data++];
            y += bytes[data++];

            return x <= width && y <= height;
        }

        ushort ReadUshort(int offset)
        {
            var field = bytes.AsSpan(offset, sizeof(ushort));

            return BinaryPrimitives.ReadUInt16LittleEndian(field);
        }

        int ReadInt(int offset)
        {
            var field = bytes.AsSpan(offset, sizeof(int));

            return BinaryPrimitives.ReadInt32LittleEndian(field);
        }

        Error ExpandPalette()
        {
            var rgb = new byte[indices.Length * RgbChannels];
            for (int i = 0; i < indices.Length; i++)
            {
                if (indices[i] >= colors)
                {
                    return Error.FileCorrupt;
                }

                int entry = (int)palette + indices[i] * PaletteEntryBytes;
                rgb[i * RgbChannels] = bytes[entry + 2];
                rgb[i * RgbChannels + 1] = bytes[entry + 1];
                rgb[i * RgbChannels + 2] = bytes[entry];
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
        ushort ReadUshort(int offset)
        {
            var field = bytes.AsSpan(offset, sizeof(ushort));

            return BinaryPrimitives.ReadUInt16LittleEndian(field);
        }

        int ReadInt(int offset)
        {
            var field = bytes.AsSpan(offset, sizeof(int));

            return BinaryPrimitives.ReadInt32LittleEndian(field);
        }

        uint ReadMask(int offset)
        {
            var field = bytes.AsSpan(offset, sizeof(uint));

            return BinaryPrimitives.ReadUInt32LittleEndian(field);
        }

        int header = ReadInt(FileHeaderBytes);
        int offset = ReadInt(PixelDataOffset);
        int width = ReadInt(WidthOffset);
        int signedHeight = ReadInt(HeightOffset);
        int depth = ReadUshort(DepthOffset);
        int height = signedHeight == int.MinValue ? 0 : Math.Abs(signedHeight);
        bool alpha = header >= AlphaDibHeaderBytes || (Compression)ReadInt(CompressionOffset) == Compression.AlphaBitfields;
        int maskEnd = alpha ? AlphaMaskEnd : AlphaMaskOffset;
        long stride = ((long)width * depth + StrideAlignmentBits - 1) / StrideAlignmentBits * StrideAlignmentBytes;
        long minimumPixelOffset = (long)FileHeaderBytes + header;
        if (header < MinimumDibHeaderBytes || width is <= 0 or > MaximumDimension || height is <= 0 or > MaximumDimension || depth is not (PackedDepth or FullDepth) ||
            ReadUshort(PlanesOffset) != 1 ||
            bytes.Length < maskEnd || offset < Math.Max(minimumPixelOffset, maskEnd) ||
            offset + stride * height > bytes.Length)
        {
            return Error.FileCorrupt;
        }

        uint red = ReadMask(RedMaskOffset);
        uint green = ReadMask(GreenMaskOffset);
        uint blue = ReadMask(BlueMaskOffset);
        uint opacity = alpha ? ReadMask(AlphaMaskOffset) : 0;
        uint all = red | green | blue | opacity;
        if (!ValidMask(red) || !ValidMask(green) || !ValidMask(blue) || (opacity != 0 && !ValidMask(opacity)) ||
            (red & (green | blue | opacity)) != 0 || (green & (blue | opacity)) != 0 || (blue & opacity) != 0 ||
            (depth == PackedDepth && all > ushort.MaxValue))
        {
            return Error.FileCorrupt;
        }

        var rgba = new byte[width * height * RgbaChannels];
        for (int y = 0; y < height; y++)
        {
            int source = checked(offset + (int)stride * (signedHeight > 0 ? height - y - 1 : y));
            for (int x = 0; x < width; x++)
            {
                int pixelOffset = depth == FullDepth ? source + x * sizeof(uint) : source + x * sizeof(ushort);
                uint pixel = depth == FullDepth ? ReadMask(pixelOffset) : ReadUshort(pixelOffset);
                int target = (y * width + x) * RgbaChannels;
                rgba[target] = Channel(pixel, red);
                rgba[target + 1] = Channel(pixel, green);
                rgba[target + 2] = Channel(pixel, blue);
                rgba[target + 3] = opacity == 0 ? byte.MaxValue : Channel(pixel, opacity);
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

            return (byte)(((ulong)((pixel & mask) >> shift) * byte.MaxValue + maximum / 2) / maximum);
        }
    }
}
