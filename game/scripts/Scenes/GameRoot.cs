using Godot;
using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Characters;
using AAReborn.Formats.Original.ClassSaves;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Events;
using AAReborn.Gameplay.Modules;
using AAReborn.Settings;
using AAReborn.Storage.Saves;
using AAReborn.Ui;
using AAReborn.Ui.Campus;
using AAReborn.Ui.Campus.Dialogue;
using AAReborn.Ui.Encounter;
using AAReborn.Ui.Menus;

namespace AAReborn.Scenes;

public partial class GameRoot : Control
{
    private enum PromptAction
    {
        Quit = 0,
        Title = 1,
        OverwriteSave = 2,
        DeleteSave = 3,
        TransferOut = 4,
    }

    private const int TitleMusic = 11;
    private const int SundayBedroomMusic = 13;
    private const uint CampusDepartureMusicFadeMilliseconds = 300;
    private const string NewGameScene = "res://game/scenes/NewGameScreen.tscn";
    private const string ClubSetupScene = "res://game/scenes/ClubSetupScreen.tscn";
    private const string BedroomScene = "res://game/scenes/BedroomScreen.tscn";
    private const string CampusScene = "res://game/scenes/CampusScreen.tscn";
    private const string RosterScene = "res://game/scenes/RosterScreen.tscn";
    private const string LoadGameScene = "res://game/scenes/LoadGameScreen.tscn";
    private const string SettingsScene = "res://game/scenes/SettingsScreen.tscn";
    private const double FadeSeconds = 0.5;
    private const double ConfigFadeSeconds = 0.25;
    private const double SleepFadeSeconds = 1.0;
    private const double SleepRevealSeconds = 0.8;
    private TitleMenu _menu = null!;
    private TitlePrompt _exitPrompt = null!;
    private AudioStreamPlayer _music = null!;
    private AudioStreamPlayer _clickSound = null!;
    private ColorRect _fade = null!;

    private Texture2D? _cursor;
    private AudioStream? _confirmSound;
    private AudioStream? _cancelSound;
    private AudioStream? _selectSound;
    private AudioStream? _listSound;
    private Texture2D? _quitPanel;
    private SettingsScreen? _settings;
    private Control? _settingsOrigin;
    private Control? _submenuButton;
    private ClassMenuScreen? _classScreen;
    private ClubSetupScreen? _clubSetup;
    private BedroomScreen? _bedroom;
    private CampusScreen? _departingCampus;
    private CampusScreen? _campus;
    private CampusScreen? _campusAwaitingReveal;
    private RosterScreen? _roster;
    private Control? _rosterOrigin;
    private PromptAction _promptAction = PromptAction.Quit;
    private bool _quitting;
    private bool _subscribed;
    private bool _mouseNavigation;

    public override void _Ready()
    {
        _menu = GetNode<TitleMenu>("Menu");
        _exitPrompt = GetNode<TitlePrompt>("ExitPrompt");
        _music = GetNode<AudioStreamPlayer>("Music");
        _clickSound = GetNode<AudioStreamPlayer>("ClickSound");
        var transitionLayer = GetNode<CanvasLayer>("TransitionLayer");
        _fade = transitionLayer.GetNode<ColorRect>("Fade");
        transitionLayer.AddChild(_notifications);
        transitionLayer.MoveChild(_notifications, _fade.GetIndex());
        Assets.Instance.MissingAsset += ShowMissingAsset;

        var background = Assets.Instance.Texture("sp_14_00_00.bmp");
        _quitPanel = Assets.Instance.Texture("sp_02_00_00.tga");
        var yesArt = Assets.Instance.Texture("sp_02_01_00.tga");
        var noArt = Assets.Instance.Texture("sp_02_01_01.tga");
        if (background is null || _quitPanel is null || yesArt is null || noArt is null || !_menu.BindButtons() || !LoadMenuFeedback())
        {
            ShowMissingAssets();

            return;
        }

        GetNode<TextureRect>("Background").Texture = background;
        _exitPrompt.BindArt(_quitPanel, yesArt, noArt);
        _exitPrompt.Confirmed += ConfirmExit;
        _exitPrompt.Cancelled += CancelExit;

        _menu.Chosen += Choose;
        _menu.AddEditorLaunchers();
        _menu.Show();
        GameSession.Instance.CatalogChanged += _menu.RefreshLoadAvailability;
        GameSession.Instance.ModuleNotice += _notifications.ShowNotice;
        GameSession.Instance.ModuleEncounterRequested += OpenModuleEncounter;
        GameSettings.Instance.ValueChanged += ApplySoundSettings;
        _subscribed = true;
        _menu.RefreshLoadAvailability();
        ApplySoundSettings("sound", "");

        PlayMusic(TitleMusic);
        Tween introTween = BeginFade(Colors.White, 1);
        Reveal(introTween, FadeSeconds);
    }

    public override void _ExitTree()
    {
        Assets.Instance.MissingAsset -= ShowMissingAsset;
        if (_subscribed)
        {
            GameSession.Instance.CatalogChanged -= _menu.RefreshLoadAvailability;
            GameSession.Instance.ModuleNotice -= _notifications.ShowNotice;
            GameSession.Instance.ModuleEncounterRequested -= OpenModuleEncounter;
            GameSettings.Instance.ValueChanged -= ApplySoundSettings;
        }
        if (_cursor is not null)
        {
            Input.SetCustomMouseCursor(null);
        }
    }

    private void ShowMissingAsset(string path)
    {
        if (OS.GetThreadCallerId() == OS.GetMainThreadId())
            ShowNotice();
        else
            Callable.From(ShowNotice).CallDeferred();

        void ShowNotice()
        {
            if (IsInstanceValid(_notifications) && _notifications.IsInsideTree())
                _notifications.ShowNoticeIfAbsent($"Asset not found: {path}");
        }
    }

    private bool LoadMenuFeedback()
    {
        _selectSound = Sound(MenuSound.Select);
        _confirmSound = Sound(MenuSound.Confirm);
        _cancelSound = Sound(MenuSound.Cancel);
        _listSound = Sound(MenuSound.List);
        _cursor = Assets.Instance.Texture("sp_08_00_02.tga");
        if (_selectSound is null || _confirmSound is null || _cancelSound is null ||
            _listSound is null || _cursor is null)
        {
            return false;
        }

        Input.SetCustomMouseCursor(_cursor, Input.CursorShape.Arrow, Vector2.Zero);

        return true;
    }

    private static AudioStream? Sound(MenuSound cue)
    {
        Assets assets = Assets.Instance;
        int slot = (int)cue;
        string cueFileName = $"dse_00_{slot:00}.wav";

        return assets.Sound(cueFileName);
    }

    private static T Instantiate<T>(string path) where T : Node
    {
        return GD.Load<PackedScene>(path).Instantiate<T>();
    }

    private void Choose(TitleChoice choice)
    {
        switch (choice)
        {
            case TitleChoice.Quit:
                OpenPrompt(PromptAction.Quit, _quitPanel);
                break;
            case TitleChoice.Config:
                FadeTo(
                    OpenSettings,
                    _confirmSound,
                    Colors.Black,
                    ConfigFadeSeconds);
                break;
            case TitleChoice.NewGame:
            case TitleChoice.LoadGame:
                FadeTo(() => OpenClassScreen(choice == TitleChoice.NewGame), _confirmSound);
                break;
            case TitleChoice.Creator:
                FadeTo(OpenCreator, _confirmSound);
                break;
            case TitleChoice.Poser:
                FadeTo(OpenPoser, _confirmSound);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(choice), choice, null);
        }
    }

    private void OpenSettings()
    {
        SetMenuActive(false);
        _settingsOrigin = _submenuButton;
        _submenuButton = null;
        _settings = Instantiate<SettingsScreen>(SettingsScene);
        _settings.Closed += ReturnFromSettings;
        _settings.FooterActionRequested += OnSubmenuAction;
        AddChild(_settings);
    }

    private void OpenClassScreen(bool newClass)
    {
        GetViewport().GuiGetFocusOwner()?.ReleaseFocus();
        SetMenuActive(false);
        if (newClass)
        {
            var screen = Instantiate<NewGameScreen>(NewGameScene);
            screen.Closed += () => FadeTo(
                ReturnFromClassScreen,
                _cancelSound);
            screen.ConfirmRequested += () => FadeTo(
                OpenClubSetup,
                _confirmSound);
            _classScreen = screen;
        }
        else
        {
            var screen = Instantiate<LoadGameScreen>(LoadGameScene);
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

    private void OpenRoster()
    {
        OpenRoster(statue: false);
    }

    private void OpenRoster(bool statue)
    {
        SetMenuActive(false);
        _rosterOrigin = _submenuButton;
        _submenuButton = null;
        _roster = Instantiate<RosterScreen>(RosterScene);
        if (_campus is { } campus)
        {
            _roster.ConfigureCampus(statue);
            if (!statue)
            {
                _roster.ReadCampusStatus = campus.ReadRosterStatus;
                _roster.CampusTargetSelected += targetSeat =>
                {
                    campus.SelectRosterTarget(targetSeat);
                    CloseRoster(_confirmSound);
                };
            }
        }
        _roster.Closed += CloseRoster;
        _roster.OperationFailed += ShowSaveError;
        _roster.TransferOutRequested += RequestTransferOut;
        _roster.MemberChanged += () => PlayClick(_confirmSound);
        _roster.PickerOpened += () => PlayClick(_selectSound);
        _roster.PickerBacked += () => PlayClick(_cancelSound);
        _roster.CardSelected += () => PlayClick(_listSound);
        _roster.WardrobeClosing += (close, applied) =>
        {
            AudioStream? wardrobeCue = applied ? _confirmSound : _cancelSound;
            FadeTo(
                close,
                wardrobeCue);
        };
        _roster.WardrobePresetCue += cue =>
        {
            AudioStream? presetCue = Sound(cue);
            PlayClick(presetCue);
        };
        _roster.SeatClicked += () => PlayClick(_confirmSound);
        _roster.ActionRequested += OnSubmenuAction;
        AddChild(_roster);
    }

    private void CloseRoster()
    {
        CloseRoster(_cancelSound);
    }

    private void CloseRoster(AudioStream? cue)
    {
        var origin = _rosterOrigin;
        DiscardRoster();
        _bedroom?.RefreshRoom();
        SetMenuActive(true);
        if (origin is not null && IsInstanceValid(origin))
        {
            origin.GrabFocus(hideFocus: _mouseNavigation);
        }
        else
        {
            _campus?.RestoreRosterFocus(hideFocus: _mouseNavigation);
        }

        PlayClick(cue);
    }

    private void DiscardRoster()
    {
        _roster?.Hide();
        _roster?.QueueFree();
        _roster = null;
        _rosterOrigin = null;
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
        {
            return;
        }

        _classScreen.Hide();
        _classScreen.ProcessMode = ProcessModeEnum.Disabled;
        if (_clubSetup is null)
        {
            _clubSetup = Instantiate<ClubSetupScreen>(ClubSetupScene);
            _clubSetup.Closed += () => FadeTo(
                ReturnFromClubSetup,
                _cancelSound);
            _clubSetup.Confirmed += () => FadeTo(
                EnterBedroom,
                _confirmSound,
                Colors.White);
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
        {
            return;
        }

        _clubSetup.Hide();
        _clubSetup.ProcessMode = ProcessModeEnum.Disabled;
        _classScreen.Show();
        _classScreen.ProcessMode = ProcessModeEnum.Inherit;
        _classScreen.GetNode<TextureButton>("Done").GrabFocus();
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
        {
            return;
        }

        IReadOnlyList<Club> clubDetails = _clubSetup.ClubDetails();
        var draft = screen.CreateClass(clubDetails);
        if (ClassSaveFile.ValidateHeaderNames(draft) is { } error)
        {
            ShowSaveError(error.Field switch
            {
                ClassHeaderNameField.University => "Enter a university name that fits AA2's character set and length limit.",
                ClassHeaderNameField.Club => $"The club name \"{error.Name}\" must fit AA2's character set and length limit.",
                _ => throw new ArgumentOutOfRangeException(nameof(error))
            });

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
        FadeTo(
            () => LoadBedroom(saveRecord),
            _confirmSound,
            Colors.White);
    }

    private void LoadBedroom(ClassSave saveRecord)
    {
        ClearPendingSaves();
        try
        {
            GameSession.Instance.ResumeClass(saveRecord);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            ShowSaveError(error.Message);

            return;
        }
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
    }

    private void OpenBedroom()
    {
        _bedroom = Instantiate<BedroomScreen>(BedroomScene);
        _bedroom.ActionRequested += OnSubmenuAction;
        _bedroom.Closed += () => FadeTo(
            ReturnFromBedroom,
            _cancelSound);
        AddChild(_bedroom);
        PlayBedroomMusic();
    }

    private void PlayBedroomMusic()
    {
        PlayMusic(GameSession.Instance.Weekday == DayOfWeek.Sunday ? SundayBedroomMusic : TitleMusic);
    }

    private void DepartForCampus()
    {
        var saves = GameSession.Instance;
        if (!saves.CanLeaveBedroom || _fade.Visible)
            return;

        var details = saves.ActiveDetails();
        if (_bedroom is null || details is null || !details.Roster.TryGetValue(details.PlayerSeat, out var player))
            return;

        // The native departure button starts the campus music fade before the room transition (0x447050).
        RequestMusic(CampusMusicRules.DefaultTrack, CampusDepartureMusicFadeMilliseconds);
        PlayClick(_confirmSound);
        var tween = BeginFade(Colors.Black, 0);
        _departingCampus = CreateCampus(details, player);
        _departingCampus.PrepareDeparture();
        AddChild(_departingCampus);
        tween.TweenProperty(_fade, "color:a", 1.0, CampusEvents.PreparationSeconds);
        tween.TweenCallback(Callable.From(RevealDeparture));
    }

    private void RevealDeparture()
    {
        if (_departingCampus is not { } campus)
            return;

        if (!campus.DepartureReady)
        {
            campus.DeparturePrepared += RevealDeparture;

            return;
        }

        campus.DeparturePrepared -= RevealDeparture;
        _departingCampus = null;
        _campus = campus;
        campus.FinishDeparture();
        FinishOpeningCampus(resuming: false);
        Reveal(CreateTween(), CampusEvents.RevealSeconds);
    }

    private void OpenCampus(ClassSaveResume resume)
    {
        var details = GameSession.Instance.ActiveDetails();
        if (_bedroom is null || details is null || !details.Roster.TryGetValue(details.PlayerSeat, out var player))
        {
            PlayBedroomMusic();

            return;
        }

        _campus = CreateCampus(details, player, resume);
        if (resume.Snapshot is not null && _fade.Visible)
            _campus.ProcessMode = ProcessModeEnum.Disabled;

        AddChild(_campus);
        FinishOpeningCampus(resuming: true);
    }

    private CampusScreen CreateCampus(ClassData details, RosterMember player, ClassSaveResume? resume = null)
    {
        var campus = Instantiate<CampusScreen>(CampusScene);
        int? pregnancyExpulsion = resume is null ? GameSession.Instance.Social.PregnancyExpulsionSubject() : null;
        campus.Configure(details, player, pregnancyExpulsion, resume);
        campus.HomeRequested += ReturnFromCampusTransition;
        campus.PeriodStarted += SaveOnPeriodChange;
        campus.NoticeRequested += _notifications.ShowNotice;
        campus.CueRequested += cue =>
        {
            var sound = cue switch
            {
                CampusCue.Open => _listSound,
                CampusCue.Confirm => _confirmSound,
                CampusCue.Back => _cancelSound,
                _ => _cancelSound,
            };
            PlayClick(sound);
        };
        campus.RosterRequested += () => FadeTo(
            OpenRoster,
            _listSound,
            Colors.Black,
            ConfigFadeSeconds);
        campus.StatueRequested += () => FadeTo(
            () => OpenRoster(statue: true),
            _listSound,
            Colors.Black,
            ConfigFadeSeconds);
        campus.EncountersRequested += OpenEncounter;
        campus.EncounterInterruptionResolved += ContinueCampusEncounterInterruption;
        campus.EncounterTerminalFinished += FinishEncounterTerminal;
        campus.ReadMusicPlayback = MusicPlayback;
        campus.MusicRequested += RequestCampusMusic;

        return campus;
    }

    private void FinishOpeningCampus(bool resuming)
    {
        var campus = _campus!;
        if (!campus.RoomAvailable || !GameSession.Instance.TryLeaveBedroom(campus.HasPregnancyExpulsion || resuming))
        {
            DiscardCampus();
            PlayBedroomMusic();
            ShowSaveError("The original campus data could not be loaded.");

            return;
        }

        _submenuButton = null;
        _bedroom!.Hide();
        _bedroom.ProcessMode = ProcessModeEnum.Disabled;

        if (campus.RestoredSnapshot)
        {
            if (_fade.Visible)
                _campusAwaitingReveal = campus;
            else
                campus.ResumeRestoredPresentation();

            return;
        }

        // DEVIATION: original starts this track during bedroom departure; now campus resumes start it during loading. Reason: direct loads skip departure.
        if (resuming)
            RequestMusic(CampusMusicRules.DefaultTrack, fadeMilliseconds: 0);

        campus.RefreshMusic();
        if (!campus.HasPregnancyExpulsion && !resuming)
            SaveOnPeriodChange(CampusPeriod.BeforeClass);
    }

    private void ReturnFromCampusTransition()
    {
        // Campus has already reached full black; reveal the bedroom directly.
        var tween = BeginFade(Colors.Black, 1);
        if (_campus?.ContinuePeriodBell(this) == true)
            tween.SetIgnoreTimeScale(true);

        ReturnFromCampus();
        SaveOnPeriodChange(CampusPeriod.Home);
        Reveal(tween, CampusScreen.PeriodRevealSeconds);
    }

    private void ReturnFromCampus()
    {
        DiscardCampus();
        GameSession.Instance.ReturnFromCampus();
        _submenuButton = null;
        if (_bedroom is not null)
        {
            _bedroom.RefreshRoom();
            _bedroom.ProcessMode = ProcessModeEnum.Inherit;
            _bedroom.Show();
        }
        PlayBedroomMusic();
    }

    private void DiscardCampus()
    {
        ClearPendingSaves();
        _campusAwaitingReveal = null;
        _departingCampus?.QueueFree();
        _departingCampus = null;
        _campus?.Autonomy?.FinalizePendingEncounters();
        _campus?.Hide();
        _campus?.QueueFree();
        _campus = null;
    }

    private void Sleep()
    {
        if (!GameSession.Instance.CanSleep)
        {
            return;
        }

        FadeTo(
            () =>
        {
            if (!GameSession.Instance.TrySleep())
            {
                return;
            }

            _submenuButton = null;
            _bedroom?.RefreshRoom();
            PlayBedroomMusic();
        },
            _confirmSound,
            duration: SleepFadeSeconds,
            revealDuration: SleepRevealSeconds);
    }

    private void ReturnFromBedroom()
    {
        _exitPrompt.Hide();
        DiscardRoster();
        DiscardCampus();
        _bedroom?.Hide();
        _bedroom?.QueueFree();
        _bedroom = null;
        GameSession.Instance.EndClass();
        _submenuButton = null;
        _menu.ProcessMode = ProcessModeEnum.Inherit;
        RestoreFocus();
        PlayMusic(TitleMusic);
    }

    private void ReturnFromSettings(bool confirmed)
    {
        if (confirmed)
        {
            FadeTo(
                CloseSettingsToTitle,
                _confirmSound);

            return;
        }

        PlayClick(_cancelSound);
        CloseSettings();
    }

    private void CloseSettings()
    {
        _settings?.Hide();
        _settings?.QueueFree();
        _settings = null;
        _submenuButton = _settingsOrigin;
        _settingsOrigin = null;
        SetMenuActive(true);
        RestoreFocus();
    }

    private void CloseSettingsToTitle()
    {
        CloseSettings();
        if (_bedroom is not null)
        {
            ReturnFromBedroom();
        }
    }

    private void OnSubmenuAction(MenuAction action, Control button)
    {
        if (action == MenuAction.Clothes && _roster is { } roster)
        {
            FadeTo(
                roster.OpenWardrobe,
                _confirmSound);

            return;
        }

        _submenuButton = button;
        var fromBedroom = _bedroom?.IsAncestorOf(button) == true;
        switch (action)
        {
            case MenuAction.Load:
                LoadFromSubmenu(fromBedroom);
                break;
            case MenuAction.Save:
                SaveBedroom();
                break;
            case MenuAction.Sleep:
                Sleep();
                break;
            case MenuAction.Depart:
                DepartForCampus();
                break;
            case MenuAction.Roster:
                FadeTo(
                    OpenRoster,
                    _confirmSound,
                    Colors.Black,
                    ConfigFadeSeconds);
                break;
            case MenuAction.Config:
                FadeTo(
                    OpenSettings,
                    _selectSound,
                    Colors.Black,
                    ConfigFadeSeconds);
                break;
            case MenuAction.Quit:
            case MenuAction.Title:
            case MenuAction.Clothes:
            default:
                OpenSubmenuPrompt(action, fromBedroom);
                break;
        }
    }

    private void LoadFromSubmenu(bool fromBedroom)
    {
        if (!fromBedroom)
        {
            PlayClick(_selectSound);
        }

        OpenClassScreen(false);
    }

    private void OpenSubmenuPrompt(MenuAction action, bool fromBedroom)
    {
        if (!fromBedroom)
        {
            PlayClick(_selectSound);
        }

        var panel = action == MenuAction.Title ? Assets.Instance.Texture("sp_02_00_01.tga") : _quitPanel;
        if (panel is not null)
        {
            var prompt = action == MenuAction.Title ? PromptAction.Title : PromptAction.Quit;
            OpenPrompt(prompt, panel);
        }
    }

    private void RequestDelete()
    {
        PlayClick(_listSound);
        Texture2D? deletePanel = Assets.Instance.Texture("sp_02_00_03.tga");
        OpenPrompt(PromptAction.DeleteSave, deletePanel);
    }

    private void RequestTransferOut()
    {
        PlayClick(_selectSound);
        Texture2D? transferOutPanel = Assets.Instance.Texture("sp_02_00_04.tga");
        OpenPrompt(PromptAction.TransferOut, transferOutPanel);
    }

    private void ShowSaveError(string message)
    {
        var dialog = GetNode<AcceptDialog>("SaveError");
        dialog.DialogText = message;
        ModalDialogInput.PopupCentered(dialog);
    }

    private void OpenPrompt(PromptAction action, Texture2D? panel)
    {
        if (panel is null)
        {
            ShowSaveError("The original confirmation artwork is missing.");

            return;
        }
        _promptAction = action;
        if (action == PromptAction.Quit)
        {
            _quitReturnFocus = GetViewport().GuiGetFocusOwner();
        }
        SetMenuActive(false);

        _exitPrompt.Open(panel);
    }

    private void ApplySoundSettings(string group, string key)
    {
        if (group == "additional" && key == "custom_bgm_enabled")
        {
            RefreshMusicSources();
        }

        if (group != "sound")
        {
            return;
        }

        ApplyMusicGain();
        _clickSound.VolumeDb = GameSettings.Instance.ChannelVolumeDb("effects");
    }

    private void CancelExit()
    {
        if (_quitting)
        {
            return;
        }

        PlayClick(_cancelSound);
        _overwriteSave = null;
        DismissPrompt();
    }

    private void DismissPrompt()
    {
        _exitPrompt.Hide();
        SetMenuActive(true);
        if (_promptAction == PromptAction.Quit)
        {
            RestoreQuitFocus();

            return;
        }
        if (_classScreen is { Visible: true } && _settings is null && _clubSetup is not { Visible: true })
        {
            _classScreen.RestoreActionFocus(hideFocus: _mouseNavigation);

            return;
        }
        if (_promptAction == PromptAction.TransferOut && _roster is not null)
        {
            _roster.RestoreActionFocus(hideFocus: _mouseNavigation);
        }
        else
        {
            RestoreFocus();
        }
    }

    private void SetMenuActive(bool active)
    {
        Control? classScreen = _clubSetup is { Visible: true } ? _clubSetup : _classScreen is { Visible: true } ? _classScreen : null;
        Control activeScreen = (Control?)_settings ?? (Control?)_poser ?? (Control?)_creator ?? classScreen ?? (Control?)_roster ?? GetChildren().OfType<Control>().LastOrDefault(IsVisibleEncounter) ?? (Control?)_campus ?? (Control?)_bedroom ?? _menu;
        activeScreen.ProcessMode = active ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
        if (_campus is { HasActiveEncounter: true } campus && activeScreen != campus)
        {
            campus.ProcessMode = active && _settings is null ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
        }

        static bool IsVisibleEncounter(Control screen)
        {
            return screen is (EncounterScreen or CampusConversation) && screen.IsVisibleInTree();
        }
    }

    private void RestoreFocus()
    {
        if (_mouseNavigation)
        {
            _submenuButton = null;
        }
        else if (_submenuButton is not null && IsInstanceValid(_submenuButton))
        {
            _submenuButton.GrabFocus();
            _submenuButton = null;

            return;
        }

        _menu.RestoreFocus(_mouseNavigation);
    }

    private async void ConfirmExit()
    {
        if (_quitting)
        {
            return;
        }

        if (HandleSavePrompt())
        {
            return;
        }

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
            FadeTo(
                ReturnFromBedroom,
                _confirmSound);

            return;
        }

        _quitting = true;
        _exitPrompt.ProcessMode = ProcessModeEnum.Disabled;
        _music.Stop();
        PlayClick(_confirmSound);
        await ToSignal(_clickSound, AudioStreamPlayer.SignalName.Finished);
        GetTree().Quit();
    }

    private bool HandleSavePrompt()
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
                if (_roster?.TransferOut() is { } departing)
                    PlayTransferOutFarewell(departing);

                return true;
            case PromptAction.Quit:
            case PromptAction.Title:
            default:
                return false;
        }
    }

    private void PlayTransferOutFarewell(RosterMember member)
    {
        var assets = Assets.Instance;
        if (CampusLowTalk.PublicVoice(member.Personality, CampusLowTalk.PublicVoiceCue.TransferFarewell, assets.ReadMember) is not { } clip ||
            CharacterVoice.LoadClip(assets, clip) is not { } stream)
            return;

        var settings = GameSettings.Instance;
        var player = new AudioStreamPlayer
        {
            Name = "TransferOutFarewell",
            Stream = stream,
            PitchScale = CharacterVoice.PitchScale(member),
            VolumeDb = settings.ChannelVolumeDb("voice", settings.PersonalityVoiceGain(member.Personality)),
        };
        player.Finished += player.QueueFree;
        AddChild(player);
        player.Play();
    }

    private void PlayClick(AudioStream? stream)
    {
        _clickSound.Stop();
        _clickSound.Stream = stream;
        _clickSound.Play();
    }

    private void FadeTo(
        Action swap,
        AudioStream? cue,
        Color? tint = null,
        double duration = FadeSeconds,
        double? revealDuration = null)
    {
        if (_fade.Visible)
        {
            return;
        }

        PlayClick(cue);
        Color fadeTint = tint ?? Colors.Black;
        var tween = BeginFade(fadeTint, 0);
        tween.TweenProperty(
            _fade,
            "color:a",
            1.0,
            duration);
        Callable swapCallback = Callable.From(
            swap);
        tween.TweenCallback(
            swapCallback);
        double revealSeconds = revealDuration ?? duration;
        Reveal(tween, revealSeconds);
    }

    private Tween BeginFade(Color tint, float alpha)
    {
        _fade.Color = new Color(tint, alpha);
        _fade.Show();

        return CreateTween();
    }

    private void Reveal(Tween tween, double duration)
    {
        tween.TweenProperty(
            _fade,
            "color:a",
            0.0,
            duration);
        Callable hideCallback = Callable.From(CompleteSceneReveal);
        tween.TweenCallback(
            hideCallback);
    }

    private void CompleteSceneReveal()
    {
        _fade.Hide();
        if (_campusAwaitingReveal is not { } campus)
            return;

        _campusAwaitingReveal = null;
        campus.ProcessMode = ProcessModeEnum.Inherit;
        campus.ResumeRestoredPresentation();
    }

    public override void _Input(InputEvent input)
    {
        if (_campusAwaitingReveal is not null)
        {
            GetViewport().SetInputAsHandled();

            return;
        }

        if (input is InputEventKey { Pressed: true } pressed && GameSession.Instance.Modules is { } modules && modules.HasListeners(AauEventId.KeyPressed))
            modules.ReceiveKey(pressed.Keycode == Key.None ? pressed.PhysicalKeycode : pressed.Keycode, _campus?.ModuleKeyTarget);

        if (input is InputEventMouse mouse)
        {
            _mouseNavigation = true;
            _menu.ReleasePointerFocus(mouse);
        }
        else if (input is InputEventKey or InputEventJoypadButton or InputEventJoypadMotion)
        {
            _mouseNavigation = false;
        }

        if (HandleAutoPlayerShortcut(input) || _fade.Visible || HandleQuicksave(input) || HandleGlobalShortcut(input) || (input.IsActionPressed("menu_back") && _roster?.HandlesCameraButton(input) != true && BackWithMouse()))
        {
            GetViewport().SetInputAsHandled();
        }
    }

    private bool BackWithMouse()
    {
        if (_exitPrompt.Visible)
        {
            if (!_quitting)
            {
                DismissPrompt();
            }
        }
        else if (_clubSetup is { Visible: true })
        {
            _clubSetup.Back();
        }
        else if (_classScreen is not null)
        {
            _classScreen.Back();
        }
        else if (_settings is not null)
        {
            _settings.CloseSettings();
        }
        else if (_roster is not null)
        {
            _roster.Back();
        }
        else
        {
            return false;
        }

        return true;
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (_exitPrompt.TryCancel(input) || _menu.TryFocusNavigation(input))
            GetViewport().SetInputAsHandled();
    }

    private void ShowMissingAssets()
    {
        GetNode<Label>("MissingAssets").Show();
    }

    private static string ErrorDescription(Error error)
    {
        return error switch
        {
            Error.FileCorrupt => "File corrupt",
            Error.InvalidData => "Invalid data",
            _ => error.ToString(),
        };
    }
}
