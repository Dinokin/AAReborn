using System.Buffers.Binary;
using Godot;

namespace AAReborn.Formats.Images;

internal static class PngFormat
{
    internal const int HeaderBytes = 33;
    internal const int ChunkOverheadBytes = 12;
    internal const int ChunkTypeBytes = 4;
    private const int WidthOffset = 16;
    private const int HeightOffset = 20;

    internal static ReadOnlySpan<byte> HeaderPrefix =>
    [
        0x89,
        0x50,
        0x4e,
        0x47,
        0x0d,
        0x0a,
        0x1a,
        0x0a,
        0,
        0,
        0,
        13,
        0x49,
        0x48,
        0x44,
        0x52
    ];

    internal static ReadOnlySpan<byte> Signature => HeaderPrefix[..8];

    internal static bool IsBoundedPng(ReadOnlySpan<byte> bytes, int maxDimension)
    {
        if (bytes.Length < HeaderBytes || !bytes.StartsWith(HeaderPrefix))
            return false;

        uint width = BinaryPrimitives.ReadUInt32BigEndian(bytes[WidthOffset..]);
        uint height = BinaryPrimitives.ReadUInt32BigEndian(bytes[HeightOffset..]);

        return width > 0 && width <= maxDimension && height > 0 && height <= maxDimension;
    }

    internal static Rect2? ReadArtworkFrame(ReadOnlySpan<byte> png)
    {
        const int frameBytes = 4 * sizeof(short);
        const int frameOffset = HeaderBytes + sizeof(uint) + ChunkTypeBytes;

        // Wide packs can store the original camera rectangle in pixels directly after PNG's IHDR.
        if (png.Length < HeaderBytes + ChunkOverheadBytes + frameBytes || BinaryPrimitives.ReadUInt32BigEndian(png[HeaderBytes..]) != frameBytes || !png[(HeaderBytes + sizeof(uint))..].StartsWith("aaRf"u8))
            return null;

        ReadOnlySpan<byte> bounds = png.Slice(frameOffset, frameBytes);

        return new Rect2(BinaryPrimitives.ReadInt16BigEndian(bounds), BinaryPrimitives.ReadInt16BigEndian(bounds[2..]), BinaryPrimitives.ReadInt16BigEndian(bounds[4..]), BinaryPrimitives.ReadInt16BigEndian(bounds[6..]));
    }
}