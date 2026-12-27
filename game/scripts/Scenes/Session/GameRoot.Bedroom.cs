using AAReborn.Gameplay;
using AAReborn.Ui.Menus;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private const string BedroomScene = "res://game/scenes/BedroomScreen.tscn";
    private const double SleepFadeSeconds = 1.0;
    private const double SleepRevealSeconds = 0.8;
    private BedroomScreen? _bedroom;

    private void OpenBedroom()
    {
        if (_bedroom is null)
        {
            _titleArt.Hide();
            _menu.Hide();
            EnableGameplayBack();
        }

        _bedroom = Instantiate<BedroomScreen>(BedroomScene);
        _bedroom.ActionRequested += OnSubmenuAction;
        _bedroom.Closed += () => FadeTo(ReturnFromBedroom, _cancelSound);
        AddChild(_bedroom);
        _bedroom.MenuButton.Pressed += OpenGameplayMenu;
        PlayBedroomMusic();
    }

    private void Sleep()
    {
        if (!GameSession.Instance.CanSleep)
            return;

        FadeTo(FinishSleep, _confirmSound, timing: new FadeTiming(SleepFadeSeconds, SleepRevealSeconds));

        void FinishSleep()
        {
            if (!GameSession.Instance.TrySleep())
                return;

            _submenuButton = null;
            _bedroom?.RefreshRoom();
            PlayBedroomMusic();
        }
    }

    private void ReturnFromBedroom()
    {
        _prompt.Hide();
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
        _music.Play(TitleMusic);
    }
}