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
using AAReborn.Storage.Cache;
using AAReborn.Storage.Hardlinker;
using AAReborn.Storage.Saves;
using AAReborn.Ui;
using AAReborn.Ui.Campus;
using AAReborn.Ui.Campus.Dialogue;
using AAReborn.Ui.Encounter;
using AAReborn.Ui.Menus;
using Godot;

namespace AAReborn.Scenes;

public partial class GameRoot : Control
{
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
    private BedroomScreen? _bedroom;
    private Task _cacheCleanup = Task.CompletedTask;
    private CampusScreen? _campus;
    private CampusScreen? _campusAwaitingReveal;
    private AudioStream? _cancelSound;
    private ClassSetupScreen? _classScreen;
    private AudioStreamPlayer _clickSound = null!;
    private ClubSetupScreen? _clubSetup;
    private AudioStream? _confirmSound;

    private Texture2D? _cursor;
    private CampusScreen? _departingCampus;
    private CardDownloadScreen? _download;
    private TitlePrompt _exitPrompt = null!;
    private ColorRect _fade = null!;
    private GameplayMenu? _gameplayMenu;
    private HardlinkerScreen? _hardlinker;
    private AudioStream? _listSound;
    private TitleMenu _menu = null!;
    private bool _mouseNavigation;
    private AudioStreamPlayer _music = null!;
    private PromptAction _promptAction = PromptAction.Quit;
    private bool _quitOnBack;
    private bool _quitting;
    private Tween? _reveal;
    private RosterScreen? _roster;
    private Control? _rosterOrigin;
    private AudioStream? _selectSound;
    private SettingsScreen? _settings;
    private Control? _settingsOrigin;
    private Control? _submenuButton;
    private bool _subscribed;
    private TextureRect _titleArt = null!;

    public override void _Ready()
    {
        _menu = GetNode<TitleMenu>("Menu");
        // Keep the authored UI coordinates independent of the configured window resolution.
        GetWindow().ContentScaleSize = (Vector2I)_menu.Size;
        _exitPrompt = GetNode<TitlePrompt>("ExitPrompt");
        _music = GetNode<AudioStreamPlayer>("Music");
        _clickSound = GetNode<AudioStreamPlayer>("ClickSound");
        CanvasLayer transitionLayer = GetNode<CanvasLayer>("TransitionLayer");
        _fade = transitionLayer.GetNode<ColorRect>("Fade");
        transitionLayer.AddChild(_notifications);
        transitionLayer.MoveChild(_notifications, _fade.GetIndex());

        if (!LoadMenuFeedback())
        {
            ShowMissingAssets();

            return;
        }

        _titleArt = GetNode<TextureRect>("Background");

        _titleArt.Material = new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://game/shaders/ui/artwork_edges.gdshader")
        };

        Resized += FitTitleArt;
        GetWindow().ContentScaleAspect = Window.ContentScaleAspectEnum.Expand;
        FitTitleArt();
        _exitPrompt.Confirmed += ConfirmExit;
        _exitPrompt.Cancelled += CancelExit;

        _menu.Chosen += Choose;
        _menu.PageChanged += PlayPageSound;
        _menu.Show();
        _menu.PlayEntrance();
        GameSession.Instance.CatalogChanged += _menu.RefreshLoadAvailability;
        GameSession.Instance.ModuleNotice += _notifications.ShowNotice;
        GameSession.Instance.ModuleEncounterRequested += OpenModuleEncounter;
        GameSettings.Instance.ValueChanged += ApplySoundSettings;
        _subscribed = true;
        ApplySoundSettings("sound", "");

        PlayMusic(TitleMusic);
        Tween introTween = BeginFade(Colors.White, 1);
        Reveal(introTween, FadeSeconds);

        if (OS.HasFeature("android") && AndroidHardlinker.Execute().Active)
            OpenHardlinker();
    }

    public override void _ExitTree()
    {
        _screenshotWrite?.GetAwaiter().GetResult();

        if (_subscribed)
        {
            GameSession.Instance.CatalogChanged -= _menu.RefreshLoadAvailability;
            GameSession.Instance.ModuleNotice -= _notifications.ShowNotice;
            GameSession.Instance.ModuleEncounterRequested -= OpenModuleEncounter;
            GameSettings.Instance.ValueChanged -= ApplySoundSettings;
        }

        if (_bedroom is not null)
            RestoreSystemBack();

        if (_cursor is not null)
            Input.SetCustomMouseCursor(null);
    }

    private void FitTitleArt()
    {
        Vector2 image = _titleArt.Texture.GetSize();
        // The logo and face occupy the span between 9.5% and 78% of the artwork.
        const float leftCropLimit = .095f;
        const float focalWidth = .685f;
        float width = Math.Clamp(Size.Y * image.Aspect(), Size.X, Size.X / focalWidth);
        float height = width / image.Aspect();
        float left = Math.Max((Size.X - width) / 2, -width * leftCropLimit);
        float top = Math.Max(0, (Size.Y - height) / 2);
        var material = (ShaderMaterial)_titleArt.Material;
        material.SetShaderParameter("canvas", Size);
        material.SetShaderParameter("image_rect", new Vector4(left, top, width, height));
    }

    private bool LoadMenuFeedback()
    {
        _selectSound = Sound(MenuSound.Select);
        _confirmSound = Sound(MenuSound.Confirm);
        _cancelSound = Sound(MenuSound.Cancel);
        _listSound = Sound(MenuSound.List);
        _cursor = Assets.Instance.Texture("sp_08_00_02.tga");

        if (_selectSound is null || _confirmSound is null || _cancelSound is null || _listSound is null || _cursor is null)
            return false;

        Input.SetCustomMouseCursor(_cursor, Input.CursorShape.Arrow, Vector2.Zero);

        return true;
    }

    private static AudioStream? Sound(MenuSound cue)
    {
        Assets assets = Assets.Instance;
        var slot = (int)cue;
        var cueFileName = $"dse_00_{slot:00}.wav";

        return assets.Sound(cueFileName);
    }

    private static T Instantiate<T>(string path) where T : Node => GD.Load<PackedScene>(path).Instantiate<T>();

    private void PlayPageSound(bool back)
    {
        PlayClick(back ? _cancelSound : _confirmSound);
    }

    private void Choose(TitleChoice choice)
    {
        switch (choice)
        {
            case TitleChoice.Quit:
                OpenPrompt(PromptAction.Quit);

                break;
            case TitleChoice.Config:
                BeginSettings(_confirmSound);

                break;
            case TitleChoice.NewGame:
            case TitleChoice.LoadGame:
                FadeTo(() => OpenClassScreen(choice == TitleChoice.NewGame), _confirmSound);

                break;
            case TitleChoice.Creator:
                FadeTo(OpenCreator, _confirmSound);

                break;
            case TitleChoice.Hardlinker:
                FadeTo(OpenHardlinker, _confirmSound);

                break;
            case TitleChoice.Download:
                FadeTo(OpenDownload, _confirmSound);

                break;
            case TitleChoice.Poser:
                FadeTo(OpenPoser, _confirmSound);

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(choice), choice, null);
        }
    }

    private void OpenHardlinker()
    {
        SetMenuActive(false);
        _menu.Hide();
        _hardlinker = new HardlinkerScreen();
        _hardlinker.Closed += CloseHardlinker;
        AddChild(_hardlinker);
    }

    private void CloseHardlinker()
    {
        _hardlinker!.Hide();
        _hardlinker.QueueFree();
        _hardlinker = null;
        _menu.Show();
        SetMenuActive(true);
        RestoreFocus();
        PlayClick(_cancelSound);
    }

    private void OpenDownload()
    {
        SetMenuActive(false);
        _download = Instantiate<CardDownloadScreen>("res://game/scenes/CardDownloadScreen.tscn");
        _download.Closed += CloseDownload;
        _download.Cue += PlayDownloadCue;
        _download.NoticeRequested += _notifications.ShowNotice;
        AddChild(_download);
    }

    private void PlayDownloadCue(MenuSound cue)
    {
        PlayClick(cue switch
        {
            MenuSound.List => _listSound,
            MenuSound.Select => _selectSound,
            MenuSound.Confirm => _confirmSound,
            MenuSound.Cancel => _cancelSound,
            _ => throw new ArgumentOutOfRangeException(nameof(cue))
        });
    }

    private void CloseDownload()
    {
        _download!.Hide();
        _download.QueueFree();
        _download = null;
        SetMenuActive(true);
        RestoreFocus();
        PlayClick(_cancelSound);
    }

    private void BeginSettings(AudioStream? cue)
    {
        if (_fade.Visible)
            return;

        SetMenuActive(false);
        FadeTo(OpenSettings, cue, Colors.Black, ConfigFadeSeconds);
    }

    private void OpenSettings()
    {
        _settingsOrigin = _submenuButton;
        _submenuButton = null;
        _settings = Instantiate<SettingsScreen>(SettingsScene);
        _settings.CacheCleanup = _cacheCleanup;
        _settings.ClearCachesRequested += ClearCaches;
        _settings.Closed += ReturnFromSettings;

        _settings.AppearanceChanged += _menu.RefreshAppearance;
        AddChild(_settings);
    }

    private void ClearCaches()
    {
        _cacheCleanup = ClearCachesAsync();
        _settings!.CacheCleanup = _cacheCleanup;
    }

    private async Task ClearCachesAsync()
    {
        DiskCacheCleanup cleanup = await DiskCache.ClearAsync();

        if (!IsInstanceValid(this) || !IsInsideTree())
            return;

        UiStrings strings = Assets.Instance.Strings;
        string notice = cleanup.Complete ? strings.Get("settings.caches_cleared", "Caches cleared. Freed {size}.") : strings.Get("settings.caches_partly_cleared", "Some cache files could not be removed. Freed {size}.");
        _notifications.ShowNotice(notice.Replace("{size}", SettingsScreen.CacheSize(cleanup.FreedBytes)), !cleanup.Complete);
    }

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

    private void OpenRoster()
    {
        OpenRoster(false);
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
            FadeTo(close, wardrobeCue);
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
        Control? origin = _rosterOrigin;
        DiscardRoster();
        _bedroom?.RefreshRoom();
        SetMenuActive(true);

        if (origin is not null && IsInstanceValid(origin))
            origin.GrabFocus(_mouseNavigation);
        else
            _campus?.RestoreRosterFocus(_mouseNavigation);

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
        _classScreen.GetNode<Button>("Done").GrabFocus();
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

        FadeTo(() => LoadBedroom(saveRecord), _confirmSound, Colors.White);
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
        if (_bedroom is null)
        {
            _titleArt.Hide();
            _menu.Hide();
            _quitOnBack = GetTree().QuitOnGoBack;
            GetTree().QuitOnGoBack = false;
            GetWindow().GoBackRequested += GameplayBack;
        }

        _bedroom = Instantiate<BedroomScreen>(BedroomScene);
        _bedroom.ActionRequested += OnSubmenuAction;
        _bedroom.Closed += () => FadeTo(ReturnFromBedroom, _cancelSound);
        AddChild(_bedroom);
        _bedroom.MenuButton.Pressed += OpenGameplayMenu;
        PlayBedroomMusic();
    }

    private void PlayBedroomMusic()
    {
        PlayMusic(GameSession.Instance.Weekday == DayOfWeek.Sunday ? SundayBedroomMusic : TitleMusic);
    }

    private void DepartForCampus()
    {
        GameSession saves = GameSession.Instance;

        if (!saves.CanLeaveBedroom || _fade.Visible)
            return;

        ClassData? details = saves.ActiveDetails();

        if (_bedroom is null || details is null || !details.Roster.TryGetValue(details.PlayerSeat, out RosterMember? player))
            return;

        // The native departure button starts the campus music fade before the room transition (0x447050).
        RequestMusic(CampusMusicRules.DefaultTrack, CampusDepartureMusicFadeMilliseconds);
        PlayClick(_confirmSound);
        Tween tween = BeginFade(Colors.Black, 0);
        PrepareCampus(details, player, null);
        tween.TweenProperty(_fade, "color:a", 1.0, CampusEvents.PreparationSeconds);
        tween.TweenCallback(Callable.From(RevealDeparture));
    }

    private void PrepareCampus(ClassData details, RosterMember player, ClassSaveResume? resume)
    {
        _departingCampus = CreateCampus(details, player, resume);
        _departingCampus.PrepareDeparture(resume is not null);
        AddChild(_departingCampus);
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

        if (campus.RestoredSnapshot)
            campus.ProcessMode = ProcessModeEnum.Disabled;

        FinishOpeningCampus(campus.Resuming);
        Reveal(CreateTween(), CampusEvents.RevealSeconds);
    }

    private void OpenCampus(ClassSaveResume resume)
    {
        ClassData? details = GameSession.Instance.ActiveDetails();

        if (_bedroom is null || details is null || !details.Roster.TryGetValue(details.PlayerSeat, out RosterMember? player))
        {
            PlayBedroomMusic();

            return;
        }

        if (GameSettings.Instance.HighPolyCampus)
        {
            PrepareCampus(details, player, resume);

            return;
        }

        _campus = CreateCampus(details, player, resume);

        if (resume.Snapshot is not null && _fade.Visible)
            _campus.ProcessMode = ProcessModeEnum.Disabled;

        AddChild(_campus);
        FinishOpeningCampus(true);
    }

    private CampusScreen CreateCampus(ClassData details, RosterMember player, ClassSaveResume? resume = null)
    {
        CampusScreen campus = Instantiate<CampusScreen>(CampusScene);
        int? pregnancyExpulsion = resume is null ? GameSession.Instance.Social.PregnancyExpulsionSubject() : null;
        campus.Configure(details, player, pregnancyExpulsion, resume);
        campus.HomeRequested += ReturnFromCampusTransition;
        campus.PeriodStarted += SaveOnPeriodChange;
        campus.NoticeRequested += _notifications.ShowNotice;

        campus.CueRequested += cue =>
        {
            AudioStream? sound = cue switch
            {
                CampusCue.Open => _listSound,
                CampusCue.Confirm => _confirmSound,
                CampusCue.Back => _cancelSound,
                _ => _cancelSound
            };

            PlayClick(sound);
        };

        campus.RosterRequested += () => FadeTo(OpenRoster, _listSound, Colors.Black, ConfigFadeSeconds);
        campus.StatueRequested += () => FadeTo(() => OpenRoster(true), _listSound, Colors.Black, ConfigFadeSeconds);
        campus.EncountersRequested += OpenEncounter;
        campus.EncounterInterruptionResolved += ContinueCampusEncounterInterruption;
        campus.EncounterTerminalFinished += FinishEncounterTerminal;
        campus.ReadMusicPlayback = MusicPlayback;
        campus.MusicRequested += RequestCampusMusic;

        return campus;
    }

    private void FinishOpeningCampus(bool resuming)
    {
        CampusScreen campus = _campus!;

        if (!campus.RoomAvailable || !GameSession.Instance.TryLeaveBedroom(campus.HasPregnancyExpulsion || resuming))
        {
            DiscardCampus();
            PlayBedroomMusic();
            ShowSaveError("The original campus data could not be loaded.");

            return;
        }

        _submenuButton = null;
        campus.MenuButton.Pressed += OpenGameplayMenu;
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
            RequestMusic(CampusMusicRules.DefaultTrack, 0);

        campus.RefreshMusic();

        if (!campus.HasPregnancyExpulsion && !resuming)
            SaveOnPeriodChange(CampusPeriod.BeforeClass);
    }

    private void ReturnFromCampusTransition()
    {
        // Campus has already reached full black; reveal the bedroom directly.
        Tween tween = BeginFade(Colors.Black, 1);

        if (_campus?.ContinuePeriodBell(this) == true)
            tween.SetIgnoreTimeScale();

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
            return;

        FadeTo(() =>
        {
            if (!GameSession.Instance.TrySleep())
                return;

            _submenuButton = null;
            _bedroom?.RefreshRoom();
            PlayBedroomMusic();
        }, _confirmSound, duration: SleepFadeSeconds, revealDuration: SleepRevealSeconds);
    }

    private void ReturnFromBedroom()
    {
        _exitPrompt.Hide();
        DiscardRoster();
        DiscardCampus();
        _bedroom?.Hide();
        _bedroom?.QueueFree();
        _bedroom = null;
        RestoreSystemBack();
        GameSession.Instance.EndClass();
        _submenuButton = null;
        _menu.ProcessMode = ProcessModeEnum.Inherit;
        _titleArt.Show();
        _menu.Show();
        RestoreFocus();
        PlayMusic(TitleMusic);
    }

    private void ReturnFromSettings(bool confirmed)
    {
        if (confirmed)
        {
            FadeTo(CloseSettingsToTitle, _confirmSound);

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
        _bedroom?.RefreshAppearance();
        _gameplayMenu?.RefreshAppearance();

        if (_bedroom is not null)
            GameplayMenu.StyleButton(_bedroom.MenuButton);

        if (_campus is not null)
            GameplayMenu.StyleButton(_campus.MenuButton);

        _roster?.RefreshRoomAppearance();
        _submenuButton = _settingsOrigin;
        _settingsOrigin = null;
        SetMenuActive(true);
        RestoreFocus();
    }

    private void CloseSettingsToTitle()
    {
        CloseSettings();

        if (_bedroom is not null)
            ReturnFromBedroom();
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

    private void OpenGameplayMenu()
    {
        Button origin = _campus?.MenuButton ?? _bedroom!.MenuButton;

        if (!origin.CanProcess() || !origin.IsVisibleInTree() || origin.Disabled || _fade.Visible)
            return;

        if (_gameplayMenu is null)
        {
            _gameplayMenu = new GameplayMenu
            {
                Name = "GameplayMenu"
            };

            _gameplayMenu.Selected += SelectGameplayAction;
            _gameplayMenu.Dismissed += DismissGameplayMenu;
            AddChild(_gameplayMenu);
        }
        else
        {
            MoveChild(_gameplayMenu, -1);
        }

        bool canQuicksave = CanQuicksave();
        SetMenuActive(false);
        _gameplayMenu.Open(origin, canQuicksave, _mouseNavigation);
        PlayClick(_listSound);
    }

    private void DismissGameplayMenu()
    {
        CloseGameplayMenu();
        PlayClick(_cancelSound);
    }

    private Button CloseGameplayMenu()
    {
        _gameplayMenu!.Hide();
        SetMenuActive(true);
        Button origin = _campus?.MenuButton ?? _bedroom!.MenuButton;
        origin.GrabFocus(_mouseNavigation);

        return origin;
    }

    private void SelectGameplayAction(MenuAction action)
    {
        OnSubmenuAction(action, CloseGameplayMenu());
    }

    private void OnSubmenuAction(MenuAction action, Control button)
    {
        if (action == MenuAction.Clothes && _roster is { } roster)
        {
            FadeTo(roster.OpenWardrobe, _confirmSound);

            return;
        }

        _submenuButton = button;
        bool fromBedroom = _bedroom?.IsAncestorOf(button) == true;

        switch (action)
        {
            case MenuAction.Load:
                LoadFromSubmenu(fromBedroom);

                break;
            case MenuAction.Save:
                if (!fromBedroom)
                    PlayClick(_confirmSound);

                RequestQuicksave(fromBedroom ? SaveTrigger.BedroomButton : SaveTrigger.Quicksave);

                break;
            case MenuAction.Sleep:
                Sleep();

                break;
            case MenuAction.Depart:
                DepartForCampus();

                break;
            case MenuAction.Roster:
                FadeTo(OpenRoster, _confirmSound, Colors.Black, ConfigFadeSeconds);

                break;
            case MenuAction.Config:
                BeginSettings(_selectSound);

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
            PlayClick(_selectSound);

        OpenClassScreen(false);
    }

    private void OpenSubmenuPrompt(MenuAction action, bool fromBedroom)
    {
        if (!fromBedroom)
            PlayClick(_selectSound);

        if (action != MenuAction.Title)
        {
            OpenPrompt(PromptAction.Quit);

            return;
        }

        OpenPrompt(PromptAction.Title);
    }

    private void RequestDelete()
    {
        PlayClick(_listSound);
        OpenPrompt(PromptAction.DeleteSave);
    }

    private void RequestTransferOut(string name)
    {
        PlayClick(_selectSound);
        OpenPrompt(PromptAction.TransferOut, name);
    }

    private void ShowSaveError(string message)
    {
        AcceptDialog dialog = GetNode<AcceptDialog>("SaveError");
        dialog.DialogText = message;
        ModalDialogInput.PopupCentered(dialog);
    }

    private void OpenPrompt(PromptAction action, string memberName = "")
    {
        _promptAction = action;

        if (action == PromptAction.Quit)
            _quitReturnFocus = GetViewport().GuiGetFocusOwner();

        UiStrings strings = Assets.Instance.Strings;

        string question = action switch
        {
            PromptAction.Quit => strings.Get("quit.question", "Exit game?"),
            PromptAction.Title => strings.Get("bedroom.title_question", "Return to title?"),
            PromptAction.OverwriteSave => strings.Get("bedroom.overwrite_question", "Overwrite this save?"),
            PromptAction.DeleteSave => strings.Get("load.delete_question", "Delete this save?"),
            PromptAction.TransferOut => strings.Get("roster.transferOutQuestion", "Transfer out {name}?").Replace("{name}", memberName),
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };

        _exitPrompt.Open(_mouseNavigation, question, action == PromptAction.TransferOut);
        SetMenuActive(false);
    }

    private void ApplySoundSettings(string group, string key)
    {
        if (group == "additional" && key == "custom_bgm_enabled")
            RefreshMusicSources();

        if (group != "sound")
            return;

        ApplyMusicGain();
        _clickSound.VolumeDb = GameSettings.Instance.ChannelVolumeDb("effects");
    }

    private void CancelExit()
    {
        if (_quitting)
            return;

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
            _classScreen.RestoreActionFocus(_mouseNavigation);

            return;
        }

        if (_promptAction == PromptAction.TransferOut && _roster is not null)
            _roster.RestoreActionFocus(_mouseNavigation);
        else
            RestoreFocus();
    }

    private void SetMenuActive(bool active)
    {
        Control? classScreen = _clubSetup is { Visible: true } ? _clubSetup : _classScreen is { Visible: true } ? _classScreen : null;
        Control activeScreen = (Control?)_settings ?? (Control?)_hardlinker ?? (Control?)_download ?? (Control?)_poser ?? (Control?)_creator ?? classScreen ?? (Control?)_roster ?? GetChildren().OfType<Control>().LastOrDefault(IsVisibleEncounter) ?? (Control?)_campus ?? (Control?)_bedroom ?? _menu;
        activeScreen.ProcessMode = active ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;

        if (_campus is { HasActiveEncounter: true } campus && activeScreen != campus)
            campus.ProcessMode = active && _settings is null ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;

        static bool IsVisibleEncounter(Control screen) => screen is EncounterScreen or CampusConversation && screen.IsVisibleInTree();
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
            return;

        if (HandleSavePrompt())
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
        _exitPrompt.ProcessMode = ProcessModeEnum.Disabled;
        GetViewport().GuiDisableInput = true;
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
        Assets assets = Assets.Instance;

        if (CampusLowTalk.PublicVoice(member.Personality, CampusLowTalk.PublicVoiceCue.TransferFarewell, assets.ReadMember) is not { } clip || CharacterVoice.LoadClip(assets, clip) is not { } stream)
            return;

        GameSettings settings = GameSettings.Instance;

        var player = new AudioStreamPlayer
        {
            Name = "TransferOutFarewell",
            Stream = stream,
            PitchScale = CharacterVoice.PitchScale(member),
            VolumeDb = settings.ChannelVolumeDb("voice", settings.PersonalityVoiceGain(member.Personality))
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

    private void FadeTo(Action swap, AudioStream? cue, Color? tint = null, double duration = FadeSeconds, double? revealDuration = null)
    {
        if (_fade.Visible)
            return;

        PlayClick(cue);
        Color fadeTint = tint ?? Colors.Black;
        Tween tween = BeginFade(fadeTint, 0);
        tween.TweenProperty(_fade, "color:a", 1.0, duration);
        var swapCallback = Callable.From(swap);
        tween.TweenCallback(swapCallback);
        double revealSeconds = revealDuration ?? duration;
        Reveal(tween, revealSeconds);
    }

    private Tween BeginFade(Color tint, float alpha)
    {
        _fade.MouseFilter = MouseFilterEnum.Stop;
        _fade.Color = new Color(tint, alpha);
        _fade.Show();

        return CreateTween();
    }

    private void Reveal(Tween tween, double duration)
    {
        tween.TweenCallback(Callable.From(StartReveal));
        tween.TweenProperty(_fade, "color:a", 0.0, duration);
        tween.TweenCallback(Callable.From(CompleteSceneReveal));

        void StartReveal()
        {
            if (_departingCampus is { Resuming: true })
            {
                tween.Kill();
                RevealDeparture();

                return;
            }

            if (_campusAwaitingReveal is not null)
                return;

            _reveal = tween;
            _fade.MouseFilter = MouseFilterEnum.Ignore;
        }
    }

    private void CompleteSceneReveal()
    {
        _reveal = null;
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
            _menu.ReleasePointerFocus(mouse);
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
        else if (_exitPrompt.Visible)
            CancelExit();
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
            return _menu.TryBack();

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
            _ => error.ToString()
        };
    }

    private enum PromptAction
    {
        Quit = 0,
        Title = 1,
        OverwriteSave = 2,
        DeleteSave = 3,
        TransferOut = 4
    }
}