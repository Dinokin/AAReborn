using Godot;
using static System.Buffers.Binary.BinaryPrimitives;

namespace AAReborn.Formats.Images;

internal sealed partial class CoverAnimation
{
    private const int WebpHeaderBytes = 12;
    private const int WebpChunkBytes = 8;
    private const int WebpFrameHeader = 16;
    private const byte AnimatedFlag = 2;

    internal static CoverAnimation? OpenWebp(byte[] bytes, Vector2 previewSize)
    {
        ReadOnlySpan<byte> webp = bytes;

        if (webp.Length < WebpHeaderBytes || !webp.StartsWith("RIFF"u8) || !webp[8..].StartsWith("WEBP"u8))
            throw new InvalidDataException("Invalid WebP cover.");

        ReadOnlySpan<byte> chunks = webp[WebpHeaderBytes..];

        if (!chunks.StartsWith("VP8X"u8))
            return null;

        if (chunks.Length < 18 || ReadUInt32LittleEndian(chunks[4..]) != 10)
            throw new InvalidDataException("Invalid extended WebP header.");

        if ((chunks[8] & AnimatedFlag) == 0)
            return null;

        var size = new Vector2I(UInt24(chunks[12..]) + 1, UInt24(chunks[15..]) + 1);
        int offset = WebpHeaderBytes;

        while (offset < bytes.Length)
        {
            int start = offset;
            ReadOnlySpan<byte> payload = WebpChunk(bytes, ref offset);

            if (webp[start..].StartsWith("ANIM"u8) && payload.Length == 6)
                return new CoverAnimation(bytes, new CanvasSize(size, ImagePreview.Fit(size, previewSize)), offset, ReadUInt16LittleEndian(payload[4..]));
        }

        throw new InvalidDataException("Missing WebP animation header.");
    }

    private static int UInt24(ReadOnlySpan<byte> bytes) => ReadUInt16LittleEndian(bytes) | (bytes[2] << 16);

    private static ReadOnlySpan<byte> WebpChunk(ReadOnlySpan<byte> bytes, ref int offset)
    {
        ReadOnlySpan<byte> chunk = bytes[offset..];

        if (chunk.Length < WebpChunkBytes)
            throw new InvalidDataException("Truncated WebP header.");

        uint length = ReadUInt32LittleEndian(chunk[4..]);

        if (length > chunk.Length - WebpChunkBytes)
            throw new InvalidDataException("Truncated WebP chunk.");

        offset += WebpChunkBytes + (int)length + (int)(length & 1);

        return chunk.Slice(WebpChunkBytes, (int)length);
    }

    private Frame DecodeWebp()
    {
        ReadOnlySpan<byte> frame = default;

        while (_cursor < _source.Length)
        {
            int start = _cursor;
            ReadOnlySpan<byte> payload = WebpChunk(_source, ref _cursor);

            if (_source.AsSpan(start).StartsWith("ANMF"u8))
            {
                frame = payload;

                break;
            }
        }

        if (frame.Length <= WebpFrameHeader)
            return default;

        var bounds = new Rect2I(2 * UInt24(frame), 2 * UInt24(frame[3..]), UInt24(frame[6..]) + 1, UInt24(frame[9..]) + 1);

        if (!Fits(bounds))
            return default;

        ReadOnlySpan<byte> bitstream = frame[WebpFrameHeader..];

        // Godot accepts the ALPH/VP8 subchunks of a single ANMF frame.
        if (_decoded.LoadWebpFromBuffer(bitstream) != Error.Ok)
            return default;

        while (_cursor < _source.Length && !_source.AsSpan(_cursor).StartsWith("ANMF"u8))
            WebpChunk(_source, ref _cursor);

        if (_cursor >= _source.Length)
            _cursor = -1;

        return new Frame(bounds, Math.Max(MinimumDelayMs, UInt24(frame[12..])) / 1000d, (Disposal)(frame[15] & 1), (frame[15] & 2) == 0);
    }
}