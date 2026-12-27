using System.IO.Hashing;
using Godot;
using static System.Buffers.Binary.BinaryPrimitives;

namespace AAReborn.Formats.Images;

internal sealed partial class CoverAnimation
{
    private const int MaxPngSide = 2048;
    private const int PngHeaderCrc = PngFormat.HeaderBytes - sizeof(uint);
    private const int PngHeaderType = 12;
    private readonly int _prefix;
    private byte[]? _png;

    private int InitializePngPrefix()
    {
        _png = new byte[PngFormat.HeaderBytes];
        _source.AsSpan(0, PngFormat.HeaderBytes).CopyTo(_png);
        int prefixLength = PngFormat.HeaderBytes;

        for (int start = PngFormat.HeaderBytes; start < _first;)
        {
            ReadOnlySpan<byte> chunk = _source.AsSpan(start);
            int bytes = (int)ReadUInt32BigEndian(chunk) + PngFormat.ChunkOverheadBytes;

            if (chunk[4..].StartsWith("PLTE"u8) || chunk[4..].StartsWith("tRNS"u8))
            {
                Array.Resize(ref _png, prefixLength + bytes);
                chunk[..bytes].CopyTo(_png.AsSpan(prefixLength));
                prefixLength += bytes;
            }

            start += bytes;
        }

        return prefixLength;
    }

    internal static CoverAnimation? OpenPng(byte[] bytes)
    {
        if (bytes.Length < PngFormat.HeaderBytes || !bytes.AsSpan().StartsWith(PngFormat.Signature))
            return null;

        var size = new Vector2I(ReadInt32BigEndian(bytes.AsSpan(16)), ReadInt32BigEndian(bytes.AsSpan(20)));

        if (size.X is <= 0 or > MaxPngSide || size.Y is <= 0 or > MaxPngSide)
            return null;

        uint? plays = null;

        for (int offset = PngFormat.HeaderBytes; offset <= bytes.Length - PngFormat.ChunkOverheadBytes;)
        {
            ReadOnlySpan<byte> chunk = bytes.AsSpan(offset);
            uint length = ReadUInt32BigEndian(chunk);

            if (length > chunk.Length - PngFormat.ChunkOverheadBytes || chunk[4..].StartsWith("IEND"u8))
                return null;

            if (chunk[4..].StartsWith("acTL"u8) && length == 8)
                plays = ReadUInt32BigEndian(chunk[12..]);

            if (chunk[4..].StartsWith("fcTL"u8) && plays.HasValue)
                return new CoverAnimation(bytes, new CanvasSize(size, size), offset, plays.Value);

            if (!plays.HasValue && chunk[4..].StartsWith("IDAT"u8))
                return null;

            offset += (int)length + PngFormat.ChunkOverheadBytes;
        }

        return null;
    }

    private Frame DecodePng()
    {
        const int controlLength = 26;
        ReadOnlySpan<byte> control = _source.AsSpan(_cursor);

        if (control.Length < controlLength + PngFormat.ChunkOverheadBytes || ReadUInt32BigEndian(control) != controlLength)
            return default;

        var bounds = new Rect2I(ReadInt32BigEndian(control[20..]), ReadInt32BigEndian(control[24..]), ReadInt32BigEndian(control[12..]), ReadInt32BigEndian(control[16..]));

        if (!Fits(bounds) || control[32] > (byte)Disposal.Previous || control[33] > 1)
            return default;

        _cursor += controlLength + PngFormat.ChunkOverheadBytes;
        int written = _prefix;
        control.Slice(12, 8).CopyTo(_png.AsSpan(16));
        WriteUInt32BigEndian(_png.AsSpan(PngHeaderCrc), Crc32.HashToUInt32(_png.AsSpan(PngHeaderType, PngHeaderCrc - PngHeaderType)));

        while (true)
        {
            ReadOnlySpan<byte> chunk = _source.AsSpan(_cursor);

            if (chunk.Length < PngFormat.ChunkOverheadBytes)
                return default;

            uint length = ReadUInt32BigEndian(chunk);

            if (length > chunk.Length - PngFormat.ChunkOverheadBytes)
                return default;

            if (chunk[4..].StartsWith("fcTL"u8) || chunk[4..].StartsWith("IEND"u8))
            {
                if (chunk[4..].StartsWith("IEND"u8))
                    _cursor = -1;

                break;
            }

            // Each fdAT payload is an IDAT payload prefixed by its sequence number.
            if (chunk[4..].StartsWith("IDAT"u8))
                written = AppendChunk(written, "IDAT"u8, chunk.Slice(8, (int)length));
            else if (chunk[4..].StartsWith("fdAT"u8) && length >= 4)
                written = AppendChunk(written, "IDAT"u8, chunk.Slice(12, (int)length - 4));

            _cursor += PngFormat.ChunkOverheadBytes + (int)length;
        }

        if (written == _prefix)
            return default;

        written = AppendChunk(written, "IEND"u8, []);

        if (_decoded.LoadPngFromBuffer(_png.AsSpan(0, written)) != Error.Ok)
            return default;

        int denominator = ReadUInt16BigEndian(control[30..]);
        double duration = ReadUInt16BigEndian(control[28..]) / (denominator == 0 ? 100d : denominator);

        return new Frame(bounds, Math.Max(MinimumDelayMs / 1000d, duration), (Disposal)control[32], control[33] == 1);
    }

    private int AppendChunk(int offset, ReadOnlySpan<byte> type, ReadOnlySpan<byte> payload)
    {
        int end = offset + payload.Length + PngFormat.ChunkOverheadBytes;

        if (end > _png!.Length)
            Array.Resize(ref _png, Math.Max(end, _png.Length * 2));

        Span<byte> chunk = _png.AsSpan(offset);
        WriteInt32BigEndian(chunk, payload.Length);
        type.CopyTo(chunk[4..]);
        payload.CopyTo(chunk[8..]);
        WriteUInt32BigEndian(chunk[(8 + payload.Length)..], Crc32.HashToUInt32(chunk.Slice(4, payload.Length + 4)));

        return end;
    }
}