using AAReborn.Ui.Menus;
using Godot;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private CardDownloadScreen? _download;
    private HardlinkerScreen? _hardlinker;
    private TitleMenu _menu = null!;
    private TextureRect _titleArt = null!;

    private void SetupTitleArt()
    {
        _titleArt = GetNode<TextureRect>("Background");

        _titleArt.Material = new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://game/shaders/ui/artwork_edges.gdshader")
        };

        Resized += FitTitleArt;
        GetWindow().ContentScaleAspect = Window.ContentScaleAspectEnum.Expand;
        FitTitleArt();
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