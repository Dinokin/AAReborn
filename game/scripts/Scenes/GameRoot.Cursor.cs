using AAReborn.AssetLoading;
using AAReborn.Ui;
using Godot;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private readonly Dictionary<int, Texture2D> _periodCursors = [];
    private Texture2D? _cursor;
    private int? _cursorHue;

    private bool LoadCursor()
    {
        _cursor = Assets.Instance.Texture("sp_08_00_02.tga");

        return _cursor is not null;
    }

    private void ApplyDefaultCursor()
    {
        Input.SetCustomMouseCursor(_cursor, Input.CursorShape.Arrow, Vector2.Zero);
    }

    private void UpdateCursor()
    {
        if (_cursor is null)
            return;

        int? hue = _settings is null && _roster is null && !_prompt.Visible && _campus is { } campus && (campus.Visible || campus.HasActiveEncounter) && campus.CanProcess() ? campus.CursorHue : null;

        if (UiStyle.Mobile)
        {
            PeriodRing.CursorHue = hue;

            return;
        }

        if (hue == _cursorHue)
            return;

        _cursorHue = hue;

        if (hue is not { } degrees)
        {
            ApplyDefaultCursor();

            return;
        }

        if (!_periodCursors.TryGetValue(degrees, out Texture2D? texture))
        {
            texture = PeriodCursor.Create(_cursor, degrees);
            _periodCursors.Add(degrees, texture);
        }

        Input.SetCustomMouseCursor(texture, Input.CursorShape.Arrow, Vector2.Zero);
    }
}