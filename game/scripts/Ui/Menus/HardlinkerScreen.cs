using AAReborn.AssetLoading;
using AAReborn.Storage.Hardlinker;
using Godot;

namespace AAReborn.Ui.Menus;

internal partial class HardlinkerScreen : ColorRect
{
    private const double RefreshInterval = .25;
    private const string Service = "net.areab7r.aareborn.hardlinker.TransferService";
    private readonly Button _action = new() { CustomMinimumSize = new Vector2(260, 50) };
    private readonly Button _back = new() { Text = "Back", CustomMinimumSize = new Vector2(154, 50) };
    private readonly Label _detail = new() { HorizontalAlignment = HorizontalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(510, 64), VerticalAlignment = VerticalAlignment.Center };
    private readonly ProgressBar _progress = new() { CustomMinimumSize = new Vector2(0, 28) };
    private readonly Label _status = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private CancellationTokenSource? _cancellation;
    private HardlinkerDownload? _download;
    private double _elapsed;
    private bool _quitOnBack;
    private TransferStatus _state = new(TransferPhase.Idle, "");
    internal event Action? Closed;

    public override void _Ready()
    {
        _quitOnBack = GetTree().QuitOnGoBack;
        GetTree().QuitOnGoBack = false;
        GetWindow().GoBackRequested += Back;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Color = new Color("07152e66");
        UiAppearance colors = Assets.Instance.Appearance;
        Theme = new Theme { DefaultFont = GetThemeDefaultFont(), DefaultFontSize = 20 };
        Theme.SetStylebox("normal", "Button", Box(colors.Primary.Darkened(.36f)));
        Theme.SetStylebox("hover", "Button", Box(colors.Primary));
        Theme.SetStylebox("pressed", "Button", Box(colors.Header));
        Theme.SetStylebox("disabled", "Button", Box(colors.Sidebar));
        Theme.SetStylebox("focus", "Button", Box(Colors.Transparent, UiAppearance.Highlight));
        var center = new CenterContainer();
        AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var card = new PanelContainer { CustomMinimumSize = new Vector2(624, 0) };
        center.AddChild(card);
        card.AddThemeStyleboxOverride("panel", Box(colors.Header, colors.Primary.Lightened(.5f)));
        var rows = new VBoxContainer();
        rows.AddThemeConstantOverride("separation", 20);
        card.AddChild(rows);
        var heading = new Label { Text = "★  HARDLINKER" };
        heading.AddThemeFontSizeOverride("font_size", 28);
        rows.AddChild(heading);
        var board = new PanelContainer();
        board.AddThemeStyleboxOverride("panel", Box(colors.Board, new Color("a9a587")));
        rows.AddChild(board);
        var body = new VBoxContainer();
        body.AddThemeConstantOverride("separation", 12);
        board.AddChild(body);
        var description = new Label { Text = "Download missing clothing textures and update existing ones", HorizontalAlignment = HorizontalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        description.AddThemeFontSizeOverride("font_size", 18);
        body.AddChild(description);
        body.AddChild(new HSeparator());
        _status.AddThemeColorOverride("font_color", new Color("ffe397"));
        body.AddChild(_status);
        body.AddChild(_detail);
        body.AddChild(_progress);
        _progress.AddThemeStyleboxOverride("fill", Box(colors.Primary));
        var buttons = new HBoxContainer();
        rows.AddChild(buttons);
        buttons.AddChild(_back);
        buttons.AddSpacer(false);
        buttons.AddChild(_action);
        _back.Pressed += BackOrCancel;
        _action.Pressed += Activate;

        if (OS.HasFeature("android") && AndroidStatus() is { Active: true } saved)
            Display(saved);
        else
            Display(new TransferStatus(TransferPhase.Idle, "Check for missing or outdated textures."));
    }

    private static StyleBoxFlat Box(Color fill, Color? border = null)
    {
        var box = new StyleBoxFlat { BgColor = fill };
        box.SetCornerRadiusAll(12);

        if (border is { } outline)
        {
            box.BorderColor = outline;
            box.SetBorderWidthAll(2);

            if (fill != Colors.Transparent)
                box.SetContentMarginAll(20);
        }

        return box;
    }

    public override void _ExitTree()
    {
        GetWindow().GoBackRequested -= Back;
        GetTree().QuitOnGoBack = _quitOnBack;

        if (_state.Phase == TransferPhase.Available && OS.HasFeature("android"))
        {
            using JavaClass service = JavaClassWrapper.Wrap(Service);
            service.Call("discard");
        }

        _cancellation?.Cancel();
        _cancellation?.Dispose();
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (!input.IsActionPressed("ui_cancel"))
            return;

        GetViewport().SetInputAsHandled();
        Back();
    }

    internal void Back()
    {
        if (!_state.Active && IsVisibleInTree())
            Closed?.Invoke();
    }

    private void BackOrCancel()
    {
        if (!_state.Active)
        {
            Back();

            return;
        }

        Display(new TransferStatus(TransferPhase.Cancelling, "Stopping…"));

        if (_cancellation is not null)
            _cancellation.Cancel();
        else
            AndroidStatus(AndroidCommand.Cancel);
    }

    private void Activate()
    {
        if (OS.HasFeature("android"))
        {
            Display(AndroidStatus(_state.Phase == TransferPhase.Available ? AndroidCommand.Begin : AndroidCommand.Check));

            return;
        }

        _download ??= new HardlinkerDownload(Assets.Files);
        _cancellation = new CancellationTokenSource();
        Display(_download.Start(_cancellation.Token));
    }

    internal static TransferStatus AndroidStatus(AndroidCommand command = AndroidCommand.Progress)
    {
        using JavaClass service = JavaClassWrapper.Wrap(Service);
        using GodotObject activity = Engine.GetSingleton("AndroidRuntime").Call("getActivity").AsGodotObject();

        string reply;

        switch (command)
        {
            case AndroidCommand.Check:
                reply = service.Call("check", activity, Assets.Files.Identity).AsString();

                break;
            case AndroidCommand.Begin:
                reply = service.Call("begin", activity, Assets.Files.Identity).AsString();

                break;
            case AndroidCommand.Progress:
                reply = service.Call("progress", activity, Assets.Files.Identity).AsString();

                break;
            case AndroidCommand.Cancel:
                service.Call("cancel", activity);

                return new TransferStatus(TransferPhase.Cancelling, "");
            default:
                throw new ArgumentOutOfRangeException(nameof(command));
        }

        if (string.IsNullOrEmpty(reply))
            return new TransferStatus(TransferPhase.Idle, "");

        string[] fields = reply.Split('|', 3);

        return new TransferStatus(Enum.Parse<TransferPhase>(fields[0], true), fields[1], fields.Length == 3 && int.TryParse(fields[2], out int percent) ? percent : -1);
    }

    public override void _Process(double delta)
    {
        _elapsed += delta;

        if (_elapsed < RefreshInterval)
            return;

        _elapsed = 0;
        TransferStatus next = _download?.Status ?? AndroidStatus();

        if (next == _state || (_state.Phase == TransferPhase.Cancelling && next.Active))
            return;

        Display(next);
    }

    private void Display(TransferStatus next)
    {
        if (_state.Active && !next.Active)
        {
            _cancellation?.Dispose();
            _cancellation = null;

            if (next.Phase != TransferPhase.Available)
                _download = null;

            if (_state.Phase != TransferPhase.Checking && next.Phase != TransferPhase.Available)
                Assets.Instance.ReloadHardlinker();
        }

        _state = next;
        SetProcess(next.Active);
        _back.Text = next.Active ? "Cancel" : "Back";
        _back.Disabled = next.Phase == TransferPhase.Cancelling;
        _action.Disabled = next.Active;

        _status.Text = next.Phase switch
        {
            TransferPhase.Idle => "Ready to check for updates",
            TransferPhase.Available => "Updates available",
            TransferPhase.Checking => "Checking files",
            TransferPhase.Downloading => "Downloading textures",
            TransferPhase.Waiting => "Waiting to resume",
            TransferPhase.Cancelling => "Cancelling",
            TransferPhase.Complete => "Up to date",
            TransferPhase.Cancelled => "Cancelled",
            TransferPhase.Failed => "Update failed",
            _ => throw new ArgumentOutOfRangeException(nameof(next))
        };

        _detail.Text = next.Phase == TransferPhase.Available ? $"{next.Message}\nDownloading replaces modified textures." : next.Message;
        _progress.Visible = next.Active;
        _progress.Indeterminate = next.Percent < 0;
        _progress.Value = Math.Max(next.Percent, 0);

        if (!next.Active)
        {
            _action.Text = next.Phase == TransferPhase.Available ? "Download Updates" : "Check for Updates";
            _action.GrabFocus();
        }
        else if (!_back.Disabled && GetViewport().GuiGetFocusOwner() is null)
        {
            _back.GrabFocus();
        }
    }

    internal enum AndroidCommand
    {
        Progress,
        Check,
        Begin,
        Cancel
    }
}