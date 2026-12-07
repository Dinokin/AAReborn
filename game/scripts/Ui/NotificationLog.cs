using Godot;

namespace AAReborn.Ui;

internal sealed partial class NotificationLog : Control
{
    private const int MaximumVisibleNotices = 5;
    // GDI resolves AA2U's 24 px font cell at weight 800 to Arial Bold with a 20 px em.
    private const int FontSize = 20;
    private const int FontWeight = 700;
    private const int LineHeight = 29;
    private const int OutlineSize = 8; // A 2 px stroke in Godot's quarter-pixel outline units.
    private const ulong NoticeDurationMilliseconds = 8000;
    private const float HorizontalAnchor = 0.02f;
    private const float VerticalAnchor = 0.75f;

    private readonly LabelSettings _regularText;
    private readonly LabelSettings _importantText;
    private ulong _oldestNoticeStartedAt;

    internal NotificationLog()
    {
        Name = "Notifications";
        MouseFilter = MouseFilterEnum.Ignore;

        var font = new SystemFont
        {
            FontNames = ["Arial", "Liberation Sans", "Arimo"],
            FontWeight = FontWeight,
        };
        _regularText = CreateTextStyle(font, new Color("ffbe64"));
        _importantText = CreateTextStyle(font, new Color("ff4619"));
    }

    public override void _Ready()
    {
        SetAnchorAndOffset(Side.Right, HorizontalAnchor, 0);
        SetAnchorAndOffset(Side.Left, HorizontalAnchor, 0);
        SetAnchorAndOffset(Side.Bottom, VerticalAnchor, 0);
        SetAnchorAndOffset(Side.Top, VerticalAnchor, 0);
        GetViewport().SizeChanged += UpdateScale;
        UpdateScale();
        SetProcess(false);
    }

    public override void _ExitTree()
    {
        GetViewport().SizeChanged -= UpdateScale;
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

        ArrangeNotices();
    }

    internal void ShowNotice(string message)
    {
        ShowNotice(message, important: false);
    }

    internal void ShowNoticeIfAbsent(string message)
    {
        int noticeCount = GetChildCount();
        for (int index = 0; index < noticeCount; index++)
        {
            if (GetChild<Label>(index).Text == message)
                return;
        }

        ShowNotice(message);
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

        var notice = new Label
        {
            Text = message,
            LabelSettings = important ? _importantText : _regularText,
            MouseFilter = MouseFilterEnum.Ignore,
            AccessibilityLive = important ? AccessibilityServer.AccessibilityLiveMode.Assertive : AccessibilityServer.AccessibilityLiveMode.Polite,
        };
        AddChild(notice);
        ArrangeNotices();
    }

    private void UpdateScale()
    {
        // AA2U sizes its text in render pixels.
        Scale = Vector2.One / GetViewport().GetStretchTransform().Scale;
    }

    private void ArrangeNotices()
    {
        int noticeCount = GetChildCount();
        for (int index = 0; index < noticeCount; index++)
            GetChild<Label>(index).Position = new(0, (index + 1 - noticeCount) * LineHeight);
    }

    private void RemoveNotice(Node notice)
    {
        RemoveChild(notice);
        notice.QueueFree();
    }

    private static LabelSettings CreateTextStyle(Font font, Color color)
    {
        return new()
        {
            Font = font,
            FontSize = FontSize,
            FontColor = color,
            OutlineColor = Colors.Black,
            OutlineSize = OutlineSize,
        };
    }
}
