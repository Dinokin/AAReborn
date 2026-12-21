using Godot;

namespace AAReborn.Ui;

internal sealed partial class NotificationLog : VBoxContainer
{
    private const int MaximumVisibleNotices = 5;
    private const int FontSize = 20;
    private const int FadeWidth = 48;
    private const int GradientWidth = 256;
    private const int AccentWidth = 4;
    private const int RowGap = 5;
    private const ulong NoticeDurationMilliseconds = 8000;
    private const float HorizontalAnchor = .03f;
    private const float VerticalAnchor = .75f;
    private const float MaximumWidthRatio = .75f;
    private static readonly Color Regular = new("ffcf80");
    private static readonly Color Important = new("ff967e");

    private readonly StyleBoxTexture _background = new()
    {
        ContentMarginLeft = 14,
        ContentMarginRight = FadeWidth,
        TextureMarginRight = FadeWidth,
        ContentMarginTop = 5,
        ContentMarginBottom = 5,
        Texture = new GradientTexture2D
        {
            Width = GradientWidth,
            Height = 1,
            FillTo = Vector2.Right,
            Gradient = new Gradient
            {
                Offsets = [0, 1f - (float)FadeWidth / GradientWidth, 1],
                Colors = [new Color("071d48ed"), new Color("0b2653c9"), new Color("0b265300")]
            }
        }
    };

    private ulong _oldestNoticeStartedAt;

    internal NotificationLog()
    {
        Name = "Notifications";
        MouseFilter = MouseFilterEnum.Ignore;
        Alignment = AlignmentMode.End;
        GrowVertical = GrowDirection.Begin;
        AddThemeConstantOverride("separation", RowGap);
    }

    public override void _Ready()
    {
        SetAnchorAndOffset(Side.Right, HorizontalAnchor + MaximumWidthRatio, 0);
        SetAnchorAndOffset(Side.Left, HorizontalAnchor, 0);
        SetAnchorAndOffset(Side.Top, 0, 0);
        SetAnchorAndOffset(Side.Bottom, VerticalAnchor, 0);
        Resized += FitNotices;
        SetProcess(false);
    }

    public override void _Process(double delta)
    {
        ulong now = Time.GetTicksMsec();

        if (now - _oldestNoticeStartedAt <= NoticeDurationMilliseconds)
            return;

        RemoveNotice(GetChild(0));
        _oldestNoticeStartedAt = now;

        if (GetChildCount() == 0)
            SetProcess(false);
    }

    internal void ShowNotice(string message)
    {
        ShowNotice(message, false);
    }

    internal void ShowNotice(string message, bool important)
    {
        if (GetChildCount() == 0)
        {
            _oldestNoticeStartedAt = Time.GetTicksMsec();
            SetProcess(true);
        }

        if (GetChildCount() == MaximumVisibleNotices)
            RemoveNotice(GetChild(0));

        Color accent = important ? Important : Regular;

        var notice = new Label
        {
            Text = message,
            MouseFilter = MouseFilterEnum.Ignore,
            AccessibilityLive = important ? AccessibilityServer.AccessibilityLiveMode.Assertive : AccessibilityServer.AccessibilityLiveMode.Polite
        };

        notice.AddThemeStyleboxOverride("normal", _background);
        notice.AddThemeFontSizeOverride("font_size", FontSize);
        notice.AddThemeColorOverride("font_color", accent);
        notice.AddThemeColorOverride("font_shadow_color", new Color("04112f"));
        notice.AddThemeConstantOverride("shadow_offset_y", 1);

        var stripe = new ColorRect
        {
            Color = accent,
            MouseFilter = MouseFilterEnum.Ignore
        };

        notice.AddChild(stripe);
        stripe.SetAnchorsAndOffsetsPreset(LayoutPreset.LeftWide);
        stripe.OffsetRight = AccentWidth;
        AddChild(notice);
        FitNotice(notice);
    }

    private void FitNotices()
    {
        for (var index = 0; index < GetChildCount(); index++)
            FitNotice(GetChild<Label>(index));
    }

    private void FitNotice(Label notice)
    {
        notice.AutowrapMode = TextServer.AutowrapMode.Off;
        bool wrap = notice.GetMinimumSize().X > Size.X;
        notice.SizeFlagsHorizontal = wrap ? SizeFlags.Fill : SizeFlags.ShrinkBegin;

        if (wrap)
            notice.AutowrapMode = TextServer.AutowrapMode.WordSmart;
    }

    private void RemoveNotice(Node notice)
    {
        RemoveChild(notice);
        notice.QueueFree();
    }
}