using Godot;

public partial class Title : Control
{
    private const string TitleMusic = "Bgm11.ogg";
    private const string SundayBedroomMusic = "Bgm13.ogg";
    private const string WeekdayBedroomMusic = "Bgm11.ogg";
    private const string NewGameScene = "res://game/scenes/NewGameScreen.tscn";
    private const string ClubSetupScene = "res://game/scenes/ClubSetupScreen.tscn";
    private const string BedroomScene = "res://game/scenes/BedroomScreen.tscn";
    private const string CampusScene = "res://game/scenes/CampusScreen.tscn";
    private const string RosterScene = "res://game/scenes/RosterScreen.tscn";
    private const string LoadGameScene = "res://game/scenes/LoadGameScreen.tscn";
    private const string SettingsScene = "res://game/scenes/SettingsScreen.tscn";
    private const double FadeSeconds = 0.5;
    private const double ConfigFadeSeconds = 0.25;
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
    private CampusScreen? _campus;
    private RosterScreen? _roster;
    private Control? _rosterOrigin;
    private string _promptAction = "quit";
    private bool _quitting;
    private bool _subscribed;

    public override void _Ready()
    {
        _menu = GetNode<Control>("Menu");
        _exitPrompt = GetNode<Control>("ExitPrompt");
        _music = GetNode<AudioStreamPlayer>("Music");
        _clickSound = GetNode<AudioStreamPlayer>("ClickSound");
        _fade = GetNode<ColorRect>("TransitionLayer/Fade");

        var background = Texture("sp_14_00_00.bmp");
        _quitPanel = Texture("sp_02_00_00.tga");
        var yesArt = Texture("sp_02_01_00.tga");
        var noArt = Texture("sp_02_01_01.tga");
        if (background is null || _quitPanel is null || yesArt is null || noArt is null)
        {
            ShowMissingAssets();

            return;
        }

        for (var index = 0; index < MenuActions.Length; index++)
        {
            var button = _menu.GetChild<TextureButton>(index);
            var normal = Texture($"sp_14_01_{index:00}.tga");
            var hover = Texture($"sp_14_02_{index:00}.tga");
            if (normal is null || hover is null)
            {
                ShowMissingAssets();

                return;
            }
            button.TextureNormal = normal;
            button.TextureHover = hover;
            button.TextureFocused = hover;
            button.TextureDisabled = normal;
            button.AccessibilityName = MenuActions[index];
            var choice = index;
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
        ClassSaves.Instance.CatalogChanged += RefreshTitleLoad;
        GameSettings.Instance.ValueChanged += ApplySoundSettings;
        _subscribed = true;
        RefreshTitleLoad();
        ApplySoundSettings("sound", "");

        PlayMusic(TitleMusic);
        Reveal(BeginFade(Colors.White, 1), FadeSeconds);
    }

    public override void _ExitTree()
    {
        if (_subscribed)
        {
            ClassSaves.Instance.CatalogChanged -= RefreshTitleLoad;
            GameSettings.Instance.ValueChanged -= ApplySoundSettings;
        }
        if (_cursor is not null)
        {
            Input.SetCustomMouseCursor(null);
        }
    }

    private bool LoadMenuFeedback()
    {
        _selectSound = Sound(0);
        _confirmSound = Sound(1);
        _cancelSound = Sound(2);
        _listSound = Sound(12);
        _cursor = Texture("sp_08_00_02.tga");
        if (_selectSound is null || _confirmSound is null || _cancelSound is null ||
            _listSound is null || _cursor is null)
        {
            return false;
        }

        Input.SetCustomMouseCursor(_cursor, Input.CursorShape.Arrow, Vector2.Zero);

        return true;
    }

    private static AudioStream? Sound(int slot)
    {
        return Assets.Instance.Sound($"dse_00_{slot:00}.wav");
    }

    private static Texture2D? Texture(string file)
    {
        return Assets.Instance.Texture(file);
    }

    private static T Instantiate<T>(string path) where T : Node
    {
        return GD.Load<PackedScene>(path).Instantiate<T>();
    }

    private void Choose(int index, TextureButton button)
    {
        if (index == 1)
        {
            RefreshTitleLoad();
            if (button.Disabled)
            {
                return;
            }
        }

        _returnFocus = button;
        switch (index)
        {
            case 3:
                OpenPrompt("quit", _quitPanel);
                break;
            case 2:
                FadeTo(
                    OpenSettings,
                    _confirmSound,
                    Colors.Black,
                    ConfigFadeSeconds);
                break;
            default:
                FadeTo(
                    () => OpenClassScreen(index == 0),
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
            screen.Closed += () => FadeTo(ReturnFromClassScreen, _cancelSound);
            screen.ConfirmRequested += () => FadeTo(OpenClubSetup, _confirmSound);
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
                _roster.CampusTargetSelected += target =>
                {
                    campus.SelectRosterTarget(target);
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
        _roster.WardrobeClosing += (close, applied) => FadeTo(close, applied ? _confirmSound : _cancelSound);
        _roster.WardrobePresetCue += cue => PlayClick(Sound(cue));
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

        var draft = screen.CreateClass(_clubSetup.ClubDetails());
        DiscardClubSetup();
        screen.QueueFree();
        _classScreen = null;
        ClassSaves.Instance.BeginClass(draft);
        OpenBedroom();
    }

    private void RequestLoad(ClassSave record)
    {
        if (_settings is not null && !_settings.SaveChanges())
        {
            ReturnFromClassScreen();

            return;
        }
        FadeTo(
            () => LoadBedroom(record),
            _confirmSound,
            Colors.White);
    }

    private void LoadBedroom(ClassSave record)
    {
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
        ClassSaves.Instance.ResumeClass(record);
        OpenBedroom();
    }

    private void OpenBedroom()
    {
        _bedroom = Instantiate<BedroomScreen>(BedroomScene);
        _bedroom.ActionRequested += OnSubmenuAction;
        _bedroom.Closed += () => FadeTo(ReturnFromBedroom, _cancelSound);
        AddChild(_bedroom);
        PlayBedroomMusic();
    }

    private void PlayBedroomMusic()
    {
        PlayMusic(ClassSaves.Instance.Weekday == DayOfWeek.Sunday ? SundayBedroomMusic : WeekdayBedroomMusic);
    }

    private void DepartForCampus()
    {
        var saves = ClassSaves.Instance;
        if (!saves.CanLeaveBedroom)
        {
            return;
        }

        FadeTo(
            () =>
        {
            var details = saves.ActiveDetails();
            if (_bedroom is null || details is null || !details.Roster.TryGetValue(details.PlayerSeat, out var player))
            {
                return;
            }

            _campus = Instantiate<CampusScreen>(CampusScene);
            _campus.Configure(details, player);
            _campus.HomeRequested += ReturnFromCampusTransition;
            _campus.CueRequested += cue => PlayClick(cue switch
            {
                CampusCue.Open => _listSound,
                CampusCue.Confirm => _confirmSound,
                _ => _cancelSound,
            });
            _campus.RosterRequested += () => FadeTo(
                OpenRoster,
                _listSound,
                Colors.Black,
                ConfigFadeSeconds);
            _campus.StatueRequested += () => FadeTo(
                () => OpenRoster(statue: true),
                _listSound,
                Colors.Black,
                ConfigFadeSeconds);
            _campus.EncountersRequested += OpenEncounter;
            _campus.ReadMusicPlayback = MusicPlayback;
            _campus.MusicRequested += RequestCampusMusic;
            AddChild(_campus);
            if (!_campus.RoomAvailable || !saves.TryLeaveBedroom())
            {
                DiscardCampus();
                ShowSaveError("The original campus data could not be loaded.");

                return;
            }
            _submenuButton = null;
            _bedroom.Hide();
            _bedroom.ProcessMode = ProcessModeEnum.Disabled;
            _campus.RefreshMusic();
        },
            _confirmSound);
    }

    private void ReturnFromCampusTransition()
    {
        // Campus has already reached full black; reveal the bedroom directly.
        var tween = BeginFade(Colors.Black, 1);
        _campus?.ContinuePeriodBell(this);
        ReturnFromCampus();
        Reveal(tween, CampusScreen.PeriodRevealSeconds);
    }

    private void ReturnFromCampus()
    {
        DiscardCampus();
        ClassSaves.Instance.ReturnFromCampus();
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
        _campus?.Hide();
        _campus?.QueueFree();
        _campus = null;
    }

    private void Sleep()
    {
        if (!ClassSaves.Instance.CanSleep)
        {
            return;
        }

        FadeTo(
            () =>
        {
            if (!ClassSaves.Instance.TrySleep())
            {
                return;
            }

            _submenuButton = null;
            _bedroom?.RefreshRoom();
            PlayBedroomMusic();
        },
            _confirmSound,
            duration: 1.0,
            revealDuration: 0.8);
    }

    private void ReturnFromBedroom()
    {
        _exitPrompt.Hide();
        DiscardRoster();
        DiscardCampus();
        _bedroom?.Hide();
        _bedroom?.QueueFree();
        _bedroom = null;
        ClassSaves.Instance.EndClass();
        _submenuButton = null;
        _menu.ProcessMode = ProcessModeEnum.Inherit;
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

    private void OnSubmenuAction(string action, Control button)
    {
        if (action == "clothes" && _roster is { } roster)
        {
            FadeTo(roster.OpenWardrobe, _confirmSound);

            return;
        }

        _submenuButton = button;
        var fromBedroom = _bedroom?.IsAncestorOf(button) == true;
        switch (action)
        {
            case "load":
                if (!fromBedroom)
                {
                    PlayClick(_selectSound);
                }

                OpenClassScreen(false);
                break;
            case "save":
                SaveBedroom();
                break;
            case "sleep":
                Sleep();
                break;
            case "depart":
                DepartForCampus();
                break;
            case "roster":
                FadeTo(
                    OpenRoster,
                    _confirmSound,
                    Colors.Black,
                    ConfigFadeSeconds);
                break;
            case "config":
                FadeTo(
                    OpenSettings,
                    _selectSound,
                    Colors.Black,
                    ConfigFadeSeconds);
                break;
            default:
                if (!fromBedroom)
                {
                    PlayClick(_selectSound);
                }

                var panel = action == "title" ? Texture("sp_02_00_01.tga") : _quitPanel;
                if (panel is not null)
                {
                    OpenPrompt(action, panel);
                }

                break;
        }
    }

    private void SaveBedroom(bool replace = false)
    {
        var result = ClassSaves.Instance.SaveActive(replace);
        if (result == Error.AlreadyExists)
        {
            PlayClick(_confirmSound);
            OpenPrompt("overwrite_save", Texture("sp_02_00_02.tga"));

            return;
        }

        _submenuButton = null;
        if (result == Error.Ok)
        {
            PlayClick(_confirmSound);
            _bedroom?.ShowSaved();
        }
        else
        {
            ShowSaveError($"Could not save this class. {ErrorDescription(result)}.");
        }
    }

    private void RequestDelete()
    {
        PlayClick(_listSound);
        OpenPrompt("delete_save", Texture("sp_02_00_03.tga"));
    }

    private void RequestTransferOut()
    {
        PlayClick(_selectSound);
        OpenPrompt("transfer_out", Texture("sp_02_00_04.tga"));
    }

    private void ShowSaveError(string message)
    {
        var dialog = GetNode<AcceptDialog>("SaveError");
        dialog.DialogText = message;
        dialog.PopupCentered();
    }

    private void OpenPrompt(string action, Texture2D? panel)
    {
        if (panel is null)
        {
            ShowSaveError("The original confirmation artwork is missing.");

            return;
        }
        _promptAction = action;
        if (_classScreen is not null)
        {
            _classScreen.ProcessMode = ProcessModeEnum.Disabled;
        }
        else
        {
            SetMenuActive(false);
        }

        GetNode<TextureRect>("ExitPrompt/PanelArt").Texture = panel;
        MoveChild(_exitPrompt, -1);
        _exitPrompt.Show();
        GetNode<TextureButton>("ExitPrompt/No").GrabFocus();
    }

    private void ApplySoundSettings(string group, string key)
    {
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
        if (_classScreen is not null)
        {
            _classScreen.ProcessMode = ProcessModeEnum.Inherit;
            _classScreen.RestoreActionFocus();

            return;
        }
        SetMenuActive(true);
        if (_promptAction == "transfer_out" && _roster is not null)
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
        Control target = (Control?)_creator ?? (Control?)_settings ?? (Control?)_roster ?? (Control?)_campus ?? (Control?)_bedroom ?? _menu;
        target.ProcessMode = active ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
    }

    private void RestoreFocus()
    {
        if (_submenuButton is not null && IsInstanceValid(_submenuButton))
        {
            _submenuButton.GrabFocus();
            _submenuButton = null;

            return;
        }
        if (_returnFocus is not null && IsInstanceValid(_returnFocus))
        {
            var target = _returnFocus.Disabled ? GetNode<TextureButton>("Menu/NewGame") : _returnFocus;
            target.GrabFocus();
            _returnFocus = null;
        }
    }

    private async void ConfirmExit()
    {
        if (_quitting)
        {
            return;
        }

        switch (_promptAction)
        {
            case "overwrite_save":
                DismissPrompt();
                SaveBedroom(true);

                return;
            case "delete_save":
                DismissPrompt();
                PlayClick(_confirmSound);
                (_classScreen as LoadGameScreen)?.EraseSelected();

                return;
            case "transfer_out":
                DismissPrompt();
                _roster?.TransferOut();

                return;
        }

        if (_settings is not null)
        {
            if (_promptAction == "title")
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

        if (_promptAction == "title" && _bedroom is not null)
        {
            FadeTo(ReturnFromBedroom, _confirmSound);

            return;
        }

        _quitting = true;
        _exitPrompt.ProcessMode = ProcessModeEnum.Disabled;
        _music.Stop();
        PlayClick(_confirmSound);
        await ToSignal(_clickSound, AudioStreamPlayer.SignalName.Finished);
        GetTree().Quit();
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
        var tween = BeginFade(tint ?? Colors.Black, 0);
        tween.TweenProperty(
            _fade,
            "color:a",
            1.0,
            duration);
        tween.TweenCallback(Callable.From(swap));
        Reveal(tween, revealDuration ?? duration);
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
        tween.TweenCallback(Callable.From(_fade.Hide));
    }

    public override void _Input(InputEvent input)
    {
        if (_fade.Visible || (input.IsActionPressed("menu_back") && _roster?.HandlesCameraButton(input) != true && BackWithMouse()))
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
        var catalog = ClassSaves.Instance.Catalog();
        GetNode<TextureButton>("Menu/LoadGame").Disabled = catalog.Records.Count == 0 && catalog.Unreadable == 0;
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
