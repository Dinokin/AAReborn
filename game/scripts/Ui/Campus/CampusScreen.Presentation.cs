using AAReborn.AssetLoading;
using AAReborn.Ui.Menus;
using Godot;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    internal const int CaptionBandHeight = 112;
    private const int ScheduledBarHeight = 48;
    private const float ScheduledDimOpacity = .36f;
    private static readonly Vector2 ScheduledBarSize = new(1280, ScheduledBarHeight);
    private ColorRect? _scheduledBottomBar;
    private ColorRect? _scheduledDim;
    private Control? _scheduledPresentation;
    private TextureRect? _scheduledTime;
    private ColorRect? _scheduledTopBar;
    private bool _scheduledView;
    private float _scheduledViewBlend;

    private void SetScheduledPresentation(bool active)
    {
        _scheduledView = active;

        // 448E20 hides actor models; 448D50 restores only the selected room.
        // Keep the room viewport/camera full-size beneath the ADV overlays.
        if (_room.ActorRoot is { } actors)
            actors.Visible = !active;

        _hud.Visible = !active;

        if (active && _scheduledPresentation is null)
            CreateScheduledPresentation();

        if (active)
            _scheduledTime!.Texture = CampusHud.TimeIcon(Period);

        UpdateScheduledPresentation();
    }

    private void CreateScheduledPresentation()
    {
        _scheduledPresentation = new Control
        {
            // Effort controls are later siblings; block free-time room hover
            // and clicks underneath this view while those controls stay live.
            Name = "ScheduledPresentation", MouseFilter = MouseFilterEnum.Stop
        };

        AddChild(_scheduledPresentation);
        _scheduledPresentation.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Color band = Assets.Instance.Appearance.Header.Darkened(.55f);
        _scheduledTopBar = new ColorRect { Name = "TopBar", Size = ScheduledBarSize, Color = band, MouseFilter = MouseFilterEnum.Ignore };
        _scheduledBottomBar = new ColorRect { Name = "BottomBar", Size = ScheduledBarSize, Color = band, MouseFilter = MouseFilterEnum.Ignore };
        _scheduledDim = new ColorRect { Name = "RoomDim", Color = band, MouseFilter = MouseFilterEnum.Ignore };
        _scheduledPresentation.AddChild(_scheduledDim);
        _scheduledDim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _scheduledPresentation.AddChild(_scheduledTopBar);
        _scheduledPresentation.AddChild(_scheduledBottomBar);
        UiLayout.Anchor(_scheduledTopBar, LayoutPreset.TopWide);
        UiLayout.Anchor(_scheduledBottomBar, LayoutPreset.BottomWide);
        _scheduledTime = _hud.AddWeekday(_scheduledTopBar);
    }

    internal static TextureRect AddCaptionBand(Control panel)
    {
        UiAppearance appearance = Assets.Instance.Appearance;
        Color ink = appearance.Header.Darkened(.55f);
        var gradient = new Gradient { Offsets = [0, .2f, .8f, 1], Colors = [ink.Lerp(appearance.Primary, .43f), ink, ink, ink.Lerp(appearance.Selection, .32f)] };
        var band = new TextureRect { Name = "ResultBand", SelfModulate = new Color(1, 1, 1, .86f), Texture = new GradientTexture2D { Width = 512, Height = 1, Gradient = gradient, FillTo = Vector2.Right }, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, MouseFilter = MouseFilterEnum.Ignore };
        panel.AddChild(band);
        band.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomWide);
        band.OffsetTop = -CaptionBandHeight;

        var separator = new ColorRect { Color = appearance.Primary.Lightened(.65f) with { A = .7f }, MouseFilter = MouseFilterEnum.Ignore };
        band.AddChild(separator);
        separator.SetAnchorsAndOffsetsPreset(LayoutPreset.TopWide);
        separator.OffsetBottom = 2;

        return band;
    }

    private static void AddResultCaption(Control panel, ReadOnlySpan<string> lines)
    {
        const int lineHeight = 32;
        const int maxWidth = 1152;
        panel.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        if (lines.IsEmpty)
            return;

        AddCaptionBand(panel);
        Color ink = Assets.Instance.Appearance.Header.Darkened(.55f);
        Font font = panel.GetThemeDefaultFont();
        var fontSize = 23;

        foreach (string line in lines)
        {
            while (fontSize > 1 && font.GetStringSize(line, fontSize: fontSize).X > maxWidth)
                fontSize--;
        }

        for (var index = 0; index < lines.Length; index++)
        {
            int top = -(CaptionBandHeight + lines.Length * lineHeight) / 2 + index * lineHeight;
            var caption = new Label { Name = $"Line{index}", Text = lines[index], HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
            caption.AddThemeFontSizeOverride("font_size", fontSize);
            caption.AddThemeColorOverride("font_color", Colors.White);
            caption.AddThemeColorOverride("font_outline_color", ink);
            caption.AddThemeConstantOverride("outline_size", 3);
            ClassSetupScreen.Place(panel, caption, new Rect2(-maxWidth / 2, top, maxWidth, lineHeight));
            caption.SetAnchorsPreset(LayoutPreset.CenterBottom, true);
        }
    }

    private void TickScheduledPresentation(double delta)
    {
        if (_scheduledPresentation is null || (_scheduledView && _scheduledViewBlend == 1))
            return;

        // 4F16D0: dt is milliseconds; these are the original float constants.
        // This ~212.5ms inner animation is separate from the 800ms outer reveal.
        const int millisecondsPerSecond = 1000;
        const float referenceFrameMilliseconds = 17f;
        const float presentationBlendStep = 0.08f;
        float step = (float)(delta * millisecondsPerSecond) * (1f / referenceFrameMilliseconds) * presentationBlendStep;
        float requestedBlend = _scheduledViewBlend + (_scheduledView ? step : -step);
        _scheduledViewBlend = Mathf.Clamp(requestedBlend, 0, 1);
        UpdateScheduledPresentation();

        if (!_scheduledView && _scheduledViewBlend == 0)
        {
            Control presentation = _scheduledPresentation;
            presentation.Hide();
            RemoveChild(presentation);
            presentation.QueueFree();
            _scheduledPresentation = null;
            _scheduledTopBar = _scheduledBottomBar = _scheduledDim = null;
            _scheduledTime = null;
        }
    }

    private void UpdateScheduledPresentation()
    {
        if (_scheduledPresentation is null)
            return;

        ColorRect topBar = _scheduledTopBar!;
        float top = ScheduledBarHeight * _scheduledViewBlend - ScheduledBarHeight;
        topBar.Position = new Vector2(0, top);
        ColorRect bottomBar = _scheduledBottomBar!;
        float bottom = _scheduledPresentation.Size.Y - ScheduledBarHeight * _scheduledViewBlend;
        bottomBar.Position = new Vector2(0, bottom);
        ColorRect dim = _scheduledDim!;
        float opacity = ScheduledDimOpacity * _scheduledViewBlend;
        dim.Modulate = new Color(1, 1, 1, opacity);
        bool revealed = _scheduledView && _scheduledViewBlend == 1;

        if (_scheduledEffort is { } effort)
        {
            float effortOpacity = revealed ? 1 : 0;
            effort.Modulate = new Color(1, 1, 1, effortOpacity);
        }
    }
}