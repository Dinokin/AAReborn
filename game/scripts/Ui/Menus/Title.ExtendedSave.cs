using Godot;

public partial class Title
{
    private readonly NotificationLog _notifications = new();

    private bool HandleQuicksave(InputEvent input)
    {
        if (input is not InputEventKey { Pressed: false, Echo: false } key || GameCameraShortcuts.Code(key) != Key.F3 ||
            _bedroom is null || _settings is not null || _classScreen is not null || _exitPrompt.Visible ||
            _campus is { CanQuicksave: false } || GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit)
        {
            return false;
        }

        SaveClass();

        return true;
    }

    private void SaveOnPeriodChange(CampusPeriod period)
    {
        if (ExtendedSaveOptions.ShouldAutosave(period))
            SaveClass(automatic: true);
    }

    private void SaveClass(bool automatic = false, bool confirmed = false)
    {
        var saveError = GameSession.Instance.SaveActive(confirmed, _campus?.ReadSaveResume());
        if (saveError == Error.AlreadyExists && !automatic)
        {
            PlayClick(_confirmSound);
            OpenPrompt(PromptAction.OverwriteSave, Texture("sp_02_00_02.tga"));

            return;
        }

        if (!automatic)
            _submenuButton = null;

        if (saveError != Error.Ok)
        {
            string message = saveError == Error.AlreadyExists
                ? "This class name is already in use. Save manually to confirm replacing the existing save."
                : $"Could not save this class. {ErrorDescription(saveError)}.";
            ShowSaveError(message);

            return;
        }

        // DEVIATION: AAU moves the cursor after quicksaving; AAReborn posts a notification. Reason: acknowledge the save without disturbing the controls.
        _notifications.ShowNotice("Class saved.");
    }
}
