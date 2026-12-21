using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;
using AAReborn.Rendering;
using AAReborn.Settings;
using AAReborn.Ui;
using AAReborn.Ui.Campus;
using AAReborn.Ui.Menus;
using Godot;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private readonly NotificationLog _notifications = new();
    private SaveRequest? _overwriteSave;
    private SaveRequest? _pendingAutosave;
    private SaveRequest? _pendingQuicksave;
    private bool _saveCallbackScheduled;

    private bool HandleQuicksave(InputEvent input)
    {
        if (input is not InputEventKey { Pressed: false, Echo: false } key || GameCameraShortcuts.Code(key) != Key.F3 || _bedroom is not { } bedroom || GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit)
            return false;

        var request = new SaveRequest(bedroom, _campus, _campus?.Period, SaveTrigger.Quicksave);

        if (CanSaveRequestedMoment(request))
            _pendingQuicksave = request;

        return true;
    }

    private void SaveOnPeriodChange(CampusPeriod period)
    {
        _pendingAutosave = _bedroom is { } bedroom && ExtendedSaveOptions.ShouldAutosave(period) ? new SaveRequest(bedroom, _campus, period, SaveTrigger.Autosave) : null;
    }

    private void SchedulePendingSaves()
    {
        if (_saveCallbackScheduled || (_pendingQuicksave is null && _pendingAutosave is null))
            return;

        _saveCallbackScheduled = true;
        Callable.From(ProcessPendingSaves).CallDeferred();
    }

    private async void ProcessPendingSaves()
    {
        try
        {
            await ProcessSavesAsync();
        }
        finally
        {
            _saveCallbackScheduled = false;
        }
    }

    private async Task ProcessSavesAsync()
    {
        if (_pendingQuicksave is { } quicksave)
        {
            _pendingQuicksave = null;

            if (MatchesSaveMoment(quicksave) && CanSaveRequestedMoment(quicksave))
            {
                SaveRequest? simultaneous = _pendingAutosave;
                Error result = await SaveClassAsync(quicksave);

                if (!IsInstanceValid(this) || !IsInsideTree())
                    return;

                if (result == Error.Ok && simultaneous is not null && ReferenceEquals(_pendingAutosave, simultaneous) && MatchesSaveMoment(simultaneous))
                    _pendingAutosave = null;
            }
        }

        if (_pendingAutosave is not { Period: { } period } autosave)
            return;

        if (!MatchesSaveMoment(autosave) || !ExtendedSaveOptions.ShouldAutosave(period))
        {
            _pendingAutosave = null;

            return;
        }

        if (CanSaveRequestedMoment(autosave) && await SaveClassAsync(autosave) != Error.Busy && ReferenceEquals(_pendingAutosave, autosave))
            _pendingAutosave = null;
    }

    private bool MatchesSaveMoment(SaveRequest request) => ReferenceEquals(request.Bedroom, _bedroom) && ReferenceEquals(request.Campus, _campus) && (request.Campus is { } campus ? campus.Period == request.Period : request.Period != CampusPeriod.Home || GameSession.Instance.CanSleep);

    private bool CanSaveRequestedMoment(SaveRequest request)
    {
        if (_fade.Visible || _settings is not null || _classScreen is not null || _roster is not null || _exitPrompt.Visible || GetNodeOrNull<AcceptDialog>("SaveError")?.Visible == true)
            return false;

        return request.Campus is { } campus ? campus.CanSaveSnapshot() : request.Bedroom.IsVisibleInTree() && request.Bedroom.CanProcess();
    }

    private void ClearPendingSaves()
    {
        _pendingQuicksave = null;
        _pendingAutosave = null;
        _overwriteSave = null;
    }

    private async void SaveFromMenu()
    {
        if (_bedroom is { } bedroom)
            await SaveClassAsync(new SaveRequest(bedroom, _campus, _campus?.Period, _campus is null ? SaveTrigger.BedroomButton : SaveTrigger.Quicksave));
    }

    private async void ConfirmSaveOverwrite()
    {
        SaveRequest? request = _overwriteSave;
        _overwriteSave = null;
        DismissPrompt();

        if (request is null || !MatchesSaveMoment(request) || !CanSaveRequestedMoment(request))
            return;

        request = request with
        {
            Confirmed = true
        };

        if (request.Trigger == SaveTrigger.BedroomButton)
            await SaveClassAsync(request);
        else
            _pendingQuicksave = request;
    }

    private async Task<Error> SaveClassAsync(SaveRequest request)
    {
        Error saveError = await GameSession.Instance.SaveActiveAsync(request.Confirmed);

        if (!IsInstanceValid(this) || !IsInsideTree() || !MatchesSaveMoment(request))
            return saveError;

        if (saveError == Error.Busy)
            return saveError;

        if (saveError == Error.AlreadyExists && request.Trigger != SaveTrigger.Autosave)
        {
            if (!CanSaveRequestedMoment(request))
                return saveError;

            _overwriteSave = request;
            PlayClick(_confirmSound);
            OpenPrompt(PromptAction.OverwriteSave);

            return saveError;
        }

        if (request.Trigger != SaveTrigger.Autosave)
            _submenuButton = null;

        if (saveError != Error.Ok)
        {
            string message = saveError == Error.AlreadyExists ? "This class name is already in use. Save manually to confirm replacing the existing save." : $"Could not save this class. {ErrorDescription(saveError)}.";
            ShowSaveError(message);
        }
        else if (request.Trigger == SaveTrigger.BedroomButton)
        {
            PlayClick(_confirmSound);
            _bedroom?.ShowSaved();
        }
        else
        {
            // DEVIATION: AAU moves the cursor after quicksaving; AAReborn posts a notification. Reason: acknowledge the save without disturbing the controls.
            _notifications.ShowNotice("Class saved.");
        }

        return saveError;
    }

    private enum SaveTrigger
    {
        BedroomButton,
        Quicksave,
        Autosave
    }

    private sealed record SaveRequest(BedroomScreen Bedroom, CampusScreen? Campus, CampusPeriod? Period, SaveTrigger Trigger)
    {
        internal bool Confirmed { get; init; }
    }
}