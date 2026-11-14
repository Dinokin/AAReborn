using System.Buffers.Binary;
using Godot;

internal static class CharacterDds
{
    private enum CompressionCode : uint
    {
        Dxt1 = 0x31545844,
        Dxt3 = 0x33545844,
        Dxt5 = 0x35545844
    }

    private const int HeaderBytes = 128;
    private const int HeaderSizeOffset = 4;
    private const uint LegacyHeaderBytes = 124;
    private const int PixelFormatSizeOffset = 76;
    private const uint PixelFormatBytes = 32;
    private const int CubemapFlagsOffset = 112;
    private const int CompressionCodeOffset = 84;
    private const int WidthOffset = 16;
    private const int HeightOffset = 12;
    private const int MipmapCountOffset = 28;
    private const int HeaderFlagsOffset = 8;
    private const int SurfaceFlagsOffset = 108;
    private const int Dxt1BlockBytes = 8;
    private const int DxtAlphaBlockBytes = 16;
    private const uint MaximumDimension = 32768;
    private const uint BlockDimension = 4;
    private const uint MipmapHeaderFlag = 0x20000;
    private const uint MipmapSurfaceFlags = 0x400008;
    private const int SignatureBytes = 4;
    private const uint MipmapReduction = 2;

    internal static Error Load(Image image, byte[] bytes)
    {
        // Legacy 2D DXT files can declare fewer mip levels than their payload contains.
        // Godot requires a complete chain when mipmaps are enabled. DDS header layout:
        // https://github.com/microsoft/DirectXTex/blob/main/DirectXTex/DDS.h
        if (bytes.Length >= HeaderBytes && bytes.AsSpan(0, SignatureBytes).SequenceEqual("DDS "u8) &&
            Read(bytes, HeaderSizeOffset) == LegacyHeaderBytes && Read(bytes, PixelFormatSizeOffset) == PixelFormatBytes && Read(bytes, CubemapFlagsOffset) == 0)
        {
            var code = (CompressionCode)Read(bytes, CompressionCodeOffset);
            int blockBytes = code switch
            {
                CompressionCode.Dxt1 => Dxt1BlockBytes,
                CompressionCode.Dxt3 or CompressionCode.Dxt5 => DxtAlphaBlockBytes,
                _ => 0
            };
            uint width = Read(bytes, WidthOffset);
            uint height = Read(bytes, HeightOffset);
            if (blockBytes != 0 && width is > 0 and <= MaximumDimension && height is > 0 and <= MaximumDimension)
            {
                long total = 0;
                long top = 0;
                int levels = 0;
                for (uint w = width, h = height; ;)
                {
                    uint widthBlocks = (w + BlockDimension - 1) / BlockDimension;
                    uint heightBlocks = (h + BlockDimension - 1) / BlockDimension;
                    long size = (long)Math.Max(1u, widthBlocks) * Math.Max(1u, heightBlocks) * blockBytes;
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
                    uint reducedWidth = w / MipmapReduction;
                    w = Math.Max(1u, reducedWidth);
                    uint reducedHeight = h / MipmapReduction;
                    h = Math.Max(1u, reducedHeight);
                }
                if (bytes.Length - HeaderBytes == total && Read(bytes, MipmapCountOffset) != levels)
                {
                    bytes = (byte[])bytes.Clone();
                    uint mipmapCount = (uint)levels;
                    Write(bytes, MipmapCountOffset, mipmapCount);
                    uint headerFlags = Read(bytes, HeaderFlagsOffset) | MipmapHeaderFlag;
                    Write(bytes, HeaderFlagsOffset, headerFlags);
                }
                else if (Read(bytes, MipmapCountOffset) > 1 && bytes.Length - HeaderBytes >= top && bytes.Length - HeaderBytes < total)
                {
                    // A valid partial chain cannot be represented by Godot Image. Keep its
                    // original top level; the caller generates the complete smaller levels.
                    int topLevelBytes = checked(HeaderBytes + (int)top);
                    bytes = bytes.AsSpan(0, topLevelBytes).ToArray();
                    Write(bytes, MipmapCountOffset, 1);
                    uint headerFlags = Read(bytes, HeaderFlagsOffset) & ~MipmapHeaderFlag;
                    Write(bytes, HeaderFlagsOffset, headerFlags);
                    uint surfaceFlags = Read(bytes, SurfaceFlagsOffset) & ~MipmapSurfaceFlags;
                    Write(bytes, SurfaceFlagsOffset, surfaceFlags);
                }
            }
        }
        var result = image.LoadDdsFromBuffer(bytes);

        return result == Error.Ok && image.IsCompressed() ? image.Decompress() : result;
    }

    private static uint Read(byte[] bytes, int offset)
    {
        var field = bytes.AsSpan(offset, sizeof(uint));

        return BinaryPrimitives.ReadUInt32LittleEndian(field);
    }

    private static void Write(byte[] bytes, int offset, uint value)
    {
        var field = bytes.AsSpan(offset, sizeof(uint));
        BinaryPrimitives.WriteUInt32LittleEndian(field, value);
    }
}
