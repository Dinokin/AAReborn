using Godot;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;
using AAReborn.Rendering;
using AAReborn.Settings;
using AAReborn.Ui;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private enum SaveTrigger
    {
        BedroomButton,
        Quicksave,
        Autosave,
    }

    private readonly NotificationLog _notifications = new();
    private SaveTrigger _overwriteSaveTrigger;

    private bool HandleQuicksave(InputEvent input)
    {
        if (input is not InputEventKey { Pressed: false, Echo: false } key || GameCameraShortcuts.Code(key) != Key.F3 ||
            _bedroom is null || _settings is not null || _classScreen is not null || _exitPrompt.Visible ||
            _campus is { CanQuicksave: false } || GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit)
        {
            return false;
        }

        SaveClass(SaveTrigger.Quicksave);

        return true;
    }

    private void SaveOnPeriodChange(CampusPeriod period)
    {
        if (ExtendedSaveOptions.ShouldAutosave(period))
            SaveClass(SaveTrigger.Autosave);
    }

    private void SaveClass(SaveTrigger trigger, bool confirmed = false)
    {
        var saveError = GameSession.Instance.SaveActive(confirmed, _campus?.ReadSaveResume());
        if (saveError == Error.AlreadyExists && trigger != SaveTrigger.Autosave)
        {
            _overwriteSaveTrigger = trigger;
            PlayClick(_confirmSound);
            OpenPrompt(PromptAction.OverwriteSave, Texture("sp_02_00_02.tga"));

            return;
        }

        if (trigger != SaveTrigger.Autosave)
            _submenuButton = null;

        if (saveError != Error.Ok)
        {
            string message = saveError == Error.AlreadyExists
                ? "This class name is already in use. Save manually to confirm replacing the existing save."
                : $"Could not save this class. {ErrorDescription(saveError)}.";
            ShowSaveError(message);

            return;
        }

        if (trigger == SaveTrigger.BedroomButton)
        {
            PlayClick(_confirmSound);
            _bedroom?.ShowSaved();

            return;
        }

        // DEVIATION: AAU moves the cursor after quicksaving; AAReborn posts a notification. Reason: acknowledge the save without disturbing the controls.
        _notifications.ShowNotice("Class saved.");
    }
}
