using AAReborn.AssetLoading;
using AAReborn.Gameplay;
using AAReborn.Rendering;
using AAReborn.Settings;
using AAReborn.Storage.Screenshots;
using Godot;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private Control? _quitReturnFocus;
    private bool _screenshotPending;
    private Task<Error>? _screenshotWrite;

    private void RestoreQuitFocus()
    {
        Control? focus = _quitReturnFocus;
        _quitReturnFocus = null;

        if (!_mouseNavigation && focus is not null && IsInstanceValid(focus) && focus.IsVisibleInTree() && focus.CanProcess())
            focus.GrabFocus();
    }

    private bool HandleAutoPlayerShortcut(InputEvent input)
    {
        // DEVIATION: AAU toggles on any Z release; require a plain shortcut outside text fields to preserve typing and undo.
        if (input is not InputEventKey { Pressed: false, Echo: false, CtrlPressed: false, AltPressed: false, MetaPressed: false, ShiftPressed: false } key || GameCameraShortcuts.Code(key) != Key.Z || GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit)
            return false;

        bool enabled = !GameSession.EffectiveAutoPlayer;
        bool clearedModuleOverride = GameSession.Instance.Modules?.ClearAutoPlayer() == true;

        return GameSettings.Instance.SetValue("additional", GameSettings.AutoPlayerKey, enabled) || clearedModuleOverride;
    }

    private bool HandleGlobalShortcut(InputEvent input)
    {
        if (input is not InputEventKey { Pressed: true, Echo: false } key || key.CtrlPressed || key.AltPressed || key.MetaPressed)
            return false;

        Key physical = GameCameraShortcuts.Physical(key);
        ShortcutBindings shortcuts = Assets.Instance.Appearance.Shortcuts;

        if (shortcuts.Resolve(physical) is not { } code)
            return false;

        if (GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit && physical is not (Key.F1 or Key.F2 or Key.Escape or Key.F11 or Key.Print))
            return false;

        if (code is Key.Print or Key.F11)
        {
            CaptureScreenshot();

            return true;
        }

        if (code == Key.Escape)
        {
            if (_exitPrompt.Visible)
            {
                CancelExit();
            }
            else if (_hardlinker is not null)
            {
                _hardlinker.Back();
            }
            else if (_download is not null)
            {
                _download.Back();
            }
            else if (_menu.TryBack())
            {
                return true;
            }
            else if (_creator is not null || _poser is not null)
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

        if (_exitPrompt.Visible)
            return false;

        if (_hardlinker is not null || _download is not null)
            return false;

        switch (code)
        {
            case Key.F1:
                ToggleShortcutSettings();

                return true;
            case Key.F2:
                ShowShortcutSettings();

                return true;
            case Key.A:
            case Key.S:
                if (_creator is not null || _poser is not null || GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit)
                    return false;

                SendShortcutWheel(code);

                return true;
            default:
                return false;
        }
    }

    private void ToggleShortcutSettings()
    {
        if (_settings is not null)
        {
            _settings.CloseSettings();

            return;
        }

        FadeTo(OpenSettings, _selectSound, Colors.Black, ConfigFadeSeconds);
    }

    private void ShowShortcutSettings()
    {
        if (_settings is not null)
        {
            _settings.ShowShortcuts();

            return;
        }

        FadeTo(OpenShortcutSettings, _selectSound, Colors.Black, ConfigFadeSeconds);
    }

    private void OpenShortcutSettings()
    {
        OpenSettings();
        _settings!.ShowShortcuts();
    }

    private void SendShortcutWheel(Key key)
    {
        Vector2 position = GetViewport().GetMousePosition();
        var wheel = new InputEventMouseButton { ButtonIndex = key == Key.A ? MouseButton.WheelDown : MouseButton.WheelUp, Position = position, GlobalPosition = position, Pressed = true };
        GetViewport().PushInput(wheel);
        _mouseNavigation = false;
    }

    private async void CaptureScreenshot()
    {
        if (_screenshotPending)
            return;

        _screenshotPending = true;
        Error result;

        try
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

            if (!IsInstanceValid(this) || !IsInsideTree())
                return;

            _screenshotWrite = ScreenshotFile.SaveCapture(GetViewport().GetTexture().GetImage(), Assets.Files);
            result = await _screenshotWrite;
        }
        finally
        {
            _screenshotWrite = null;
            _screenshotPending = false;
        }

        if (result != Error.Ok && IsInstanceValid(this) && IsInsideTree())
        {
            var message = $"Could not save the screenshot: {ErrorDescription(result)}.";
            ShowSaveError(message);
        }
    }
}