using Godot;
using AAReborn.Gameplay;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private const float DegreesPerTurn = 360f;
    private readonly Dictionary<int, Texture2D> _periodCursors = [];
    private int? _cursorHue;

    public override void _Process(double delta)
    {
        if (_settings is null && _roster is null && !_exitPrompt.Visible && !_fade.Visible && _campus?.CountsPlaytime == true)
        {
            GameSession.Instance.RecordPlaytime(delta);
        }

        TickMusic(delta);
        SchedulePendingSaves();
        if (_cursor is null)
        {
            return;
        }

        int? hue = _settings is null && _roster is null && !_exitPrompt.Visible &&
            _campus is { } campus && (campus.Visible || campus.HasActiveEncounter) && campus.CanProcess() ? campus.CursorHue : null;
        if (hue == _cursorHue)
        {
            return;
        }

        _cursorHue = hue;
        Resource cursorTexture = hue is { } degrees ? PeriodCursor(degrees) : _cursor;
        Input.SetCustomMouseCursor(cursorTexture,
            Input.CursorShape.Arrow, Vector2.Zero);
    }

    private Texture2D PeriodCursor(int hue)
    {
        if (_periodCursors.TryGetValue(hue, out var texture))
        {
            return texture;
        }

        using var image = _cursor!.GetImage();
        float normalizedHue = hue / DegreesPerTurn;
        var tint = Color.FromHsv(normalizedHue, 1, 1);
        int width = image.GetWidth();
        int height = image.GetHeight();
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                Color tintedPixel = image.GetPixel(x, y) * tint;
                image.SetPixel(x, y, tintedPixel);
            }
        }

        texture = ImageTexture.CreateFromImage(image);
        _periodCursors.Add(hue, texture);

        return texture;
    }
}
