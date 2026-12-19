using AAReborn.Ui.Creator;
using Godot;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private CreatorScreen? _creator;

    private void OpenCreator()
    {
        _music.Stop();
        _menu.Hide();
        GetWindow().ContentScaleAspect = Window.ContentScaleAspectEnum.Keep;
        Input.SetCustomMouseCursor(null);
        _creator = new CreatorScreen { Name = "CharacterCreator" };
        _creator.Closed += () => FadeTo(CloseCreator, null);
        AddChild(_creator);
    }

    private void CloseCreator()
    {
        if (_creator is null)
            return;

        RemoveChild(_creator);
        _creator.QueueFree();
        _creator = null;
        Input.SetCustomMouseCursor(_cursor, Input.CursorShape.Arrow, Vector2.Zero);
        PlayMusic(TitleMusic);
        GetWindow().ContentScaleAspect = Window.ContentScaleAspectEnum.Expand;
        _menu.Show();
        SetMenuActive(true);
        RestoreFocus();
    }
}