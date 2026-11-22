using Godot;

internal sealed partial class NotificationLog : VBoxContainer
{
    private const int MaximumVisibleNotices = 3;
    private const int NoticeFontSize = 14;
    private const int NoticeSpacing = 3;
    private const float NoticeWidth = 500;
    private const float NoticeHorizontalPadding = 6;
    private const float NoticeVerticalPadding = 2;
    private const double NoticeDuration = 4.5;
    private const double NoticeFadeDuration = 0.35;
    private static readonly Vector2 NoticePosition = new(8, 40);

    private readonly StyleBoxFlat _backdrop = new()
    {
        BgColor = new(0.035f, 0.05f, 0.12f, 0.82f),
        ContentMarginLeft = NoticeHorizontalPadding,
        ContentMarginRight = NoticeHorizontalPadding,
        ContentMarginTop = NoticeVerticalPadding,
        ContentMarginBottom = NoticeVerticalPadding,
    };

    internal NotificationLog()
    {
        Name = "Notifications";
        Position = NoticePosition;
        MouseFilter = MouseFilterEnum.Ignore;
        AddThemeConstantOverride("separation", NoticeSpacing);
    }

    internal void ShowNotice(string message)
    {
        ShowNotice(message, important: false);
    }

    internal void ShowNotice(string message, bool important)
    {
        if (GetChildCount() >= MaximumVisibleNotices)
            RemoveNotice(GetChild(0));

        float textWidth = Mathf.Ceil(GetThemeFont("font").GetStringSize(message, fontSize: NoticeFontSize).X);
        var notice = new Label
        {
            Text = message,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new(Mathf.Min(NoticeWidth, textWidth + NoticeHorizontalPadding * 2), 0),
            SizeFlagsHorizontal = SizeFlags.ShrinkBegin,
            MouseFilter = MouseFilterEnum.Ignore,
            AccessibilityLive = important ? AccessibilityServer.AccessibilityLiveMode.Assertive : AccessibilityServer.AccessibilityLiveMode.Polite,
        };
        notice.AddThemeFontSizeOverride("font_size", NoticeFontSize);
        notice.AddThemeColorOverride("font_color", important ? Colors.OrangeRed : Colors.White);
        notice.AddThemeStyleboxOverride("normal", _backdrop);
        AddChild(notice);

        var lifetime = notice.CreateTween().SetIgnoreTimeScale(true);
        lifetime.TweenInterval(NoticeDuration);
        lifetime.TweenProperty(notice, "modulate:a", 0.0, NoticeFadeDuration);
        lifetime.TweenCallback(Callable.From(notice.QueueFree));
    }

    internal void Clear()
    {
        foreach (var notice in GetChildren())
            RemoveNotice(notice);
    }

    private void RemoveNotice(Node notice)
    {
        RemoveChild(notice);
        notice.QueueFree();
    }
}
