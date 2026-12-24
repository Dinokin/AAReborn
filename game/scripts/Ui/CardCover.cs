using AAReborn.Characters.Rendering;
using AAReborn.Formats.Original.Cards;
using Godot;

namespace AAReborn.Ui;

internal partial class CardCover : TextureRect
{
    private CoverAnimation? _animation;
    private HFlowContainer? _cards;
    private ScrollContainer? _clip;
    private double _remaining;
    private ImageTexture? _texture;

    internal bool InDetails
    {
        get;
        set
        {
            field = value;
            UpdatePlayback();
        }
    }

    public override void _Ready()
    {
        if (_animation is null)
            SetProcess(false);
        else
            UpdatePlayback();
    }

    private void UpdatePlayback()
    {
        if (_animation is null)
            return;

        SetProcess(InDetails || (IsVisibleInTree() && (_clip is null || _clip.GetGlobalRect().Intersects(GetGlobalRect()))));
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

        if (Start(CoverAnimation.OpenPng(bytes)))
        {
            UpdatePlayback();

            return;
        }

        try
        {
            Texture = CharacterCardImages.PngTexture(bytes.AsSpan(0, RosterCard.PreviewLength(bytes)));
        }
        catch (InvalidDataException)
        {
            Texture = CharacterCardImages.PngTexture(bytes);
        }
    }

    internal void ShowWebp(byte[] bytes, ScrollContainer clip, HFlowContainer cards, Vector2 previewSize)
    {
        if (Start(CoverAnimation.OpenWebp(bytes, previewSize)))
        {
            _clip = clip;
            _cards = cards;
            clip.Resized += UpdatePlayback;
            cards.ItemRectChanged += UpdatePlayback;
            cards.SortChildren += UpdatePlayback;
            ItemRectChanged += UpdatePlayback;
            UpdatePlayback();

            return;
        }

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
        VisibilityChanged += UpdatePlayback;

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

        if (_texture is not null)
            VisibilityChanged -= UpdatePlayback;

        if (_clip is not null)
        {
            _clip.Resized -= UpdatePlayback;
            _cards!.ItemRectChanged -= UpdatePlayback;
            _cards.SortChildren -= UpdatePlayback;
            ItemRectChanged -= UpdatePlayback;
            _clip = null;
            _cards = null;
        }

        _animation?.Dispose();
        _animation = null;
        _texture = null;
    }

    public override void _Process(double delta)
    {
        _remaining -= delta;

        if (_remaining > 0 || !Advance())
            return;

        _texture!.Update(_animation!.Canvas);
        _remaining = Math.Max(0, _remaining + _animation.Duration);
    }
}