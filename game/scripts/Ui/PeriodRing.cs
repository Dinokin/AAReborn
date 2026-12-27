using Godot;

namespace AAReborn.Ui;

internal sealed partial class PeriodRing : Control
{
    private const int Diameter = 30;
    private const float Radius = Diameter / 2f;
    private const float TrackRadius = 13;
    private const float TrackWidth = 2.5f;
    private const int FullArcSegments = 63;
    private static readonly Vector2 Center = new(Radius, Radius);
    private static readonly Color Background = new("081937");
    private static readonly Color Track = new("405275");
    private static int? _cursorHue;

    public PeriodRing()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        Size = Vector2.One * Diameter;
    }

    internal static int? CursorHue
    {
        set
        {
            if (_cursorHue == value)
                return;

            _cursorHue = value;
            HueChanged?.Invoke();
        }
    }

    private static event Action? HueChanged;

    public override void _EnterTree()
    {
        HueChanged += QueueRedraw;
    }

    public override void _ExitTree()
    {
        HueChanged -= QueueRedraw;
    }

    public override void _Draw()
    {
        DrawCircle(Center, Radius, Background, antialiased: true);

        if (_cursorHue is not { } hue)
            return;

        DrawCircle(Center, TrackRadius, Track, false, TrackWidth, true);

        if (hue == 0)
            return;

        const float start = -Mathf.Pi / 2;
        float remaining = (float)hue / PeriodCursor.MaximumHue;
        int points = Mathf.CeilToInt(FullArcSegments * remaining) + 1;
        DrawArc(Center, TrackRadius, start, start + Mathf.Tau * remaining, points, Color.FromHsv(hue / PeriodCursor.DegreesPerTurn, 1, 1), TrackWidth, true);
    }
}