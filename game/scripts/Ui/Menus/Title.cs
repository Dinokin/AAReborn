using Godot;
using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Characters;
using AAReborn.Formats.Original.ClassSaves;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Events;
using AAReborn.Settings;
using AAReborn.Storage.Saves;
using AAReborn.Ui.Campus;
using AAReborn.Ui.Campus.Dialogue;
using AAReborn.Ui.Encounter;

namespace AAReborn.Ui.Menus;

public partial class Title : Control
{
    private enum TitleChoice
    {
        NewGame = 0,
        LoadGame = 1,
        Config = 2,
        Quit = 3,
    }

    private enum PromptAction
    {
        Quit = 0,
        Title = 1,
        OverwriteSave = 2,
        DeleteSave = 3,
        TransferOut = 4,
    }

    private const string TitleMusic = "Bgm11.ogg";
    private const string SundayBedroomMusic = "Bgm13.ogg";
    private const string WeekdayBedroomMusic = "Bgm11.ogg";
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
    private static readonly string[] MenuActions = ["New Game", "Load Game", "Config", "Quit"];

    private Control _menu = null!;
    private Control _exitPrompt = null!;
    private AudioStreamPlayer _music = null!;
    private AudioStreamPlayer _clickSound = null!;
    private ColorRect _fade = null!;

    private TextureButton? _returnFocus;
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
    private RosterScreen? _roster;
    private Control? _rosterOrigin;
    private PromptAction _promptAction = PromptAction.Quit;
    private bool _quitting;
    private bool _subscribed;
    private bool _mouseNavigation;

    public override void _Ready()
    {
        _menu = GetNode<Control>("Menu");
        _exitPrompt = GetNode<Control>("ExitPrompt");
        _music = GetNode<AudioStreamPlayer>("Music");
        _clickSound = GetNode<AudioStreamPlayer>("ClickSound");
        var transitionLayer = GetNode<CanvasLayer>("TransitionLayer");
        _fade = transitionLayer.GetNode<ColorRect>("Fade");
        transitionLayer.AddChild(_notifications);
        transitionLayer.MoveChild(_notifications, _fade.GetIndex());

        var background = Texture("sp_14_00_00.bmp");
        _quitPanel = Texture("sp_02_00_00.tga");
        var yesArt = Texture("sp_02_01_00.tga");
        var noArt = Texture("sp_02_01_01.tga");
        if (background is null || _quitPanel is null || yesArt is null || noArt is null)
        {
            ShowMissingAssets();

            return;
        }

        for (var choiceIndex = 0; choiceIndex < MenuActions.Length; choiceIndex++)
        {
            var button = _menu.GetChild<TextureButton>(choiceIndex);
            string normalArt = $"sp_14_01_{choiceIndex:00}.tga";
            var normal = Texture(normalArt);
            string hoverArt = $"sp_14_02_{choiceIndex:00}.tga";
            var hover = Texture(hoverArt);
            if (normal is null || hover is null)
            {
                ShowMissingAssets();

                return;
            }
            button.TextureNormal = normal;
            button.TextureHover = hover;
            button.TextureFocused = hover;
            button.TextureDisabled = normal;
            button.AccessibilityName = MenuActions[choiceIndex];
            var choice = (TitleChoice)choiceIndex;
            button.Pressed += () => Choose(choice, button);
        }

        if (!LoadMenuFeedback())
        {
            ShowMissingAssets();

            return;
        }

        GetNode<TextureRect>("Background").Texture = background;
        GetNode<TextureRect>("ExitPrompt/PanelArt").Texture = _quitPanel;
        var yes = GetNode<TextureButton>("ExitPrompt/Yes");
        var no = GetNode<TextureButton>("ExitPrompt/No");
        yes.TextureHover = yes.TextureFocused = yesArt;
        no.TextureHover = no.TextureFocused = noArt;
        yes.Pressed += ConfirmExit;
        no.Pressed += CancelExit;

        AddCreatorLauncher();
        _menu.Show();
        GameSession.Instance.CatalogChanged += RefreshTitleLoad;
        GameSession.Instance.AauNotification += _notifications.ShowNotice;
        GameSettings.Instance.ValueChanged += ApplySoundSettings;
        _subscribed = true;
        RefreshTitleLoad();
        ApplySoundSettings("sound", "");

        PlayMusic(TitleMusic);
        global::Godot.Tween introTween = BeginFade(Colors.White, 1);
        Reveal(introTween, FadeSeconds);
    }

    public override void _ExitTree()
    {
        if (_subscribed)
        {
            GameSession.Instance.CatalogChanged -= RefreshTitleLoad;
            GameSession.Instance.AauNotification -= _notifications.ShowNotice;
            GameSettings.Instance.ValueChanged -= ApplySoundSettings;
        }
        if (_cursor is not null)
        {
            Input.SetCustomMouseCursor(null);
        }
    }

    private bool LoadMenuFeedback()
    {
        _selectSound = Sound(MenuSound.Select);
        _confirmSound = Sound(MenuSound.Confirm);
        _cancelSound = Sound(MenuSound.Cancel);
        _listSound = Sound(MenuSound.List);
        _cursor = Texture("sp_08_00_02.tga");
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
        global::AAReborn.AssetLoading.Assets assets = Assets.Instance;
        int slot = (int)cue;
        string cueFileName = $"dse_00_{slot:00}.wav";

        return assets.Sound(cueFileName);
    }

    private static Texture2D? Texture(string file)
    {
        return Assets.Instance.Texture(file);
    }

    private static T Instantiate<T>(string path) where T : Node
    {
        return GD.Load<PackedScene>(path).Instantiate<T>();
    }

    private void Choose(TitleChoice choice, TextureButton button)
    {
        if (choice == TitleChoice.LoadGame)
        {
            RefreshTitleLoad();
            if (button.Disabled)
            {
                return;
            }
        }

        _returnFocus = button;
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
            default:
                FadeTo(
                    () =>
                    {
                        bool startNewClass = choice == TitleChoice.NewGame;
                        OpenClassScreen(startNewClass);
                    },
                    _confirmSound);
                break;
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
        if (GameSession.Instance is { } session)
            session.Modules?.BeforeLuaRoster(_campus is not null, session.IsMorning);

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
            global::System.Action closeWardrobe = close;
            global::Godot.AudioStream? wardrobeCue = applied ? _confirmSound : _cancelSound;
            FadeTo(
                closeWardrobe,
                wardrobeCue);
        };
        _roster.WardrobePresetCue += cue =>
        {
            global::Godot.AudioStream? presetCue = Sound(cue);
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
            origin.GrabFocus();
        }
        else
        {
            _campus?.RestoreRosterFocus();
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

        global::AAReborn.Ui.Menus.NewGameScreen newGameScreen = screen;
        global::System.Collections.Generic.IReadOnlyList<global::AAReborn.Gameplay.Class.Club> clubDetails = _clubSetup.ClubDetails();
        var draft = newGameScreen.CreateClass(clubDetails);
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
        string bedroomMusic = GameSession.Instance.Weekday == DayOfWeek.Sunday ? SundayBedroomMusic : WeekdayBedroomMusic;
        PlayMusic(bedroomMusic);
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
        _departingCampus?.QueueFree();
        _departingCampus = null;
        _campus?.FinalizePendingEncounters();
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
                SaveClass(SaveTrigger.BedroomButton);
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

        var panel = action == MenuAction.Title ? Texture("sp_02_00_01.tga") : _quitPanel;
        if (panel is not null)
        {
            var prompt = action == MenuAction.Title ? PromptAction.Title : PromptAction.Quit;
            OpenPrompt(prompt, panel);
        }
    }

    private void RequestDelete()
    {
        PlayClick(_listSound);
        global::Godot.Texture2D? deletePanel = Texture("sp_02_00_03.tga");
        OpenPrompt(PromptAction.DeleteSave, deletePanel);
    }

    private void RequestTransferOut()
    {
        PlayClick(_selectSound);
        global::Godot.Texture2D? transferOutPanel = Texture("sp_02_00_04.tga");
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

        GetNode<TextureRect>("ExitPrompt/PanelArt").Texture = panel;
        MoveChild(_exitPrompt, -1);
        _exitPrompt.Show();
        GetNode<TextureButton>("ExitPrompt/No").GrabFocus();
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

        ApplyMusicGain(_musicGain);
        _clickSound.VolumeDb = GameSettings.Instance.ChannelVolumeDb("effects");
    }

    private void CancelExit()
    {
        if (_quitting)
        {
            return;
        }

        PlayClick(_cancelSound);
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
            _classScreen.RestoreActionFocus();

            return;
        }
        if (_promptAction == PromptAction.TransferOut && _roster is not null)
        {
            _roster.RestoreActionFocus();
        }
        else
        {
            RestoreFocus();
        }
    }

    private void SetMenuActive(bool active)
    {
        var encounter = GetChildren().OfType<Control>().LastOrDefault(
            screen => screen.IsVisibleInTree() && screen is EncounterScreen or CampusConversation);
        Control? classScreen = _clubSetup is { Visible: true } ? _clubSetup : _classScreen is { Visible: true } ? _classScreen : null;
        Control activeScreen = (Control?)_settings ?? (Control?)_creator ?? classScreen ?? (Control?)_roster ?? encounter ?? (Control?)_campus ?? (Control?)_bedroom ?? _menu;
        activeScreen.ProcessMode = active ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
        if (_campus is { HasActiveEncounter: true } campus && activeScreen != campus)
        {
            campus.ProcessMode = active && _settings is null ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
        }
    }

    private void RestoreFocus()
    {
        if (_mouseNavigation)
        {
            _submenuButton = null;
            _returnFocus = null;

            return;
        }

        if (_submenuButton is not null && IsInstanceValid(_submenuButton))
        {
            _submenuButton.GrabFocus();
            _submenuButton = null;

            return;
        }
        if (_returnFocus is not null && IsInstanceValid(_returnFocus))
        {
            var focusButton = _returnFocus.Disabled ? GetNode<TextureButton>("Menu/NewGame") : _returnFocus;
            focusButton.GrabFocus();
            _returnFocus = null;
        }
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
                DismissPrompt();
                SaveClass(_overwriteSaveTrigger, confirmed: true);

                return true;
            case PromptAction.DeleteSave:
                DismissPrompt();
                PlayClick(_confirmSound);
                (_classScreen as LoadGameScreen)?.EraseSelected();

                return true;
            case PromptAction.TransferOut:
                DismissPrompt();
                _roster?.TransferOut();

                return true;
            case PromptAction.Quit:
            case PromptAction.Title:
            default:
                return false;
        }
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
        global::Godot.Color fadeTint = tint ?? Colors.Black;
        var tween = BeginFade(fadeTint, 0);
        tween.TweenProperty(
            _fade,
            "color:a",
            1.0,
            duration);
        global::Godot.Tween swapTween = tween;
        global::Godot.Callable swapCallback = Callable.From(
            swap);
        swapTween.TweenCallback(
            swapCallback);
        global::Godot.Tween revealTween = tween;
        double revealSeconds = revealDuration ?? duration;
        Reveal(revealTween, revealSeconds);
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
        global::Godot.Tween hideTween = tween;
        global::Godot.Callable hideCallback = Callable.From(
            _fade.Hide);
        hideTween.TweenCallback(
            hideCallback);
    }

    public override void _Input(InputEvent input)
    {
        if (input is InputEventKey key && GameSession.Instance.Modules is { } modules)
        {
            // Godot text controls and the integrated Creator take the place of separate native keyboard targets.
            bool gameWindow = _creator is null && GetWindow().HasFocus() && GetViewport().GuiGetFocusOwner() is not (LineEdit or TextEdit);
            modules.DispatchKey(key, gameWindow);
        }

        if (input is InputEventMouse)
        {
            _mouseNavigation = true;

            // A focus exit cancels Godot's pending button press.
            if (input is InputEventMouseMotion motion && !motion.ButtonMask.HasFlag(MouseButtonMask.Left) && GetViewport().GuiGetFocusOwner() is TextureButton button && _menu.IsAncestorOf(button))
                button.ReleaseFocus();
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

    private void RefreshTitleLoad()
    {
        GetNode<TextureButton>("Menu/LoadGame").Disabled = !GameSession.Instance.HasSaves();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusIn && IsNodeReady() && _menu.Visible)
        {
            RefreshTitleLoad();
        }
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (_exitPrompt.Visible && input.IsActionPressed("ui_cancel"))
        {
            CancelExit();
            GetViewport().SetInputAsHandled();
        }
        else if (_menu.Visible && _menu.ProcessMode == ProcessModeEnum.Inherit &&
            GetViewport().GuiGetFocusOwner() is null &&
            (input.IsActionPressed("ui_focus_next") || input.IsActionPressed("ui_left") ||
             input.IsActionPressed("ui_right")))
        {
            GetNode<TextureButton>("Menu/NewGame").GrabFocus();
            GetViewport().SetInputAsHandled();
        }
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
