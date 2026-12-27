using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Formats.Original.Textures;

internal static class CharacterBitmap
{
    internal const int SignatureAndSizeBytes = sizeof(ushort) + sizeof(uint);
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

    internal static void ValidateOverrideHeader(ReadOnlySpan<byte> header, long length)
    {
        if (header.Length < SignatureAndSizeBytes || !header.StartsWith("BM"u8) || BinaryPrimitives.ReadUInt32LittleEndian(header[sizeof(ushort)..]) != length)
            throw new InvalidDataException("Invalid override bitmap.");
    }

    internal static byte[] RestoreSignature(byte[] bytes, bool requiresInfoHeader = false)
    {
        if (bytes.Length < MinimumHeaderBytes || bytes[0] != 0 || bytes[1] != 0 || (requiresInfoHeader && BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(FileHeaderBytes)) != MinimumDibHeaderBytes))
            return bytes;

        var restored = (byte[])bytes.Clone();
        "BM"u8.CopyTo(restored);

        return restored;
    }

    internal static bool HasUnusedAlpha(ReadOnlySpan<byte> bitmap)
    {
        // A 32-bit BITMAPINFOHEADER with BI_RGB can carry BGRX pixels. Never reinterpret explicit masks or varying alpha.
        if (bitmap.Length < MinimumHeaderBytes || !bitmap.StartsWith("BM"u8) || BinaryPrimitives.ReadInt32LittleEndian(bitmap[FileHeaderBytes..]) != MinimumDibHeaderBytes || BinaryPrimitives.ReadUInt16LittleEndian(bitmap[DepthOffset..]) != FullDepth || BinaryPrimitives.ReadInt32LittleEndian(bitmap[CompressionOffset..]) != (int)Compression.Rgb)
            return false;

        int start = BinaryPrimitives.ReadInt32LittleEndian(bitmap[PixelDataOffset..]);
        int width = BinaryPrimitives.ReadInt32LittleEndian(bitmap[WidthOffset..]);
        long height = Math.Abs((long)BinaryPrimitives.ReadInt32LittleEndian(bitmap[HeightOffset..]));

        if (start < MinimumHeaderBytes || width is <= 0 or > MaximumDimension || height is <= 0 or > MaximumDimension || width * height * RgbaChannels > bitmap.Length - start)
            return false;

        int pixelBytes = width * (int)height * RgbaChannels;

        if (BitConverter.IsLittleEndian)
        {
            const uint MaximumBgr = 0x00ffffff;
            ReadOnlySpan<uint> pixels = MemoryMarshal.Cast<byte, uint>(bitmap.Slice(start, pixelBytes));

            return !pixels.ContainsAnyExceptInRange(0u, MaximumBgr);
        }

        int end = start + pixelBytes;

        for (int index = start + RgbChannels; index < end; index += RgbaChannels)
        {
            if (bitmap[index] != 0)
                return false;
        }

        return true;
    }

    public static Error Load(Image image, byte[] bitmapBytes)
    {
        if (bitmapBytes.Length < MinimumHeaderBytes || !bitmapBytes.AsSpan().StartsWith("BM"u8))
            return image.LoadBmpFromBuffer(bitmapBytes);

        // Some outfit mods store 32-bit ARGB rather than BGRA. Their BITFIELDS
        // masks are authoritative; the generic BMP loader reads these as BGRA.
        var compression = (Compression)ReadInt(CompressionOffset);

        if (compression is Compression.Bitfields or Compression.AlphaBitfields)
            return LoadBitfields(image, bitmapBytes, compression);

        if (ReadUshort(DepthOffset) != IndexedDepth || compression is not (Compression.Rgb or Compression.Rle8))
            return image.LoadBmpFromBuffer(bitmapBytes);

        int width = ReadInt(WidthOffset);
        int signedHeight = ReadInt(HeightOffset);
        int height = signedHeight == int.MinValue ? 0 : Math.Abs(signedHeight);
        int pixelDataCursor = ReadInt(PixelDataOffset);
        long palette = (long)FileHeaderBytes + ReadInt(FileHeaderBytes);
        int colors = ReadInt(ColorsOffset);

        if (colors == 0)
            colors = MaximumPaletteColors;

        if (width is <= 0 or > MaximumDimension || height is <= 0 or > MaximumDimension || colors is < 1 or > MaximumPaletteColors || palette < MinimumHeaderBytes || pixelDataCursor < palette + PaletteEntryBytes * colors || pixelDataCursor > bitmapBytes.Length)
            return Error.FileCorrupt;

        if (compression == Compression.Rgb)
        {
            int stride = (width + StrideAlignmentBytes - 1) / StrideAlignmentBytes * StrideAlignmentBytes;

            if (stride * height > bitmapBytes.Length - pixelDataCursor)
                return Error.FileCorrupt;

            var rgb = new byte[width * height * RgbChannels];

            for (var row = 0; row < height; row++)
            {
                int sourceRow = signedHeight < 0 ? row : height - 1 - row;
                Span<byte> input = bitmapBytes.AsSpan(pixelDataCursor + sourceRow * stride, width);

                if (!Expand(input, rgb.AsSpan(row * width * RgbChannels)))
                    return Error.FileCorrupt;
            }

            image.SetData(width, height, false, Image.Format.Rgb8, rgb);

            return Error.Ok;
        }

        if (signedHeight < 0)
            return Error.FileCorrupt;

        var decoded = new byte[width * height * RgbChannels];
        Span<byte> repeated = stackalloc byte[byte.MaxValue];
        var firstColor = (int)palette;

        // Delta commands and early termination leave skipped pixels at palette index zero.
        if (bitmapBytes[firstColor] != 0 || bitmapBytes[firstColor + 1] != 0 || bitmapBytes[firstColor + 2] != 0)
            for (var offset = 0; offset < decoded.Length; offset += RgbChannels)
            {
                decoded[offset] = bitmapBytes[firstColor + 2];
                decoded[offset + 1] = bitmapBytes[firstColor + 1];
                decoded[offset + 2] = bitmapBytes[firstColor];
            }

        var pixelX = 0;
        var bottomUpRow = 0;

        while (pixelDataCursor < bitmapBytes.Length - 1)
        {
            int runCount = bitmapBytes[pixelDataCursor++];
            int runValue = bitmapBytes[pixelDataCursor++];
            var literal = false;

            if (runCount == 0)
                switch ((RleEscape)runValue)
                {
                    case RleEscape.EndOfLine:
                        pixelX = 0;
                        bottomUpRow++;

                        continue;
                    case RleEscape.EndOfBitmap:
                        image.SetData(width, height, false, Image.Format.Rgb8, decoded);

                        return Error.Ok;
                    case RleEscape.Delta:
                        if (!MoveCursor())
                            return Error.FileCorrupt;

                        continue;
                    default:
                        literal = true;

                        break;
                }

            int runLength = literal ? runValue : runCount;
            int literalBytes = literal ? runLength + (runLength & 1) : 0;

            if (pixelX + runLength > width || bottomUpRow >= height || literalBytes > bitmapBytes.Length - pixelDataCursor)
                return Error.FileCorrupt;

            int rowOffset = (height - 1 - bottomUpRow) * width + pixelX;

            if (!literal)
                repeated[..runLength].Fill((byte)runValue);

            if (!Expand(literal ? bitmapBytes.AsSpan(pixelDataCursor, runLength) : repeated[..runLength], decoded.AsSpan(rowOffset * RgbChannels)))
                return Error.FileCorrupt;

            pixelX += runLength;
            pixelDataCursor += literalBytes;
        }

        return Error.FileCorrupt;

        bool MoveCursor()
        {
            if (pixelDataCursor > bitmapBytes.Length - sizeof(ushort))
                return false;

            pixelX += bitmapBytes[pixelDataCursor++];
            bottomUpRow += bitmapBytes[pixelDataCursor++];

            return pixelX <= width && bottomUpRow <= height;
        }

        ushort ReadUshort(int byteOffset)
        {
            Span<byte> headerField = bitmapBytes.AsSpan(byteOffset, sizeof(ushort));

            return BinaryPrimitives.ReadUInt16LittleEndian(headerField);
        }

        int ReadInt(int byteOffset)
        {
            Span<byte> headerField = bitmapBytes.AsSpan(byteOffset, sizeof(int));

            return BinaryPrimitives.ReadInt32LittleEndian(headerField);
        }

        bool Expand(ReadOnlySpan<byte> input, Span<byte> rgb)
        {
            for (var pixel = 0; pixel < input.Length; pixel++)
            {
                if (input[pixel] >= colors)
                    return false;

                int entry = (int)palette + input[pixel] * PaletteEntryBytes;
                rgb[pixel * RgbChannels] = bitmapBytes[entry + 2];
                rgb[pixel * RgbChannels + 1] = bitmapBytes[entry + 1];
                rgb[pixel * RgbChannels + 2] = bitmapBytes[entry];
            }

            return true;
        }
    }

    private static Error LoadBitfields(Image image, byte[] bitmapBytes, Compression compression)
    {
        ushort ReadUshort(int byteOffset)
        {
            Span<byte> fieldBytes = bitmapBytes.AsSpan(byteOffset, sizeof(ushort));

            return BinaryPrimitives.ReadUInt16LittleEndian(fieldBytes);
        }

        int ReadInt(int byteOffset)
        {
            Span<byte> fieldBytes = bitmapBytes.AsSpan(byteOffset, sizeof(int));

            return BinaryPrimitives.ReadInt32LittleEndian(fieldBytes);
        }

        uint ReadUInt32(int byteOffset)
        {
            Span<byte> fieldBytes = bitmapBytes.AsSpan(byteOffset, sizeof(uint));

            return BinaryPrimitives.ReadUInt32LittleEndian(fieldBytes);
        }

        int header = ReadInt(FileHeaderBytes);
        int pixelDataOffset = ReadInt(PixelDataOffset);
        int width = ReadInt(WidthOffset);
        int signedHeight = ReadInt(HeightOffset);
        int depth = ReadUshort(DepthOffset);
        int height = signedHeight == int.MinValue ? 0 : Math.Abs(signedHeight);
        bool alpha = header >= AlphaDibHeaderBytes || compression == Compression.AlphaBitfields;
        int maskEnd = alpha ? AlphaMaskEnd : AlphaMaskOffset;
        long stride = ((long)width * depth + StrideAlignmentBits - 1) / StrideAlignmentBits * StrideAlignmentBytes;
        long minimumPixelOffset = (long)FileHeaderBytes + header;

        if (header < MinimumDibHeaderBytes || width is <= 0 or > MaximumDimension || height is <= 0 or > MaximumDimension || depth is not (PackedDepth or FullDepth) || ReadUshort(PlanesOffset) != 1 || bitmapBytes.Length < maskEnd || pixelDataOffset < Math.Max(minimumPixelOffset, maskEnd) || pixelDataOffset + stride * height > bitmapBytes.Length)
            return Error.FileCorrupt;

        uint red = ReadUInt32(RedMaskOffset);
        uint green = ReadUInt32(GreenMaskOffset);
        uint blue = ReadUInt32(BlueMaskOffset);
        uint opacity = alpha ? ReadUInt32(AlphaMaskOffset) : 0;
        var redChannel = new BitmapChannel(red);
        var greenChannel = new BitmapChannel(green);
        var blueChannel = new BitmapChannel(blue);
        var alphaChannel = new BitmapChannel(opacity);
        uint all = red | green | blue | opacity;

        if (!redChannel.IsValid || !greenChannel.IsValid || !blueChannel.IsValid || (opacity != 0 && !alphaChannel.IsValid) || (red & (green | blue | opacity)) != 0 || (green & (blue | opacity)) != 0 || (blue & opacity) != 0 || (depth == PackedDepth && all > ushort.MaxValue))
            return Error.FileCorrupt;

        using var destination = Image.CreateEmpty(width, height, false, Image.Format.Rgba8);
        using var mapped = new NativeFace.ImagePixels(destination);
        Span<byte> rgba = mapped.Pixels;

        int rowBytes = width * RgbaChannels;
        bool bgra = red == 0x00ff0000 && green == 0x0000ff00 && blue == 0x000000ff && opacity == 0xff000000;

        for (var pixelY = 0; pixelY < height; pixelY++)
        {
            int sourceRowOffset = checked(pixelDataOffset + (int)stride * (signedHeight > 0 ? height - pixelY - 1 : pixelY));

            if (bgra)
            {
                CopyBgraRow(bitmapBytes.AsSpan(sourceRowOffset, rowBytes), rgba.Slice(pixelY * rowBytes, rowBytes));

                continue;
            }

            for (var pixelX = 0; pixelX < width; pixelX++)
            {
                int pixelOffset = depth == FullDepth ? sourceRowOffset + pixelX * sizeof(uint) : sourceRowOffset + pixelX * sizeof(ushort);
                uint pixel = depth == FullDepth ? ReadUInt32(pixelOffset) : ReadUshort(pixelOffset);
                int rgbaPixelOffset = (pixelY * width + pixelX) * RgbaChannels;
                rgba[rgbaPixelOffset] = redChannel.Read(pixel);
                rgba[rgbaPixelOffset + 1] = greenChannel.Read(pixel);
                rgba[rgbaPixelOffset + 2] = blueChannel.Read(pixel);
                rgba[rgbaPixelOffset + 3] = opacity == 0 ? byte.MaxValue : alphaChannel.Read(pixel);
            }
        }

        image.CopyFrom(destination);

        return Error.Ok;
    }

    private static void CopyBgraRow(ReadOnlySpan<byte> source, Span<byte> target)
    {
        var offset = 0;

        if (Vector128.IsHardwareAccelerated)
        {
            var order = Vector128.Create((byte)2, 1, 0, 3, 6, 5, 4, 7, 10, 9, 8, 11, 14, 13, 12, 15);

            for (; offset <= source.Length - Vector128<byte>.Count; offset += Vector128<byte>.Count)
            {
                var pixels = Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(source), (nuint)offset);
                Vector128.Shuffle(pixels, order).StoreUnsafe(ref target[offset]);
            }
        }

        for (; offset < source.Length; offset += RgbaChannels)
        {
            target[offset] = source[offset + 2];
            target[offset + 1] = source[offset + 1];
            target[offset + 2] = source[offset];
            target[offset + 3] = source[offset + 3];
        }
    }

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

    private readonly struct BitmapChannel
    {
        private readonly int _shift;
        private readonly uint _maximum;
        private readonly uint _rounding;

        internal BitmapChannel(uint mask)
        {
            _shift = BitOperations.TrailingZeroCount(mask);
            _maximum = mask >> _shift;
            _rounding = _maximum / 2;
        }

        internal bool IsValid => _maximum != 0 && (_maximum & (_maximum + 1)) == 0;

        internal byte Read(uint pixel)
        {
            uint channel = (pixel >> _shift) & _maximum;

            return (byte)(((ulong)channel * byte.MaxValue + _rounding) / _maximum);
        }
    }
}