using AAReborn.Characters.Rendering.Shared;
using AAReborn.Gameplay;
using Godot;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private const float DegreesPerTurn = 360f;
    private readonly Dictionary<int, Texture2D> _periodCursors = [];
    private int? _cursorHue;

    public override void _Process(double delta)
    {
        if (_settings is null && _roster is null && !_exitPrompt.Visible && !_fade.Visible && _campus?.CountsPlaytime == true)
            GameSession.Instance.RecordPlaytime(delta);

        TickMusic(delta);
        SchedulePendingSaves();

        if (_cursor is null)
            return;

        int? hue = _settings is null && _roster is null && !_exitPrompt.Visible && _campus is { } campus && (campus.Visible || campus.HasActiveEncounter) && campus.CanProcess() ? campus.CursorHue : null;

        if (hue == _cursorHue)
            return;

        _cursorHue = hue;
        Resource cursorTexture = hue is { } degrees ? PeriodCursor(degrees) : _cursor;
        Input.SetCustomMouseCursor(cursorTexture, Input.CursorShape.Arrow, Vector2.Zero);
    }

    private Texture2D PeriodCursor(int hue)
    {
        if (_periodCursors.TryGetValue(hue, out Texture2D? texture))
            return texture;

        using Image image = _cursor!.GetImage();
        float normalizedHue = hue / DegreesPerTurn;
        var tint = Color.FromHsv(normalizedHue, 1, 1);

        if (image.GetFormat() == Image.Format.Rgba8 && !image.HasMipmaps())
        {
            const int rgbaBytes = 4;
            const int rgbChannels = 3;
            using var mapped = new NativeFace.ImagePixels(image);
            Span<byte> pixels = mapped.Pixels;

            for (var offset = 0; offset < pixels.Length; offset += rgbaBytes)
            {
                for (var channel = 0; channel < rgbChannels; channel++)
                {
                    float tinted = pixels[offset + channel] / (float)byte.MaxValue * tint[channel];
                    pixels[offset + channel] = (byte)(tinted * byte.MaxValue + 0.5f);
                }
            }
        }
        else
        {
            int width = image.GetWidth();
            int height = image.GetHeight();

            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                    image.SetPixel(x, y, image.GetPixel(x, y) * tint);
            }
        }

        texture = ImageTexture.CreateFromImage(image);
        _periodCursors.Add(hue, texture);

        return texture;
    }
}