using System.Buffers.Binary;
using Godot;

namespace AAReborn.Formats.Original.Textures;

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

    internal static Error Load(Image image, byte[] ddsBytes, bool keepCompressed = false)
    {
        // Legacy 2D DXT files can declare fewer mip levels than their payload contains.
        // Godot requires a complete chain when mipmaps are enabled. DDS header layout:
        // https://github.com/microsoft/DirectXTex/blob/main/DirectXTex/DDS.h
        if (ddsBytes.Length >= HeaderBytes && ddsBytes.AsSpan(0, SignatureBytes).SequenceEqual("DDS "u8) &&
            Read(ddsBytes, HeaderSizeOffset) == LegacyHeaderBytes && Read(ddsBytes, PixelFormatSizeOffset) == PixelFormatBytes && Read(ddsBytes, CubemapFlagsOffset) == 0)
        {
            var code = (CompressionCode)Read(ddsBytes, CompressionCodeOffset);
            int blockBytes = code switch
            {
                CompressionCode.Dxt1 => Dxt1BlockBytes,
                CompressionCode.Dxt3 or CompressionCode.Dxt5 => DxtAlphaBlockBytes,
                _ => 0
            };
            uint width = Read(ddsBytes, WidthOffset);
            uint height = Read(ddsBytes, HeightOffset);
            if (blockBytes != 0 && width is > 0 and <= MaximumDimension && height is > 0 and <= MaximumDimension)
            {
                long total = 0;
                long top = 0;
                int levels = 0;
                for (uint mipWidth = width, mipHeight = height; ;)
                {
                    uint widthBlocks = (mipWidth + BlockDimension - 1) / BlockDimension;
                    uint heightBlocks = (mipHeight + BlockDimension - 1) / BlockDimension;
                    long mipByteCount = (long)widthBlocks * heightBlocks * blockBytes;
                    if (levels == 0)
                    {
                        top = mipByteCount;
                    }

                    total += mipByteCount;
                    levels++;
                    if (mipWidth == 1 && mipHeight == 1)
                    {
                        break;
                    }
                    uint reducedWidth = mipWidth / MipmapReduction;
                    mipWidth = Math.Max(1u, reducedWidth);
                    uint reducedHeight = mipHeight / MipmapReduction;
                    mipHeight = Math.Max(1u, reducedHeight);
                }
                if (ddsBytes.Length - HeaderBytes == total && Read(ddsBytes, MipmapCountOffset) != levels)
                {
                    ddsBytes = (byte[])ddsBytes.Clone();
                    uint mipmapCount = (uint)levels;
                    Write(ddsBytes, MipmapCountOffset, mipmapCount);
                    uint mipmapHeaderFlags = Read(ddsBytes, HeaderFlagsOffset) | MipmapHeaderFlag;
                    Write(ddsBytes, HeaderFlagsOffset, mipmapHeaderFlags);
                }
                else if (Read(ddsBytes, MipmapCountOffset) > 1 && ddsBytes.Length - HeaderBytes >= top && ddsBytes.Length - HeaderBytes < total)
                {
                    // A valid partial chain cannot be represented by Godot Image. Keep its
                    // original top level; the caller generates the complete smaller levels.
                    int topLevelBytes = checked(HeaderBytes + (int)top);
                    ddsBytes = ddsBytes.AsSpan(0, topLevelBytes).ToArray();
                    Write(ddsBytes, MipmapCountOffset, 1);
                    uint singleLevelHeaderFlags = Read(ddsBytes, HeaderFlagsOffset) & ~MipmapHeaderFlag;
                    Write(ddsBytes, HeaderFlagsOffset, singleLevelHeaderFlags);
                    uint singleLevelSurfaceFlags = Read(ddsBytes, SurfaceFlagsOffset) & ~MipmapSurfaceFlags;
                    Write(ddsBytes, SurfaceFlagsOffset, singleLevelSurfaceFlags);
                    keepCompressed = false;
                }
            }
        }
        var decodeResult = image.LoadDdsFromBuffer(ddsBytes);

        return decodeResult == Error.Ok && !keepCompressed && image.IsCompressed() ? image.Decompress() : decodeResult;
    }

    private static uint Read(byte[] ddsBytes, int byteOffset)
    {
        var fieldBytes = ddsBytes.AsSpan(byteOffset, sizeof(uint));

        return BinaryPrimitives.ReadUInt32LittleEndian(fieldBytes);
    }

    private static void Write(byte[] ddsBytes, int byteOffset, uint fieldValue)
    {
        var fieldBytes = ddsBytes.AsSpan(byteOffset, sizeof(uint));
        BinaryPrimitives.WriteUInt32LittleEndian(fieldBytes, fieldValue);
    }
}
