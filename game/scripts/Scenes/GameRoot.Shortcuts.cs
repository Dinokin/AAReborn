using AAReborn.Gameplay;
using AAReborn.Rendering;
using AAReborn.Settings;
using AAReborn.Ui.Menus;
using Godot;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private bool HandleQuicksave(InputEvent input)
    {
        if (input is not InputEventKey { Pressed: false, Echo: false } key || GameCameraShortcuts.Code(key) != Key.F1)
            return false;

        return RequestQuicksave(SaveTrigger.Quicksave);
    }

    private bool HandleAutoPlayerShortcut(InputEvent input)
    {
        // DEVIATION: AAU toggles on any Z release; require a plain shortcut outside text fields to preserve typing and undo.
        if (input is not InputEventKey { Pressed: false, Echo: false, CtrlPressed: false, AltPressed: false, MetaPressed: false, ShiftPressed: false } key || GameCameraShortcuts.Code(key) != Key.Z || GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit)
            return false;

        return GameSession.Instance.ToggleAutoPlayer();
    }

    private bool HandleGlobalShortcut(InputEvent input)
    {
        if (input is not InputEventKey { Pressed: true, Echo: false } key || key.CtrlPressed || key.AltPressed || key.MetaPressed)
            return false;

        Key physical = GameCameraShortcuts.Physical(key);

        if (GameSettings.Instance.Shortcuts.Resolve(physical) is not { } code)
            return false;

        bool editingText = GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit;

        if (editingText && physical is not (Key.Escape or Key.Print))
            return false;

        switch (code)
        {
            case Key.Print:
                CaptureScreenshot();

                return true;
            case Key.Escape:
                return HandleEscapeShortcut();
            case Key.A:
            case Key.S:
                if (_prompt.Visible || _gameplayMenu is { Visible: true } || _hardlinker is not null || _download is not null || _editor is not null || editingText)
                    return false;

                SendShortcutWheel(code);

                return true;
            default:
                return false;
        }
    }

    private bool HandleEscapeShortcut()
    {
        if (_bedroom is not null)
        {
            GameplayBack();
        }
        else if (_prompt.Visible)
        {
            CancelPrompt();
        }
        else if (_hardlinker is not null)
        {
            _hardlinker.Back();
        }
        else if (_download is not null)
        {
            _download.Back();
        }
        else if (_title.Menu.TryBack())
        {
            return true;
        }
        else if (_editor is not null)
        {
            if (_settings is null)
                return false;

            _settings.CloseSettings();
        }
        else
        {
            OpenPrompt(PromptAction.Quit);
        }

        return true;
    }

    private void SendShortcutWheel(Key key)
    {
        Viewport viewport = GetViewport();
        Vector2 position = viewport.GetMousePosition();

        var wheel = new InputEventMouseButton
        {
            ButtonIndex = key == Key.A ? MouseButton.WheelDown : MouseButton.WheelUp,
            Position = position,
            GlobalPosition = position,
            Pressed = true
        };

        viewport.PushInput(wheel);
        _mouseNavigation = false;
    }
}