using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed partial class CharacterMosaicAnimation : Node
{
    private const int FrameCount = 4;
    private NativePlayback.Mosaic _clock;
    private Image[] _frames = [];
    private ImageTexture? _texture;
    private string _textureStem = "";

    public override void _Ready()
    {
        SetProcess(_texture is not null);
    }

    internal ImageTexture? Select(string stem, Func<int, Image?> readFrame)
    {
        if (_textureStem == stem)
            return _texture;

        var frames = new Image[FrameCount];

        for (var phase = 0; phase < frames.Length; phase++)
        {
            Image? image = readFrame(phase);

            if (image is null || image.IsEmpty() || (phase > 0 && !MatchesTextureFormat(image, frames[0])))
            {
                image?.Dispose();

                for (var loaded = 0; loaded < phase; loaded++)
                    frames[loaded].Dispose();

                return null;
            }

            frames[phase] = image;
        }

        DisposeFrames();
        _frames = frames;
        _textureStem = stem;

        if (_texture is null)
            _texture = ImageTexture.CreateFromImage(frames[_clock.Phase]);
        else
            _texture.SetImage(frames[_clock.Phase]);

        _texture.ResourceName = stem + "_00.bmp";
        SetProcess(true);

        return _texture;
    }

    public override void _Process(double delta)
    {
        if (_clock.Advance(delta, FrameCount))
            _texture!.Update(_frames[_clock.Phase]);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete)
            DisposeFrames();
    }

    private void DisposeFrames()
    {
        foreach (Image frame in _frames)
            frame.Dispose();
    }

    private static bool MatchesTextureFormat(Image image, Image firstFrame) => image.GetSize() == firstFrame.GetSize() && image.GetFormat() == firstFrame.GetFormat() && image.HasMipmaps() == firstFrame.HasMipmaps();
}