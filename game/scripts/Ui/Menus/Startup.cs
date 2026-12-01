using Godot;
using AAReborn.AssetLoading;
using AAReborn.Scenes;

namespace AAReborn.Ui.Menus;

public partial class Startup : ColorRect
{
    private const string LogoName = "sp_08_00_00.bmp";
    private const string TitlePath = "res://game/scenes/Title.tscn";
    private const double FadeSeconds = 0.5;
    private const double DisplaySeconds = 2.0;

    private TextureRect _logo = null!;
    private Tween? _sequence;
    private bool _leaving;

    public override async void _Ready()
    {
        if (OS.HasFeature("android"))
            GetNode<Button>("ChooseAa2Folder").Pressed += ChooseAa2Folder;

        var assets = Assets.Instance;
        Task<string?> mount;
        do
        {
            mount = assets.MountTask;
            await mount;
            if (!IsInstanceValid(this) || !IsInsideTree())
                return;
        } while (mount != assets.MountTask);

        if (assets.InstallationPath is null)
        {
            if (assets.LastError.Length != 0)
                ShowMissingData(assets.LastError);

            return;
        }

        StartIntro();
    }

    private void ShowMissingData(string error)
    {
        Color = new Color("#202633");
        var message = GetNode<Label>("MissingData");
        message.Text = error;
        message.Show();
        if (OS.HasFeature("android"))
            GetNode<Button>("ChooseAa2Folder").Show();
    }

    private void ChooseAa2Folder()
    {
        var button = GetNode<Button>("ChooseAa2Folder");
        button.Disabled = true;
        var result = DisplayServer.FileDialogShow("Choose AA2 folder", "", "", false, DisplayServer.FileDialogMode.OpenDir, Array.Empty<string>(),
            Callable.From<bool, string[], int>(OnFolderSelected));
        if (result == Error.Ok)
            return;

        button.Disabled = false;
        ShowMissingData("Could not open the Android folder picker.");
    }

    private async void OnFolderSelected(bool selected, string[] folders, int filterIndex)
    {
        var button = GetNode<Button>("ChooseAa2Folder");
        if (!selected || folders.Length == 0)
        {
            button.Disabled = false;
            return;
        }

        var error = await GameInstance.OpenAndroidFolderAsync(folders[0]);
        if (!IsInstanceValid(this) || !IsInsideTree())
            return;

        button.Disabled = false;
        if (error is not null)
        {
            ShowMissingData(error);
            return;
        }

        GetNode<Label>("MissingData").Hide();
        button.Hide();
        Color = Colors.White;
        StartIntro();
    }

    private void StartIntro()
    {
        var logo = Assets.Instance.Texture(LogoName);
        if (logo is null)
        {
            Callable.From(
                OpenTitle).CallDeferred();

            return;
        }

        _logo = GetNode<TextureRect>("Logo");
        _logo.Texture = logo;
        _logo.Modulate = new Color(_logo.Modulate, 0);
        _sequence = CreateTween();
        _sequence.TweenProperty(
            _logo,
            "modulate:a",
            1.0,
            FadeSeconds);
        var sequence = _sequence;
        double remainingDisplaySeconds = DisplaySeconds - FadeSeconds;
        sequence.TweenInterval(remainingDisplaySeconds);
        Tween introSequence = _sequence;
        Callable leaveCallback = Callable.From(
            Leave);
        introSequence.TweenCallback(
            leaveCallback);
    }

    public override void _Input(InputEvent input)
    {
        if (_sequence is null)
        {
            return;
        }

        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false } ||
            input.IsActionPressed("ui_accept") || input.IsActionPressed("ui_cancel"))
        {
            GetViewport().SetInputAsHandled();
            Leave();
        }
    }

    private void Leave()
    {
        if (_leaving)
        {
            return;
        }

        _leaving = true;
        _sequence?.Kill();
        var fade = CreateTween();
        fade.TweenProperty(
            _logo,
            "modulate:a",
            0.0,
            FadeSeconds);
        Callable openTitleCallback = Callable.From(
            OpenTitle);
        fade.TweenCallback(
            openTitleCallback);
    }

    private void OpenTitle()
    {
        GetTree().ChangeSceneToFile(TitlePath);
    }
}
