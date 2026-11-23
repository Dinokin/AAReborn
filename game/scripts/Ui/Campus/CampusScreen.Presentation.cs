using Godot;
using AAReborn.AssetLoading;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private const int ScheduledBarHeight = 96;
    private const int ScheduledViewHeight = 720;
    private const float ScheduledBlueChannel = 25f / 255;
    private const float ScheduledDimOpacity = 0.6f;
    private static readonly Vector2 ScheduledBarSize = new(1280, ScheduledBarHeight);
    private static readonly Vector2 ScheduledWeekdaySize = new(32, 32);
    private Control? _scheduledPresentation;
    private Control? _scheduledChrome;
    private ColorRect? _scheduledTopBar;
    private ColorRect? _scheduledBottomBar;
    private ColorRect? _scheduledDim;
    private TextureRect? _scheduledWeekday;
    private bool _scheduledView;
    private float _scheduledViewBlend;

    private void SetScheduledPresentation(bool active)
    {
        _scheduledView = active;
        // 448E20 hides actor models; 448D50 restores only the selected room.
        // Keep the room viewport/camera full-size beneath the ADV overlays.
        if (_room.ActorRoot is { } actors)
        {
            actors.Visible = !active;
        }

        _hud.Visible = !active;
        if (active && _scheduledPresentation is null)
        {
            CreateScheduledPresentation();
        }

        if (_scheduledWeekday is { } weekday)
        {
            weekday.Visible = active;
        }

        UpdateScheduledPresentation();
    }

    private void CreateScheduledPresentation()
    {
        _scheduledPresentation = new Control
        {
            // Effort controls are later siblings; block free-time room hover
            // and clicks underneath this view while those controls stay live.
            Name = "ScheduledPresentation",
            MouseFilter = MouseFilterEnum.Stop,
        };
        AddChild(_scheduledPresentation);
        _scheduledPresentation.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        // 4F1F00 / 4F1850: black masks first, then the full-screen blue dim.
        // The dim over black produces the original (0,0,15) stable top band.
        _scheduledTopBar = new ColorRect
        {
            Name = "TopBar",
            Size = ScheduledBarSize,
            Color = Colors.Black,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _scheduledBottomBar = new ColorRect
        {
            Name = "BottomBar",
            Size = ScheduledBarSize,
            Color = Colors.Black,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _scheduledDim = new ColorRect
        {
            Name = "RoomDim",
            Color = Colors.Transparent,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _scheduledPresentation.AddChild(_scheduledTopBar);
        _scheduledPresentation.AddChild(_scheduledBottomBar);
        _scheduledPresentation.AddChild(_scheduledDim);
        _scheduledDim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _scheduledChrome = new Control
        {
            Name = "DialogueChrome",
            MouseFilter = MouseFilterEnum.Ignore
        };
        _scheduledPresentation.AddChild(_scheduledChrome);
        _scheduledChrome.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddScheduledChrome("CaptionBand", "sp_06_01_02.tga", ActivityCaptionBounds);
        AddScheduledChrome("SpeakerPlate", "sp_06_01_01.tga", ActivitySpeakerBounds);
        // 43A310 moves the global weekday from x320 to x0 for scheduled periods.
        string weekdayArt = $"sp_06_02_{(int)_details.Weekday:00}.tga";
        _scheduledWeekday = new TextureRect
        {
            Name = "Weekday",
            Texture = Assets.Instance.Texture(weekdayArt),
            Size = ScheduledWeekdaySize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _scheduledPresentation.AddChild(_scheduledWeekday);
    }

    private void TickScheduledPresentation(double delta)
    {
        if (_scheduledPresentation is null)
        {
            return;
        }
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
            var presentation = _scheduledPresentation;
            presentation.Hide();
            RemoveChild(presentation);
            presentation.QueueFree();
            _scheduledPresentation = null;
            _scheduledChrome = null;
            _scheduledTopBar = _scheduledBottomBar = _scheduledDim = null;
            _scheduledWeekday = null;
        }
    }

    private void UpdateScheduledPresentation()
    {
        if (_scheduledPresentation is null)
        {
            return;
        }

        var topBar = _scheduledTopBar!;
        float top = ScheduledBarHeight * _scheduledViewBlend - ScheduledBarHeight;
        topBar.Position = new(0, top);
        var bottomBar = _scheduledBottomBar!;
        float bottom = ScheduledViewHeight - ScheduledBarHeight * _scheduledViewBlend;
        bottomBar.Position = new(0, bottom);
        var dim = _scheduledDim!;
        float opacity = ScheduledDimOpacity * _scheduledViewBlend;
        dim.Color = new Color(
            0,
            0,
            ScheduledBlueChannel,
            opacity);
        bool revealed = _scheduledView && _scheduledViewBlend == 1;
        // 4F1850 draws the ADV view only at the inner transition endpoint.
        _scheduledChrome!.Visible = revealed;
        if (_scheduledEffort is { } effort)
        {
            float effortOpacity = revealed ? 1 : 0;
            effort.Modulate = new Color(
                1,
                1,
                1,
                effortOpacity);
        }
    }

    private void AddScheduledChrome(string name, string texture, Rect2 bounds)
    {
        var chrome = _scheduledChrome!;
        var panel = new TextureRect
        {
            Name = name,
            Texture = Assets.Instance.Texture(texture),
            Position = bounds.Position,
            Size = bounds.Size,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        chrome.AddChild(panel);
    }
}
