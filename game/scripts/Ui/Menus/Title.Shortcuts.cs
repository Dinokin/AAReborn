using Godot;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Rendering;
using AAReborn.Settings;

namespace AAReborn.Ui.Menus;

public partial class Title
{
    private bool _screenshotPending;
    private Control? _quitReturnFocus;

    private void RestoreQuitFocus()
    {
        var focus = _quitReturnFocus;
        _quitReturnFocus = null;
        if (!_mouseNavigation && focus is not null && IsInstanceValid(focus) && focus.IsVisibleInTree() && focus.CanProcess())
        {
            focus.GrabFocus();
        }
    }

    internal static bool IsQuitShortcut(InputEvent input)
    {
        return input is InputEventKey key && GameCameraShortcuts.Code(key) == Key.Escape && !key.CtrlPressed && !key.AltPressed && !key.MetaPressed;
    }

    private bool HandleAutoPlayerShortcut(InputEvent input)
    {
        // DEVIATION: AAU toggles on any Z release; require plain Z outside text fields to preserve typing and undo.
        if (input is not InputEventKey { Keycode: Key.Z, Pressed: false, CtrlPressed: false, AltPressed: false, MetaPressed: false, ShiftPressed: false } || GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit)
            return false;

        const string AutoPlayerKey = "pc_auto_mode";

        return GameSettings.Instance.SetValue("additional", AutoPlayerKey, !CampusSocialRules.AdditionalFlag(AutoPlayerKey));
    }

    private bool HandleGlobalShortcut(InputEvent input)
    {
        if (input is not InputEventKey { Pressed: true, Echo: false } key || key.CtrlPressed || key.AltPressed || key.MetaPressed)
        {
            return false;
        }

        Key code = key.PhysicalKeycode == Key.None ? key.Keycode : key.PhysicalKeycode;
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
            else
            {
                OpenPrompt(PromptAction.Quit, _quitPanel);
            }

            return true;
        }
        if (_exitPrompt.Visible)
        {
            return false;
        }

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
                if (_creator is not null || GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit)
                {
                    return false;
                }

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

        FadeTo(
            OpenSettings,
            _selectSound,
            Colors.Black,
            ConfigFadeSeconds);
    }

    private void ShowShortcutSettings()
    {
        if (_settings is not null)
        {
            _settings.ShowShortcuts();

            return;
        }

        FadeTo(
            OpenShortcutSettings,
            _selectSound,
            Colors.Black,
            ConfigFadeSeconds);
    }

    private void OpenShortcutSettings()
    {
        OpenSettings();
        _settings!.ShowShortcuts();
    }

    private void SendShortcutWheel(Key key)
    {
        var position = GetViewport().GetMousePosition();
        var wheel = new InputEventMouseButton
        {
            ButtonIndex = key == Key.A ? MouseButton.WheelDown : MouseButton.WheelUp,
            Position = position,
            GlobalPosition = position,
            Pressed = true,
        };
        GetViewport().PushInput(wheel);
        _mouseNavigation = false;
    }

    private async void CaptureScreenshot()
    {
        if (_screenshotPending)
        {
            return;
        }

        _screenshotPending = true;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        string directory = ProjectSettings.GlobalizePath("user://screenshots");
        Error result = DirAccess.MakeDirRecursiveAbsolute(directory);
        if (result == Error.Ok)
        {
            string timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff", System.Globalization.CultureInfo.InvariantCulture);
            string path = Path.Combine(directory, $"AAReborn_{timestamp}.png");
            using var screenshot = GetViewport().GetTexture().GetImage();
            result = screenshot.SavePng(path);
        }
        _screenshotPending = false;
        if (result != Error.Ok)
        {
            string message = $"Could not save the screenshot: {ErrorDescription(result)}.";
            ShowSaveError(message);
        }
    }
}
