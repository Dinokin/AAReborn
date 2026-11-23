using Godot;
using AAReborn.AssetLoading;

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

    public override void _Ready()
    {
        var assets = Assets.Instance;
        if (!assets.IsPrimaryInstance)
        {
            return;
        }

        if (assets.InstallationPath is null)
        {
            Color = new Color("#202633");
            var message = GetNode<Label>("MissingData");
            message.Text = assets.LastError;
            message.Show();

            return;
        }

        var logo = assets.Texture(LogoName);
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
        global::Godot.Tween introSequence = _sequence;
        global::Godot.Callable leaveCallback = Callable.From(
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
        global::Godot.Tween outroTween = fade;
        global::Godot.Callable openTitleCallback = Callable.From(
            OpenTitle);
        outroTween.TweenCallback(
            openTitleCallback);
    }

    private void OpenTitle()
    {
        GetTree().ChangeSceneToFile(TitlePath);
    }
}
