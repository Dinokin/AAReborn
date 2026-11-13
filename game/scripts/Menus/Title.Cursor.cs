using Godot;

public partial class Title
{
    private readonly Dictionary<int, Texture2D> _periodCursors = [];
    private int? _cursorHue;

    public override void _Process(double delta)
    {
        TickMusic(delta);
        if (_cursor is null)
        {
            return;
        }

        int? hue = _settings is null && _roster is null && !_exitPrompt.Visible &&
            _campus is { Visible: true } campus && campus.CanProcess() ? campus.CursorHue : null;
        if (hue == _cursorHue)
        {
            return;
        }

        _cursorHue = hue;
        Input.SetCustomMouseCursor(hue is { } degrees ? PeriodCursor(degrees) : _cursor,
            Input.CursorShape.Arrow, Vector2.Zero);
    }

    private Texture2D PeriodCursor(int hue)
    {
        if (_periodCursors.TryGetValue(hue, out var texture))
        {
            return texture;
        }

        using var image = _cursor!.GetImage();
        var tint = Color.FromHsv(hue / 360f, 1, 1);
        for (int y = 0; y < image.GetHeight(); y++)
        {
            for (int x = 0; x < image.GetWidth(); x++)
            {
                image.SetPixel(x, y, image.GetPixel(x, y) * tint);
            }
        }

        texture = ImageTexture.CreateFromImage(image);
        _periodCursors.Add(hue, texture);

        return texture;
    }
}
