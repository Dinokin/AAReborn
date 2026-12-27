using Godot;

namespace AAReborn.Formats.Images;

internal sealed partial class CoverAnimation : IDisposable
{
    private const int MinimumDelayMs = 10;
    private readonly Image _decoded = new();
    private readonly int _first;
    private readonly uint _plays;
    private readonly CanvasSize _size;
    private readonly byte[] _source;
    private int _cursor;
    private Frame _last;
    private uint _play = 1;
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

        if (source[0] == PngFormat.Signature[0])
            _prefix = InitializePngPrefix();
    }

    internal Image Canvas { get; }
    internal double Duration => _last.Seconds;

    public void Dispose()
    {
        Canvas.Dispose();
        _decoded.Dispose();
        _previous?.Dispose();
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
            ImagePreview.Resize(_decoded, frame.Bounds.Size, target, Image.Interpolation.Bilinear);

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