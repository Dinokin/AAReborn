using Godot;

namespace AAReborn.Ui.Campus;

internal partial class SubtitlePlate : Control
{
    private const int FontSize = 15;
    private const int HorizontalPadding = 9;
    private const int VerticalPadding = 6;
    private const float CornerRadius = 10;
    private const float QuarterTurn = Mathf.Pi / 2;
    private const int CornerSegments = 4;
    private const int CornerPoints = CornerSegments + 1;
    private const int PointerPoints = 3;
    private const float MinimumTextWidth = 1;
    private const float PointerHalfWidth = 7;
    private const float PointerCornerGap = 1;
    internal const float PointerHeight = 9;
    private static readonly Color BackingColor = new(0.07f, 0.075f, 0.085f, 0.50f);

    private readonly Label _label = new()
    {
        Name = "Text",
        AutowrapMode = TextServer.AutowrapMode.WordSmart,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Position = new Vector2(HorizontalPadding, VerticalPadding),
        MouseFilter = MouseFilterEnum.Ignore
    };

    private Vector2 _pointerTarget;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        _label.AddThemeFontSizeOverride("font_size", FontSize);
        _label.AddThemeColorOverride("font_color", new Color("fff8ed"));
        AddChild(_label);
    }

    internal void SetCaption(string text, float maximumWidth)
    {
        Font font = _label.GetThemeFont("font");
        float naturalWidth = Mathf.Ceil(font.GetStringSize(text, fontSize: FontSize).X);
        float textWidth = Mathf.Min(naturalWidth, Mathf.Max(MinimumTextWidth, maximumWidth - 2 * HorizontalPadding));

        // Set the wrap width before measuring the label's height.
        _label.Size = new Vector2(textWidth, 0);
        _label.Text = text;
        _label.Size = new Vector2(textWidth, Mathf.Ceil(_label.GetMinimumSize().Y));
        Size = _label.Size + new Vector2(2 * HorizontalPadding, 2 * VerticalPadding);
        QueueRedraw();
    }

    internal void AimPointer(Vector2 target)
    {
        if (_pointerTarget.IsEqualApprox(target))
            return;

        _pointerTarget = target;
        QueueRedraw();
    }

    public override void _Draw()
    {
        Vector2 size = Size;
        Span<Vector2> outline = stackalloc Vector2[4 * CornerPoints + PointerPoints];
        var count = 0;
        AddCorner(outline, new Vector2(size.X - CornerRadius, CornerRadius), -QuarterTurn);
        AddCorner(outline, size - new Vector2(CornerRadius, CornerRadius), 0);

        if (_pointerTarget.Y > size.Y)
        {
            float halfWidth = Mathf.Min(PointerHalfWidth, size.X * 0.5f - CornerRadius - PointerCornerGap);
            float inset = CornerRadius + PointerCornerGap + halfWidth;
            float center = Mathf.Clamp(_pointerTarget.X, inset, size.X - inset);
            float tipX = Mathf.Clamp(_pointerTarget.X, center - PointerHeight, center + PointerHeight);
            float tipY = Mathf.Min(_pointerTarget.Y, size.Y + PointerHeight);
            outline[count++] = new Vector2(center + halfWidth, size.Y);
            outline[count++] = new Vector2(tipX, tipY);
            outline[count++] = new Vector2(center - halfWidth, size.Y);
        }

        AddCorner(outline, new Vector2(CornerRadius, size.Y - CornerRadius), QuarterTurn);
        AddCorner(outline, new Vector2(CornerRadius, CornerRadius), Mathf.Pi);
        // One outline keeps the pointer and backing joined through fractional canvas movement.
        DrawColoredPolygon(outline[..count], BackingColor, [], null);

        void AddCorner(Span<Vector2> points, Vector2 center, float startAngle)
        {
            for (var segment = 0; segment <= CornerSegments; segment++)
                points[count++] = center + Vector2.FromAngle(startAngle + QuarterTurn * segment / CornerSegments) * CornerRadius;
        }
    }
}