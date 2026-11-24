using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed partial class CharacterMosaicAnimation : Node
{
    private const int FrameCount = 4;
    private const uint MillisecondsPerFrame = 200;
    private const double MillisecondsPerSecond = 1000;

    private Image[] _frames = [];
    private ImageTexture? _texture;
    private string _textureStem = "";
    private int _phase;
    private uint _elapsedMilliseconds;
    private double _fractionalMilliseconds;

    public override void _Ready()
    {
        SetProcess(_texture is not null);
    }

    internal ImageTexture? Select(string stem, Func<int, Image?> readFrame)
    {
        if (_textureStem == stem)
            return _texture;

        var frames = new Image[FrameCount];
        for (int phase = 0; phase < frames.Length; phase++)
        {
            var image = readFrame(phase);
            if (image is null || image.IsEmpty() || (phase > 0 && !MatchesTextureFormat(image, frames[0])))
            {
                image?.Dispose();
                for (int loaded = 0; loaded < phase; loaded++)
                    frames[loaded].Dispose();

                return null;
            }
            frames[phase] = image;
        }

        DisposeFrames();
        _frames = frames;
        _textureStem = stem;
        if (_texture is null)
            _texture = ImageTexture.CreateFromImage(frames[_phase]);
        else
            _texture.SetImage(frames[_phase]);

        _texture.ResourceName = stem + "_00.bmp";
        SetProcess(true);

        return _texture;
    }

    public override void _Process(double delta)
    {
        _fractionalMilliseconds += delta * MillisecondsPerSecond;
        uint frameMilliseconds = (uint)_fractionalMilliseconds;
        _fractionalMilliseconds -= frameMilliseconds;
        _elapsedMilliseconds = unchecked(_elapsedMilliseconds + frameMilliseconds);
        if (_elapsedMilliseconds < MillisecondsPerFrame)
            return;

        // AA2Play 0x50D880 advances once per update and keeps the remainder after a long frame.
        _elapsedMilliseconds %= MillisecondsPerFrame;
        _phase = (_phase + 1) % FrameCount;
        _texture!.Update(_frames[_phase]);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete)
            DisposeFrames();
    }

    private void DisposeFrames()
    {
        foreach (var frame in _frames)
            frame.Dispose();
    }

    private static bool MatchesTextureFormat(Image image, Image firstFrame)
    {
        return image.GetSize() == firstFrame.GetSize() && image.GetFormat() == firstFrame.GetFormat() && image.HasMipmaps() == firstFrame.HasMipmaps();
    }
}
