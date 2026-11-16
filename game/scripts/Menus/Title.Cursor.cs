using Godot;

public partial class Title
{
    private const float DegreesPerTurn = 360f;
    private readonly Dictionary<int, Texture2D> _periodCursors = [];
    private int? _cursorHue;

    public override void _Process(double delta)
    {
        if (_settings is null && _roster is null && !_exitPrompt.Visible && !_fade.Visible && _campus?.CountsPlaytime == true)
        {
            ClassSaves.Instance.RecordPlaytime(delta);
        }

        TickMusic(delta);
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
        global::Godot.Resource computedImage = hue is { } degrees ? PeriodCursor(degrees) : _cursor;
        Input.SetCustomMouseCursor(computedImage,
            Input.CursorShape.Arrow, Vector2.Zero);
    }

    private Texture2D PeriodCursor(int hue)
    {
        if (_periodCursors.TryGetValue(hue, out var texture))
        {
            return texture;
        }

        using var image = _cursor!.GetImage();
        float computedHue = hue / DegreesPerTurn;
        var tint = Color.FromHsv(computedHue, 1, 1);
        for (int y = 0; y < image.GetHeight(); y++)
        {
            for (int x = 0; x < image.GetWidth(); x++)
            {
                global::Godot.Image receiverImage = image;
                int computedX = x;
                int computedY = y;
                global::Godot.Color computedColor = image.GetPixel(x, y) * tint;
                receiverImage.SetPixel(computedX, computedY, computedColor);
            }
        }

        texture = ImageTexture.CreateFromImage(image);
        _periodCursors.Add(hue, texture);

        return texture;
    }
}
