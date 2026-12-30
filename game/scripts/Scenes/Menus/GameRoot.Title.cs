using AAReborn.Storage.Hardlinker;
using AAReborn.Ui.Menus;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private CardDownloadScreen? _download;
    private HardlinkerScreen? _hardlinker;
    private TitleScreen? _title;

    private void OpenTitle(bool focus)
    {
        _title = Instantiate<TitleScreen>("res://game/scenes/Title.tscn");
        AddChild(_title);
        MoveChild(_title, 0);
        _title.Menu.Chosen += ChooseTitleAction;
        _title.Menu.PageChanged += PlayPageSound;
        _title.Menu.Show();
        _title.Menu.PlayEntrance(focus);
    }

    private void ChooseTitleAction(TitleChoice choice)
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
                FadeTo(() => OpenHardlinker(null), _confirmSound);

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

    private void OpenHardlinker(TransferStatus? resumedTransfer)
    {
        SetMenuActive(false);
        _title!.Menu.Hide();

        _hardlinker = new HardlinkerScreen
        {
            ResumedTransfer = resumedTransfer
        };

        _hardlinker.Closed += CloseHardlinker;
        AddChild(_hardlinker);
    }

    private void CloseHardlinker()
    {
        _hardlinker!.Hide();
        _hardlinker.QueueFree();
        _hardlinker = null;
        _title!.Menu.Show();
        SetMenuActive(true);
        RestoreFocus();
        PlayClick(_cancelSound);
    }

    private void OpenDownload()
    {
        SetMenuActive(false);
        _download = Instantiate<CardDownloadScreen>("res://game/scenes/CardDownloadScreen.tscn");
        _download.Closed += CloseDownload;
        _download.Cue += PlayMenuCue;
        _download.NoticeRequested += _notifications.ShowNotice;
        AddChild(_download);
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
}