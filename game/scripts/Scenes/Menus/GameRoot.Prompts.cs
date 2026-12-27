using AAReborn.Ui;
using AAReborn.Ui.Menus;
using Godot;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private ConfirmationPrompt _prompt = null!;
    private PromptAction _promptAction = PromptAction.Quit;
    private Control? _quitReturnFocus;
    private bool _quitting;
    private AcceptDialog _saveError = null!;

    private void ShowSaveError(string message)
    {
        _saveError.DialogText = message;
        ModalDialogInput.PopupCentered(_saveError);
    }

    private void OpenPrompt(PromptAction action, string memberName = "")
    {
        _promptAction = action;

        if (action == PromptAction.Quit)
            _quitReturnFocus = GetViewport().GuiGetFocusOwner();

        MoveChild(_prompt, -1);
        _prompt.Open(_mouseNavigation, action, memberName);
        SetMenuActive(false);
    }

    private void CancelPrompt()
    {
        if (_quitting)
            return;

        PlayClick(_cancelSound);
        _overwriteSave = null;
        DismissPrompt();
    }

    private void DismissPrompt()
    {
        _prompt.Hide();
        SetMenuActive(true);

        if (_promptAction == PromptAction.Quit)
        {
            RestoreQuitFocus();

            return;
        }

        if (_classScreen is { Visible: true } && _settings is null && _clubSetup is not { Visible: true })
        {
            _classScreen.RestoreActionFocus(_mouseNavigation);

            return;
        }

        if (_promptAction == PromptAction.TransferOut && _roster is not null)
            _roster.RestoreActionFocus(_mouseNavigation);
        else
            RestoreFocus();
    }

    private void RestoreQuitFocus()
    {
        Control? focus = _quitReturnFocus;
        _quitReturnFocus = null;

        if (!_mouseNavigation && focus is not null && IsInstanceValid(focus) && focus.IsVisibleInTree() && focus.CanProcess())
            focus.GrabFocus();
    }

    private async void ConfirmPrompt()
    {
        if (_quitting)
            return;

        if (HandleSaveOrTransferPrompt())
            return;

        if (_settings is not null)
        {
            if (_promptAction == PromptAction.Title)
            {
                DismissPrompt();
                _settings.CloseSettings(true);

                return;
            }

            if (!_settings.SaveChanges())
            {
                DismissPrompt();

                return;
            }
        }

        if (_promptAction == PromptAction.Title && _bedroom is not null)
        {
            FadeTo(ReturnFromBedroom, _confirmSound);

            return;
        }

        _quitting = true;
        _prompt.ProcessMode = ProcessModeEnum.Disabled;
        GetViewport().GuiDisableInput = true;
        _music.Stop();
        PlayClick(_confirmSound);
        await ToSignal(_clickSound, AudioStreamPlayer.SignalName.Finished);
        GetTree().Quit();
    }

    private bool HandleSaveOrTransferPrompt()
    {
        switch (_promptAction)
        {
            case PromptAction.OverwriteSave:
                ConfirmSaveOverwrite();

                return true;
            case PromptAction.DeleteSave:
                DismissPrompt();
                PlayClick(_confirmSound);
                (_classScreen as LoadGameScreen)?.EraseSelected();

                return true;
            case PromptAction.TransferOut:
                DismissPrompt();
                _roster?.TransferOut(this);

                return true;
            case PromptAction.Quit:
            case PromptAction.Title:
            default:
                return false;
        }
    }

    private static string ErrorDescription(Error error)
    {
        return error switch
        {
            Error.FileCorrupt => "File corrupt",
            Error.InvalidData => "Invalid data",
            _ => error.ToString()
        };
    }
}