using AAReborn.Ui.Poser;
using Godot;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private PoserScreen? _poser;

    private void OpenPoser()
    {
        _music.Stop();
        _menu.Hide();
        GetWindow().ContentScaleAspect = Window.ContentScaleAspectEnum.Keep;
        Input.SetCustomMouseCursor(null);

        _poser = new PoserScreen
        {
            Name = "PoserWorkspace"
        };

        _poser.Closed += () => FadeTo(ClosePoser, null);
        AddChild(_poser);
    }

    private void ClosePoser()
    {
        if (_poser is null)
            return;

        RemoveChild(_poser);
        _poser.QueueFree();
        _poser = null;
        Input.SetCustomMouseCursor(_cursor, Input.CursorShape.Arrow, Vector2.Zero);
        PlayMusic(TitleMusic);
        GetWindow().ContentScaleAspect = Window.ContentScaleAspectEnum.Expand;
        _menu.Show();
        SetMenuActive(true);
        RestoreFocus();
    }
}