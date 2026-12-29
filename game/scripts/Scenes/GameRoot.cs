using AAReborn.Audio.Music;
using AAReborn.Gameplay;
using AAReborn.Settings;
using AAReborn.Storage.Hardlinker;
using AAReborn.Ui;
using AAReborn.Ui.Campus.Dialogue;
using AAReborn.Ui.Encounter;
using AAReborn.Ui.Menus;
using Godot;

namespace AAReborn.Scenes;

public partial class GameRoot : Control
{
    private NotificationLog _notifications = null!;
    private Control? _submenuButton;
    private bool _subscribed;

    public override void _Ready()
    {
        _title = GetNode<TitleScreen>("Title");
        // Keep the authored UI coordinates independent of the configured window resolution.
        GetWindow().ContentScaleSize = (Vector2I)UiLayout.Frame;
        _prompt = GetNode<ConfirmationPrompt>("ConfirmationPrompt");
        _saveError = GetNode<AcceptDialog>("SaveError");
        AudioStreamPlayer music = GetNode<AudioStreamPlayer>("Music");
        _music = new MusicPlayer(music);
        _clickSound = GetNode<AudioStreamPlayer>("ClickSound");

        // Godot otherwise pauses on exit and waits until node destruction to retire playback from the mixer.
        music.TreeExiting += music.Stop;
        _clickSound.TreeExiting += _clickSound.Stop;

        CanvasLayer transitionLayer = GetNode<CanvasLayer>("TransitionLayer");
        _fade = transitionLayer.GetNode<ColorRect>("Fade");
        _notifications = transitionLayer.GetNode<NotificationLog>("Notifications");

        bool soundsLoaded = LoadMenuSounds();

        if (!LoadCursor() || !soundsLoaded)
        {
            ShowMissingAssets();

            return;
        }

        ApplyDefaultCursor();
        GetWindow().ContentScaleAspect = Window.ContentScaleAspectEnum.Expand;
        _prompt.Confirmed += ConfirmPrompt;
        _prompt.Cancelled += CancelPrompt;

        _title.Menu.Chosen += ChooseTitleAction;
        _title.Menu.PageChanged += PlayPageSound;
        _title.Menu.Show();
        _title.Menu.PlayEntrance();
        GameSession.Instance.CatalogChanged += _title.Menu.RefreshLoadAvailability;
        GameSession.Instance.ModuleNotice += _notifications.ShowNotice;
        GameSession.Instance.ModuleEncounterRequested += OpenModuleEncounter;
        GameSettings.Instance.ValueChanged += ApplySoundSettings;
        _subscribed = true;
        ApplySoundSettings("sound", "");

        _music.Play(TitleMusic);
        Tween introTween = BeginFade(Colors.White, 1);
        Reveal(introTween, FadeSeconds);

        if (OS.HasFeature("mobile") && AndroidHardlinker.Execute() is { Active: true } transfer)
            OpenHardlinker(transfer);
    }

    public override void _Process(double delta)
    {
        if (_settings is null && _roster is null && !_prompt.Visible && !_fade.Visible && _campus?.CountsPlaytime == true)
            GameSession.Instance.RecordPlaytime(delta);

        _music?.Update(delta);
        SchedulePendingSaves();
        UpdateCursor();
    }

    public override void _ExitTree()
    {
        _screenshotWrite?.GetAwaiter().GetResult();

        if (_subscribed)
        {
            GameSession.Instance.CatalogChanged -= _title.Menu.RefreshLoadAvailability;
            GameSession.Instance.ModuleNotice -= _notifications.ShowNotice;
            GameSession.Instance.ModuleEncounterRequested -= OpenModuleEncounter;
            GameSettings.Instance.ValueChanged -= ApplySoundSettings;
        }

        if (_bedroom is not null)
            RestoreSystemBack();

        if (_cursor is not null)
            Input.SetCustomMouseCursor(null);
    }

    private static T Instantiate<T>(string path) where T : Node => GD.Load<PackedScene>(path).Instantiate<T>();

    private void SetMenuActive(bool active)
    {
        Control? classScreen = _clubSetup is { Visible: true } ? _clubSetup : _classScreen is { Visible: true } ? _classScreen : null;
        Control activeScreen = (Control?)_settings ?? (Control?)_hardlinker ?? (Control?)_download ?? _editor ?? classScreen ?? (Control?)_roster ?? VisibleEncounter() ?? (Control?)_campus ?? (Control?)_bedroom ?? _title.Menu;
        activeScreen.ProcessMode = active ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;

        if (_campus is { HasActiveEncounter: true } campus && activeScreen != campus)
            campus.ProcessMode = active && _settings is null ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
    }

    private Control? VisibleEncounter()
    {
        for (int index = GetChildCount() - 1; index >= 0; index--)
        {
            if (GetChild(index) is Control screen && screen is EncounterScreen or CampusConversation && screen.IsVisibleInTree())
                return screen;
        }

        return null;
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

        _title.Menu.RestoreFocus(_mouseNavigation);
    }

    private void ShowMissingAssets()
    {
        // DEVIATION: AAReborn accepted shortcuts with missing assets. Disable them to avoid opening an unconnected prompt.
        SetProcessInput(false);
        SetProcessUnhandledInput(false);
        GetNode<Label>("MissingAssets").Show();
    }
}