using AAReborn.Characters.Rendering;
using Godot;

namespace AAReborn.Ui;

internal partial class CardCover : TextureRect
{
    private CoverAnimation? _animation;
    private ScrollContainer? _clip;
    private double _remaining;
    private ImageTexture? _texture;

    internal bool InDetails { get; set; }

    public override void _Ready()
    {
        SetProcess(_animation is not null);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _animation?.Dispose();

        base.Dispose(disposing);
    }

    internal void ShowPng(byte[]? bytes)
    {
        Stop();
        Texture = null;

        if (bytes is not { Length: > 0 })
            return;

        if (!Start(CoverAnimation.OpenPng(bytes)))
            Texture = CharacterCardImages.PngTexture(bytes);
    }

    internal void ShowWebp(byte[] bytes, ScrollContainer clip, Vector2 previewSize)
    {
        _clip = clip;

        if (Start(CoverAnimation.OpenWebp(bytes, previewSize)))
            return;

        using var image = new Image();

        if (image.LoadWebpFromBuffer(bytes) != Error.Ok)
            throw new InvalidDataException("Invalid WebP preview.");

        Vector2I size = image.GetSize();
        CoverAnimation.ResizePreview(image, size, CoverAnimation.FitPreview(size, previewSize), Image.Interpolation.Lanczos);
        Texture = ImageTexture.CreateFromImage(image);
    }

    private bool Start(CoverAnimation? animation)
    {
        if (animation is null)
            return false;

        _animation = animation;

        if (!Advance())
            return false;

        _remaining = animation.Duration;
        _texture = ImageTexture.CreateFromImage(animation.Canvas);
        Texture = _texture;
        SetProcess(true);

        return true;
    }

    private bool Advance()
    {
        try
        {
            if (_animation!.Advance())
                return true;
        }
        catch (InvalidDataException)
        {
            // Leave the last valid frame visible if a later frame is malformed.
        }

        Stop();

        return false;
    }

    private void Stop()
    {
        SetProcess(false);
        _animation?.Dispose();
        _animation = null;
        _texture = null;
    }

    public override void _Process(double delta)
    {
        if (!InDetails && (!IsVisibleInTree() || (_clip is not null && !_clip.GetGlobalRect().Intersects(GetGlobalRect()))))
            return;

        _remaining -= delta;

        if (_remaining > 0 || !Advance())
            return;

        _texture!.Update(_animation!.Canvas);
        _remaining = Math.Max(0, _remaining + _animation.Duration);
    }
}