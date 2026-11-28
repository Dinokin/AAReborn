using Godot;
using AAReborn.Ui.Creator;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private CreatorScreen? _creator;

    private void OpenCreator()
    {
        _music.Stop();
        _menu.Hide();
        Input.SetCustomMouseCursor(null);
        _creator = new CreatorScreen
        {
            Name = "CharacterCreator"
        };
        _creator.Closed += () => FadeTo(CloseCreator, null);
        AddChild(_creator);
    }

    private void CloseCreator()
    {
        if (_creator is null)
        {
            return;
        }

        RemoveChild(_creator);
        _creator.QueueFree();
        _creator = null;
        Input.SetCustomMouseCursor(_cursor, Input.CursorShape.Arrow, Vector2.Zero);
        PlayMusic(TitleMusic);
        _menu.Show();
        SetMenuActive(true);
        RestoreFocus();
    }
}
