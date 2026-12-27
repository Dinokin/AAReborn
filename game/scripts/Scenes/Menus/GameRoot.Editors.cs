using AAReborn.Ui.Creator;
using AAReborn.Ui.Poser;
using Godot;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private Control? _editor;

    private void OpenCreator()
    {
        PrepareEditor();

        var creator = new CreatorScreen
        {
            Name = "CharacterCreator"
        };

        _editor = creator;
        creator.Closed += BeginCloseEditor;
        AddChild(creator);
    }

    private void OpenPoser()
    {
        PrepareEditor();

        var poser = new PoserScreen
        {
            Name = "PoserWorkspace"
        };

        _editor = poser;
        poser.Closed += BeginCloseEditor;
        AddChild(poser);
    }

    private void PrepareEditor()
    {
        _music.Stop();
        _menu.Hide();
        Input.SetCustomMouseCursor(null);
    }

    private void BeginCloseEditor()
    {
        FadeTo(CloseEditor, null);
    }

    private void CloseEditor()
    {
        if (_editor is null)
            return;

        RemoveChild(_editor);
        _editor.QueueFree();
        _editor = null;
        ApplyDefaultCursor();
        _music.Play(TitleMusic);
        _menu.Show();
        SetMenuActive(true);
        RestoreFocus();
    }
}