using Godot;

public partial class CampusScreen
{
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
            Size = new(1280, 96),
            Color = Colors.Black,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _scheduledBottomBar = new ColorRect
        {
            Name = "BottomBar",
            Size = new(1280, 96),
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
        AddScheduledChrome("CaptionBand", "sp_06_01_02.tga", new(
            0,
            624,
            1280,
            96));
        AddScheduledChrome("SpeakerPlate", "sp_06_01_01.tga", new(
            0,
            592,
            320,
            32));
        // 43A310 moves the global weekday from x320 to x0 for scheduled periods.
        _scheduledWeekday = new TextureRect
        {
            Name = "Weekday",
            Texture = Assets.Instance.Texture($"sp_06_02_{(int)_details.Weekday:00}.tga"),
            Size = new(32, 32),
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
        float step = (float)(delta * 1000) * (1f / 17f) * 0.08f;
        _scheduledViewBlend = Mathf.Clamp(_scheduledViewBlend + (_scheduledView ? step : -step), 0, 1);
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

        _scheduledTopBar!.Position = new(0, 96 * _scheduledViewBlend - 96);
        _scheduledBottomBar!.Position = new(0, 720 - 96 * _scheduledViewBlend);
        _scheduledDim!.Color = new Color(
            0,
            0,
            25f / 255,
            0.6f * _scheduledViewBlend);
        bool revealed = _scheduledView && _scheduledViewBlend == 1;
        // 4F1850 draws the ADV view only at the inner transition endpoint.
        _scheduledChrome!.Visible = revealed;
        if (_scheduledEffort is { } effort)
        {
            effort.Modulate = new Color(
                1,
                1,
                1,
                revealed ? 1 : 0);
        }
    }

    private void AddScheduledChrome(string name, string texture, Rect2 bounds)
    {
        _scheduledChrome!.AddChild(new TextureRect
        {
            Name = name,
            Texture = Assets.Instance.Texture(texture),
            Position = bounds.Position,
            Size = bounds.Size,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore,
        });
    }
}
