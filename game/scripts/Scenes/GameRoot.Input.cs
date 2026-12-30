using AAReborn.Gameplay;
using AAReborn.Gameplay.Modules;
using Godot;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private bool _mouseNavigation;
    private bool _quitOnBack;

    public override void _Input(InputEvent input)
    {
        if (_campusAwaitingReveal is not null)
        {
            GetViewport().SetInputAsHandled();

            return;
        }

        // Finish the incoming fade before dispatch so a fast click can start the next transition.
        if (_reveal is not null && input.IsPressed() && !input.IsEcho())
        {
            _reveal.Kill();
            CompleteSceneReveal();
        }

        bool transitioning = _fade.Visible && _reveal is null;

        if (!transitioning && _settings is null && input is InputEventKey { Pressed: true } pressed && GameSession.Instance.Modules is { } modules && modules.HasListeners(AauEventId.KeyPressed))
            modules.ReceiveKey(pressed.Keycode == Key.None ? pressed.PhysicalKeycode : pressed.Keycode, _campus?.ModuleKeyTarget);

        if (input is InputEventMouse mouse)
        {
            _mouseNavigation = true;
            _title?.Menu.ReleasePointerFocus(mouse);
        }
        else if (input is InputEventKey or InputEventJoypadButton or InputEventJoypadMotion)
        {
            _mouseNavigation = false;
        }

        if (transitioning || (_gameplayMenu is not { Visible: true } && _settings is null && (HandleAutoPlayerShortcut(input) || HandleQuicksave(input))) || HandleGlobalShortcut(input) || (input.IsActionPressed("menu_back") && _roster?.HandlesCameraButton(input) != true && TryBack()))
            GetViewport().SetInputAsHandled();
    }

    private bool TryBack()
    {
        if (_gameplayMenu is { Visible: true })
            DismissGameplayMenu();
        else if (_prompt.Visible)
            CancelPrompt();
        else if (_hardlinker is not null)
            _hardlinker.Back();
        else if (_download is not null)
            _download.Back();
        else if (_clubSetup is { Visible: true })
            _clubSetup.Back();
        else if (_classScreen is not null)
            _classScreen.Back();
        else if (_settings is not null)
            _settings.CloseSettings();
        else if (_roster is not null)
            _roster.Back();
        else
            return _title?.Menu.TryBack() == true;

        return true;
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (_prompt.TryCancel(input) || _title?.Menu.TryFocusNavigation(input) == true)
            GetViewport().SetInputAsHandled();
    }

    private void EnableGameplayBack()
    {
        SceneTree tree = GetTree();
        _quitOnBack = tree.QuitOnGoBack;
        tree.QuitOnGoBack = false;
        GetWindow().GoBackRequested += GameplayBack;
    }

    private void RestoreSystemBack()
    {
        GetWindow().GoBackRequested -= GameplayBack;
        GetTree().QuitOnGoBack = _quitOnBack;
    }

    private void GameplayBack()
    {
        if (_fade.Visible || TryBack() || _campus?.DismissOverlay(_mouseNavigation) == true)
            return;

        OpenGameplayMenu();
    }
}