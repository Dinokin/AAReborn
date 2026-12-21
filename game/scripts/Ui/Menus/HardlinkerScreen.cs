using AAReborn.AssetLoading;
using AAReborn.Storage.Hardlinker;
using Godot;

namespace AAReborn.Ui.Menus;

internal partial class HardlinkerScreen : ColorRect
{
    private const double RefreshInterval = .25;
    private const string Service = "net.areab7r.aareborn.hardlinker.TransferService";

    private readonly Button _action = new()
    {
        CustomMinimumSize = new Vector2(318, 62)
    };

    private readonly Button _back = new()
    {
        CustomMinimumSize = new Vector2(200, 62)
    };

    private readonly ImageTexture _checkIcon = ActionIcon("M2 3v5h5M2 8a7 7 0 1 1 1 5");

    private readonly Label _detail = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        AutowrapMode = TextServer.AutowrapMode.WordSmart,
        VerticalAlignment = VerticalAlignment.Center
    };

    private readonly ImageTexture _downloadIcon = ActionIcon("M9 2v10M5 8l4 4 4-4M2 12v4h14v-4");
    private readonly ProgressBar _progress = new();

    private readonly Label _status = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center
    };

    private ColorRect _actionArt = null!;
    private ColorRect _backArt = null!;
    private ShaderMaterial _blue = null!;
    private CancellationTokenSource? _cancellation;
    private ShaderMaterial _disabled = null!;
    private HardlinkerDownload? _download;
    private double _elapsed;
    private ShaderMaterial _gold = null!;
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

        Theme = new Theme
        {
            DefaultFont = GetThemeDefaultFont(),
            DefaultFontSize = 22
        };

        var bold = new FontVariation
        {
            BaseFont = Theme.DefaultFont,
            VariationEmbolden = 1.1f
        };

        Theme.SetFont("font", "Button", bold);
        Theme.SetConstant("icon_max_width", "Button", 28);
        Theme.SetConstant("h_separation", "Button", 9);
        Theme.SetColor("font_disabled_color", "Button", new Color("e0e4ed"));
        Theme.SetColor("icon_disabled_color", "Button", new Color("e0e4ed"));

        var clear = new StyleBoxEmpty
        {
            ContentMarginLeft = 24,
            ContentMarginRight = 24
        };

        foreach (string style in new[]
        {
            "normal", "pressed", "hover", "focus", "disabled"
        })
            Theme.SetStylebox(style, "Button", clear);

        var panel = new ColorRect
        {
            Size = new Vector2(800, 406)
        };

        AddChild(panel);
        panel.SetAnchorsAndOffsetsPreset(LayoutPreset.Center, LayoutPresetMode.KeepSize);
        TitlePrompt.StyleMessage(panel);

        var heading = new Label
        {
            Text = "HARDLINKER",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        heading.AddThemeFontOverride("font", bold);
        heading.AddThemeFontSizeOverride("font_size", 34);
        heading.AddThemeColorOverride("font_color", UiAppearance.Highlight);
        ClassSetupScreen.Place(panel, heading, new Rect2(50, 30, 700, 50));

        var description = new Label
        {
            Text = "Download missing clothing textures and update existing ones",
            HorizontalAlignment = HorizontalAlignment.Center
        };

        ClassSetupScreen.Place(panel, description, new Rect2(24, 90, 752, 40));

        ClassSetupScreen.Place(panel, new ColorRect
        {
            Color = new Color("bfe8ff66")
        }, new Rect2(54, 143, 692, 2));

        _status.AddThemeFontOverride("font", bold);
        _status.AddThemeFontSizeOverride("font_size", 26);
        _status.AddThemeColorOverride("font_color", UiAppearance.Highlight);

        var steps = new VBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center
        };

        steps.AddThemeConstantOverride("separation", 14);
        ClassSetupScreen.Place(panel, steps, new Rect2(62, 145, 676, 158));
        steps.AddChild(_status);
        steps.AddChild(_detail);
        steps.AddChild(_progress);
        _progress.CustomMinimumSize = new Vector2(0, 28);
        _progress.AddThemeStyleboxOverride("background", Track(colors.Header));
        _progress.AddThemeStyleboxOverride("fill", Track(UiAppearance.Highlight));
        _progress.AddThemeFontSizeOverride("font_size", 18);
        _progress.AddThemeConstantOverride("outline_size", 5);
        _progress.AddThemeColorOverride("font_outline_color", colors.Header);

        var buttons = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center
        };

        buttons.AddThemeConstantOverride("separation", 32);
        ClassSetupScreen.Place(panel, buttons, new Rect2(50, 310, 700, 62));
        buttons.AddChild(_back);
        buttons.AddChild(_action);
        _gold = RosterBars.FooterFill(new Color("ffba27"));
        _disabled = RosterBars.FooterFill(new Color("788494"));
        _blue = RosterBars.FooterFill(colors.Primary);
        // Keep the title button shader's rounded ends at the same scale on both buttons.
        const float capRadius = 39f;
        float halfSpan = (_blue.GetShaderParameter("half_span").AsSingle() + capRadius) * _action.CustomMinimumSize.X / _back.CustomMinimumSize.X - capRadius;
        _gold.SetShaderParameter("half_span", halfSpan);
        _disabled.SetShaderParameter("half_span", halfSpan);
        _backArt = StyleButton(_back, _blue, Colors.White, colors.Header);
        _actionArt = StyleButton(_action, _gold, new Color("402608"), new Color("ffec9faa"));
        _back.Icon = RosterBars.Icon("return", "roster");
        _back.Pressed += BackOrCancel;
        _action.Pressed += Activate;

        if (OS.HasFeature("android") && AndroidStatus() is { Active: true } saved)
            Display(saved);
        else
            Display(_state);
    }

    private static ImageTexture ActionIcon(string path)
    {
        using var image = new Image();
        image.LoadSvgFromString($"""<svg xmlns="http://www.w3.org/2000/svg" width="18" height="18"><path d="{path}" fill="none" stroke="white" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/></svg>""", 1.5f);

        return ImageTexture.CreateFromImage(image);
    }

    private static StyleBoxFlat Track(Color fill)
    {
        var track = new StyleBoxFlat
        {
            BgColor = fill
        };

        track.SetCornerRadiusAll(14);

        return track;
    }

    private static ColorRect StyleButton(Button button, ShaderMaterial fill, Color ink, Color outline)
    {
        button.AddThemeColorOverride("font_outline_color", outline);
        button.AddThemeConstantOverride("outline_size", 2);
        button.AddThemeColorOverride("font_color", ink);
        button.AddThemeColorOverride("icon_normal_color", ink);

        foreach (string state in new[]
        {
            "hover", "pressed", "focus", "hover_pressed"
        })
        {
            button.AddThemeColorOverride($"font_{state}_color", ink);
            button.AddThemeColorOverride($"icon_{state}_color", ink);
        }

        return AddFeedback(button, fill, 1.25f, 1.05f);
    }

    internal static ColorRect AddFeedback(Button button, ShaderMaterial fill, float highlight, float scale)
    {
        var art = new ColorRect
        {
            Material = fill,
            MouseFilter = MouseFilterEnum.Ignore,
            ShowBehindParent = true,
            PivotOffsetRatio = Vector2.One / 2
        };

        button.AddChild(art);
        art.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        button.MouseEntered += Refresh;
        button.MouseExited += Refresh;
        button.FocusEntered += Refresh;
        button.FocusExited += Refresh;
        button.ButtonDown += Refresh;
        button.ButtonUp += Refresh;

        return art;

        void Refresh()
        {
            bool highlighted = !button.Disabled && (button.IsHovered() || button.HasFocus());
            float brightness = button.IsPressed() ? .8f : highlighted ? highlight : 1;
            art.Modulate = new Color(brightness, brightness, brightness);

            if (scale != 1)
                art.Scale = highlighted ? Vector2.One * scale : Vector2.One;
        }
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

        if (_state.Active != next.Active)
        {
            _back.Icon = RosterBars.Icon(next.Active ? "close" : "return", "roster");
            _actionArt.Material = next.Active ? _disabled : _gold;
            _action.AddThemeConstantOverride("outline_size", next.Active ? 0 : 2);
        }

        if (_state.Phase != next.Phase)
            _backArt.Material = next.Phase == TransferPhase.Cancelling ? _disabled : _blue;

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
        _detail.Visible = next.Message.Length > 0;
        _progress.Visible = next.Active;
        _progress.Indeterminate = next.Percent < 0;
        _progress.Value = Math.Max(next.Percent, 0);

        if (!next.Active)
        {
            _action.Icon = next.Phase == TransferPhase.Available ? _downloadIcon : _checkIcon;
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