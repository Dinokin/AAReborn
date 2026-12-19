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
    private CancellationTokenSource? _inspection;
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
        _back.Pressed += Back;
        _action.Pressed += Activate;

        if (OS.HasFeature("android") && AndroidStatus() is { Active: true } saved)
        {
            Display(saved);
        }
        else
        {
            bool present = Assets.Files.DirectoryExists(Path.Combine(Assets.DataDirectory, "texture", "harderlinker"));
            Display(new TransferStatus(TransferPhase.Idle, ""));
            _action.Text = present ? "Check for Updates" : "Download & Install";
            Inspect(present);
        }

        if (!_action.Disabled)
            _action.GrabFocus();
    }

    private async void Inspect(bool present)
    {
        HardlinkerDownload? download = OS.HasFeature("android") ? null : new HardlinkerDownload(Assets.Files);
        using var inspection = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        _inspection = inspection;

        try
        {
            string summary = download is null ? await Task.Run(InspectAndroid) : await Task.Run(() => download.Inspect(inspection.Token));

            if (_inspection == inspection)
            {
                _status.Text = present ? "Ready to check for updates" : "Ready to install";
                _progress.Hide();
                _detail.Text = summary;
                _download = download;
            }
        }
        catch (Exception)
        {
            if (_inspection == inspection)
            {
                _progress.Hide();
                _status.Text = "Texture list unavailable";
                _detail.Text = "You can retry when online.";
            }
        }
        finally
        {
            _inspection = null;
        }
    }

    private static string InspectAndroid()
    {
        using JavaClass service = JavaClassWrapper.Wrap(Service);
        using GodotObject activity = Engine.GetSingleton("AndroidRuntime").Call("getActivity").AsGodotObject();

        return service.Call("inspect", activity, Assets.Files.Identity).AsString();
    }

    private void StopInspection()
    {
        _inspection?.Cancel();
        _inspection = null;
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
        StopInspection();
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

    private void Activate()
    {
        if (_state.Active)
        {
            Display(new TransferStatus(TransferPhase.Cancelling, "Stopping the transfer…"));

            if (_cancellation is not null)
                _cancellation.Cancel();
            else
                AndroidStatus(AndroidCommand.Cancel);

            return;
        }

        StopInspection();

        if (OS.HasFeature("android"))
        {
            Display(AndroidStatus(AndroidCommand.Begin));

            return;
        }

        _download ??= new HardlinkerDownload(Assets.Files);
        _cancellation = new CancellationTokenSource();
        CancellationToken cancellation = _cancellation.Token;
        Display(_download.Status);
        _ = Task.Run(() => _download.Run(cancellation));
    }

    internal static TransferStatus AndroidStatus(AndroidCommand command = AndroidCommand.Progress)
    {
        using JavaClass service = JavaClassWrapper.Wrap(Service);
        using GodotObject activity = Engine.GetSingleton("AndroidRuntime").Call("getActivity").AsGodotObject();

        if (command == AndroidCommand.Cancel)
        {
            service.Call("cancel", activity);

            return new TransferStatus(TransferPhase.Cancelling, "");
        }

        string reply = service.Call(command == AndroidCommand.Begin ? "begin" : "progress", activity, Assets.Files.Identity).AsString();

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
            _download = null;
            Assets.Instance.ReloadHardlinker();
        }

        _state = next;
        SetProcess(next.Active);
        _back.Disabled = next.Active;
        _action.Disabled = next.Phase == TransferPhase.Cancelling;

        _status.Text = next.Phase switch
        {
            TransferPhase.Idle => "Reading the texture list…",
            TransferPhase.Checking => "Checking files",
            TransferPhase.Downloading => "Downloading textures",
            TransferPhase.Waiting => "Waiting to resume",
            TransferPhase.Cancelling => "Cancelling",
            TransferPhase.Complete => "Up to date",
            TransferPhase.Cancelled => "Cancelled",
            TransferPhase.Failed => "Update failed",
            _ => throw new ArgumentOutOfRangeException(nameof(next))
        };

        _detail.Text = next.Message;
        _progress.Visible = next.Active || next.Phase == TransferPhase.Idle;
        _progress.Indeterminate = next.Percent < 0;
        _progress.Value = Math.Max(next.Percent, 0);
        _action.Text = next.Active ? "Cancel Download" : next.Phase == TransferPhase.Complete ? "Check for Updates" : "Retry";

        if (!next.Active && next.Phase != TransferPhase.Idle && GetViewport().GuiGetFocusOwner() is null)
            _action.GrabFocus();
    }

    internal enum AndroidCommand
    {
        Progress,
        Begin,
        Cancel
    }
}