using System.IO.Hashing;
using Godot;
using static System.Buffers.Binary.BinaryPrimitives;

namespace AAReborn.Formats;

internal sealed class CoverAnimation : IDisposable
{
    private const int MaxPngSide = 2048;
    private const int PngHeaderBytes = 33;
    private const int PngChunkBytes = 12;
    private const int PngHeaderCrc = PngHeaderBytes - sizeof(uint);
    private const int PngHeaderType = 12;
    private const int WebpHeaderBytes = 12;
    private const int WebpChunkBytes = 8;
    private const int WebpFrameHeader = 16;
    private const byte AnimatedFlag = 2;
    private const int MinimumDelayMs = 10;
    private readonly Image _decoded = new();
    private readonly int _first;
    private readonly uint _plays;
    private readonly int _prefix;
    private readonly CanvasSize _size;
    private readonly byte[] _source;
    private int _cursor;
    private Frame _last;
    private uint _play = 1;
    private byte[]? _png;
    private Image? _previous;

    private CoverAnimation(byte[] source, CanvasSize size, int first, uint plays)
    {
        _source = source;
        _cursor = first;
        _first = first;
        _plays = plays;
        _size = size;
        Canvas = Image.CreateEmpty(size.Display.X, size.Display.Y, false, Image.Format.Rgba8);
        Canvas.Fill(Colors.Transparent);

        if (source[0] == 0x89)
        {
            _png = new byte[PngHeaderBytes];
            source.AsSpan(0, PngHeaderBytes).CopyTo(_png);
            _prefix = PngHeaderBytes;

            for (int start = PngHeaderBytes; start < first;)
            {
                ReadOnlySpan<byte> chunk = source.AsSpan(start);
                int bytes = (int)ReadUInt32BigEndian(chunk) + PngChunkBytes;

                if (chunk[4..].StartsWith("PLTE"u8) || chunk[4..].StartsWith("tRNS"u8))
                {
                    Array.Resize(ref _png, _prefix + bytes);
                    chunk[..bytes].CopyTo(_png.AsSpan(_prefix));
                    _prefix += bytes;
                }

                start += bytes;
            }
        }
    }

    internal Image Canvas { get; }
    internal double Duration => _last.Seconds;

    public void Dispose()
    {
        Canvas.Dispose();
        _decoded.Dispose();
        _previous?.Dispose();
    }

    internal static CoverAnimation? OpenPng(byte[] bytes)
    {
        if (bytes.Length < PngHeaderBytes || bytes[0] != 0x89 || !bytes.AsSpan(1).StartsWith("PNG\r\n\x1a\n"u8))
            return null;

        var size = new Vector2I(ReadInt32BigEndian(bytes.AsSpan(16)), ReadInt32BigEndian(bytes.AsSpan(20)));

        if (size.X is <= 0 or > MaxPngSide || size.Y is <= 0 or > MaxPngSide)
            return null;

        uint? plays = null;

        for (int offset = PngHeaderBytes; offset <= bytes.Length - PngChunkBytes;)
        {
            ReadOnlySpan<byte> chunk = bytes.AsSpan(offset);
            uint length = ReadUInt32BigEndian(chunk);

            if (length > chunk.Length - PngChunkBytes || chunk[4..].StartsWith("IEND"u8))
                return null;

            if (chunk[4..].StartsWith("acTL"u8) && length == 8)
                plays = ReadUInt32BigEndian(chunk[12..]);

            if (chunk[4..].StartsWith("fcTL"u8) && plays.HasValue)
                return new CoverAnimation(bytes, new CanvasSize(size, size), offset, plays.Value);

            if (!plays.HasValue && chunk[4..].StartsWith("IDAT"u8))
                return null;

            offset += (int)length + PngChunkBytes;
        }

        return null;
    }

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
                return new CoverAnimation(bytes, new CanvasSize(size, FitPreview(size, previewSize)), offset, ReadUInt16LittleEndian(payload[4..]));
        }

        throw new InvalidDataException("Missing WebP animation header.");
    }

    internal static Vector2I FitPreview(Vector2I size, Vector2 previewSize)
    {
        float scale = Math.Min(previewSize.X / size.X, previewSize.Y / size.Y);

        if (scale >= 1)
            return size;

        return (Vector2I)((Vector2)size * scale).Round().Max(Vector2.One);
    }

    internal static void ResizePreview(Image image, Vector2I source, Vector2I target, Image.Interpolation interpolation)
    {
        while (source.X >= target.X * 2 && source.Y >= target.Y * 2)
        {
            image.ShrinkX2();
            source /= 2;
        }

        if (source != target)
            image.Resize(target.X, target.Y, interpolation);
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

    internal bool Advance()
    {
        bool restart = _cursor < 0;

        if (restart)
        {
            if (_plays != 0 && _play >= _plays)
                return false;

            _play++;
            _cursor = _first;
        }

        Frame frame = _png is null ? DecodeWebp() : DecodePng();

        if (!frame.Bounds.HasArea() || frame.Bounds.Size != _decoded.GetSize())
            return false;

        if (_size.Source != _size.Display)
        {
            Vector2I start = _size.Map(frame.Bounds.Position).Min(_size.Display - Vector2I.One);
            Vector2I end = _size.Map(frame.Bounds.End);
            Vector2I target = (end - start).Max(Vector2I.One);
            ResizePreview(_decoded, frame.Bounds.Size, target, Image.Interpolation.Bilinear);

            frame = frame with
            {
                Bounds = new Rect2I(start, target)
            };
        }

        if (restart)
            Canvas.Fill(Colors.Transparent);
        else
            DisposeFrame();

        if (frame.Disposal == Disposal.Previous)
        {
            Vector2I capacity = _previous?.GetSize() ?? Vector2I.Zero;
            Vector2I needed = capacity.Max(frame.Bounds.Size);

            if (capacity != needed)
            {
                _previous?.Dispose();
                _previous = Image.CreateEmpty(needed.X, needed.Y, false, Image.Format.Rgba8);
            }

            _previous!.BlitRect(Canvas, frame.Bounds, Vector2I.Zero);
        }

        if (_decoded.GetFormat() != Image.Format.Rgba8)
            _decoded.Convert(Image.Format.Rgba8);

        var region = new Rect2I(Vector2I.Zero, frame.Bounds.Size);

        if (frame.Blend)
            Canvas.BlendRect(_decoded, region, frame.Bounds.Position);
        else
            Canvas.BlitRect(_decoded, region, frame.Bounds.Position);

        _last = frame;

        return true;
    }

    private void DisposeFrame()
    {
        switch (_last.Disposal)
        {
            case Disposal.Keep:
                break;
            case Disposal.Clear:
                Canvas.FillRect(_last.Bounds, Colors.Transparent);

                break;
            case Disposal.Previous:
                Canvas.BlitRect(_previous!, new Rect2I(Vector2I.Zero, _last.Bounds.Size), _last.Bounds.Position);

                break;
            default:
                throw new InvalidDataException("Unknown disposal mode.");
        }
    }

    private bool Fits(Rect2I bounds) => bounds.HasArea() && bounds.Position.X >= 0 && bounds.Position.Y >= 0 && bounds.Position.X <= _size.Source.X - bounds.Size.X && bounds.Position.Y <= _size.Source.Y - bounds.Size.Y;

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

    private Frame DecodePng()
    {
        const int controlLength = 26;
        ReadOnlySpan<byte> control = _source.AsSpan(_cursor);

        if (control.Length < controlLength + PngChunkBytes || ReadUInt32BigEndian(control) != controlLength)
            return default;

        var bounds = new Rect2I(ReadInt32BigEndian(control[20..]), ReadInt32BigEndian(control[24..]), ReadInt32BigEndian(control[12..]), ReadInt32BigEndian(control[16..]));

        if (!Fits(bounds) || control[32] > (byte)Disposal.Previous || control[33] > 1)
            return default;

        _cursor += controlLength + PngChunkBytes;
        int written = _prefix;
        control.Slice(12, 8).CopyTo(_png.AsSpan(16));
        WriteUInt32BigEndian(_png.AsSpan(PngHeaderCrc), Crc32.HashToUInt32(_png.AsSpan(PngHeaderType, PngHeaderCrc - PngHeaderType)));

        while (true)
        {
            ReadOnlySpan<byte> chunk = _source.AsSpan(_cursor);

            if (chunk.Length < PngChunkBytes)
                return default;

            uint length = ReadUInt32BigEndian(chunk);

            if (length > chunk.Length - PngChunkBytes)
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

            _cursor += PngChunkBytes + (int)length;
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
        int end = offset + payload.Length + PngChunkBytes;

        if (end > _png!.Length)
            Array.Resize(ref _png, Math.Max(end, _png.Length * 2));

        Span<byte> chunk = _png.AsSpan(offset);
        WriteInt32BigEndian(chunk, payload.Length);
        type.CopyTo(chunk[4..]);
        payload.CopyTo(chunk[8..]);
        WriteUInt32BigEndian(chunk[(8 + payload.Length)..], Crc32.HashToUInt32(chunk.Slice(4, payload.Length + 4)));

        return end;
    }

    private enum Disposal : byte
    {
        Keep = 0,
        Clear = 1,
        Previous = 2
    }

    private readonly record struct CanvasSize(Vector2I Source, Vector2I Display)
    {
        internal Vector2I Map(Vector2I point) => new((int)(((long)point.X * Display.X + Source.X / 2) / Source.X), (int)(((long)point.Y * Display.Y + Source.Y / 2) / Source.Y));
    }

    private readonly record struct Frame(Rect2I Bounds, double Seconds, Disposal Disposal, bool Blend);
}