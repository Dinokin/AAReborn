using AAReborn.Audio;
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
    private readonly NotificationLog _notifications = new();
    private Control? _submenuButton;
    private bool _subscribed;

    public override void _Ready()
    {
        _menu = GetNode<TitleMenu>("Menu");
        // Keep the authored UI coordinates independent of the configured window resolution.
        GetWindow().ContentScaleSize = (Vector2I)_menu.Size;
        _prompt = GetNode<TitlePrompt>("ExitPrompt");
        _saveError = GetNode<AcceptDialog>("SaveError");
        _music = new MusicPlayer(GetNode<AudioStreamPlayer>("Music"));
        _clickSound = GetNode<AudioStreamPlayer>("ClickSound");
        CanvasLayer transitionLayer = GetNode<CanvasLayer>("TransitionLayer");
        _fade = transitionLayer.GetNode<ColorRect>("Fade");
        transitionLayer.AddChild(_notifications);
        transitionLayer.MoveChild(_notifications, _fade.GetIndex());

        bool soundsLoaded = LoadMenuSounds();

        if (!LoadCursor() || !soundsLoaded)
        {
            ShowMissingAssets();

            return;
        }

        ApplyDefaultCursor();
        SetupTitleArt();
        _prompt.Confirmed += ConfirmPrompt;
        _prompt.Cancelled += CancelPrompt;

        _menu.Chosen += ChooseTitleAction;
        _menu.PageChanged += PlayPageSound;
        _menu.Show();
        _menu.PlayEntrance();
        GameSession.Instance.CatalogChanged += _menu.RefreshLoadAvailability;
        GameSession.Instance.ModuleNotice += _notifications.ShowNotice;
        GameSession.Instance.ModuleEncounterRequested += OpenModuleEncounter;
        GameSettings.Instance.ValueChanged += ApplySoundSettings;
        _subscribed = true;
        ApplySoundSettings("sound", "");

        _music.Play(TitleMusic);
        Tween introTween = BeginFade(Colors.White, 1);
        Reveal(introTween, FadeSeconds);

        if (OS.HasFeature("android") && AndroidHardlinker.Execute().Active)
            OpenHardlinker();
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

    private static T Instantiate<T>(string path) where T : Node => GD.Load<PackedScene>(path).Instantiate<T>();

    private void SetMenuActive(bool active)
    {
        Control? classScreen = _clubSetup is { Visible: true } ? _clubSetup : _classScreen is { Visible: true } ? _classScreen : null;
        Control activeScreen = (Control?)_settings ?? (Control?)_hardlinker ?? (Control?)_download ?? _editor ?? classScreen ?? (Control?)_roster ?? VisibleEncounter() ?? (Control?)_campus ?? (Control?)_bedroom ?? _menu;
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

        _menu.RestoreFocus(_mouseNavigation);
    }

    private void ShowMissingAssets()
    {
        GetNode<Label>("MissingAssets").Show();
    }
}