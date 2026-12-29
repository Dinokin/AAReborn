using AAReborn.Gameplay;
using AAReborn.Gameplay.Class;
using AAReborn.Storage.Saves;
using AAReborn.Ui.Menus;
using Godot;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private const string NewGameScene = "res://game/scenes/NewGameScreen.tscn";
    private const string ClubSetupScene = "res://game/scenes/ClubSetupScreen.tscn";
    private const string LoadGameScene = "res://game/scenes/LoadGameScreen.tscn";
    private ClassSetupScreen? _classScreen;
    private ClubSetupScreen? _clubSetup;

    private void OpenClassScreen(bool newClass)
    {
        GetViewport().GuiGetFocusOwner()?.ReleaseFocus();
        SetMenuActive(false);

        if (newClass)
        {
            NewGameScreen screen = Instantiate<NewGameScreen>(NewGameScene);
            screen.Closed += () => FadeTo(ReturnFromClassScreen, _cancelSound);
            screen.ConfirmRequested += () => FadeTo(OpenClubSetup, _confirmSound);
            _classScreen = screen;
        }
        else
        {
            LoadGameScreen screen = Instantiate<LoadGameScreen>(LoadGameScene);
            screen.Closed += CancelLoad;
            screen.LoadRequested += RequestLoad;
            screen.DeleteRequested += RequestDelete;
            screen.OperationFailed += ShowSaveError;
            screen.ListAction += () => PlayClick(_listSound);
            _classScreen = screen;
        }

        AddChild(_classScreen);
    }

    private void CancelLoad()
    {
        PlayClick(_cancelSound);
        ReturnFromClassScreen();
    }

    private void ReturnFromClassScreen()
    {
        _classScreen?.Hide();
        _classScreen?.QueueFree();
        _classScreen = null;
        DiscardClubSetup();
        SetMenuActive(true);
        RestoreFocus();
    }

    private void OpenClubSetup()
    {
        if (_classScreen is null)
            return;

        _classScreen.Hide();
        _classScreen.ProcessMode = ProcessModeEnum.Disabled;

        if (_clubSetup is null)
        {
            _clubSetup = Instantiate<ClubSetupScreen>(ClubSetupScene);
            _clubSetup.Closed += () => FadeTo(ReturnFromClubSetup, _cancelSound);
            _clubSetup.Confirmed += () => FadeTo(EnterBedroom, _confirmSound, Colors.White);
            _clubSetup.NameClicked += () => PlayClick(_selectSound);
            _clubSetup.CategoryClicked += () => PlayClick(_confirmSound);
            AddChild(_clubSetup);
        }

        _clubSetup.Show();
        _clubSetup.ProcessMode = ProcessModeEnum.Inherit;
    }

    private void ReturnFromClubSetup()
    {
        if (_clubSetup is null || _classScreen is null)
            return;

        _clubSetup.Hide();
        _clubSetup.ProcessMode = ProcessModeEnum.Disabled;
        _classScreen.Show();
        _classScreen.ProcessMode = ProcessModeEnum.Inherit;
        _classScreen.FocusDone();
    }

    private void DiscardClubSetup()
    {
        _clubSetup?.Hide();
        _clubSetup?.QueueFree();
        _clubSetup = null;
    }

    private void EnterBedroom()
    {
        if (_classScreen is not NewGameScreen screen || _clubSetup is null)
            return;

        IReadOnlyList<Club> clubDetails = _clubSetup.ClubDetails();
        ClassData draft = screen.CreateClass(clubDetails);

        if (NewGameScreen.ClassNameError(draft) is { } error)
        {
            ShowSaveError(error);

            return;
        }

        DiscardClubSetup();
        screen.QueueFree();
        _classScreen = null;
        GameSession.Instance.BeginClass(draft);
        OpenBedroom();
    }

    private void RequestLoad(ClassSave saveRecord)
    {
        if (_settings is not null && !_settings.SaveChanges())
        {
            ReturnFromClassScreen();

            return;
        }

        if (_fade.Visible)
            return;

        PlayClick(_confirmSound);
        CoverScene(() => LoadBedroom(saveRecord), Colors.White, FadeSeconds);
    }

    private async void LoadBedroom(ClassSave saveRecord)
    {
        ClearPendingSaves();

        try
        {
            await GameSession.Instance.ResumeClassAsync(saveRecord);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            if (!IsInstanceValid(this) || !IsInsideTree())
                return;

            ShowSaveError(error.Message);
            Reveal(CreateTween(), FadeSeconds);

            return;
        }

        if (!IsInstanceValid(this) || !IsInsideTree())
            return;

        _classScreen?.Hide();
        _classScreen?.QueueFree();
        _classScreen = null;
        _settings?.Hide();
        _settings?.QueueFree();
        _settings = null;
        _settingsOrigin = null;
        DiscardRoster();
        DiscardCampus();
        _bedroom?.Hide();
        _bedroom?.QueueFree();
        _submenuButton = null;
        OpenBedroom();

        if (GameSession.Instance.IsMorning && saveRecord.Resume is { Period: not null } resume)
            OpenCampus(resume);

        Reveal(CreateTween(), FadeSeconds);
    }

    private void RequestDelete()
    {
        PlayClick(_listSound);
        OpenPrompt(PromptAction.DeleteSave);
    }
}