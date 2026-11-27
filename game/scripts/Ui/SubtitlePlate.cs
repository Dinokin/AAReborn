using Godot;

namespace AAReborn.Ui;

internal partial class SubtitlePlate : Control
{
    private const int FontSize = 15;
    private const int HorizontalPadding = 9;
    private const int VerticalPadding = 6;
    private const float CornerRadius = 10;
    private const float QuarterTurn = Mathf.Pi / 2;
    private const int CornerSegments = 4;
    private const float MinimumTextWidth = 1;
    private const float PointerHalfWidth = 7;
    private const float PointerCornerGap = 1;
    internal const float PointerHeight = 9;
    private static readonly Color BackingColor = new(0.07f, 0.075f, 0.085f, 0.50f);

    private Vector2 _pointerTarget;

    private readonly Label _label = new()
    {
        Name = "Text",
        AutowrapMode = TextServer.AutowrapMode.WordSmart,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Position = new(HorizontalPadding, VerticalPadding),
        MouseFilter = MouseFilterEnum.Ignore
    };

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        _label.AddThemeFontSizeOverride("font_size", FontSize);
        _label.AddThemeColorOverride("font_color", new Color("fff8ed"));
        AddChild(_label);
    }

    internal void SetCaption(string text, float maximumWidth)
    {
        var font = _label.GetThemeFont("font");
        float naturalWidth = Mathf.Ceil(font.GetStringSize(text, fontSize: FontSize).X);
        float textWidth = Mathf.Min(naturalWidth, Mathf.Max(MinimumTextWidth, maximumWidth - 2 * HorizontalPadding));
        var lineBreaks = TextServer.LineBreakFlag.Mandatory | TextServer.LineBreakFlag.WordBound | TextServer.LineBreakFlag.Adaptive;
        float textHeight = Mathf.Ceil(font.GetMultilineStringSize(text, HorizontalAlignment.Center, textWidth, FontSize, -1, lineBreaks).Y);
        // Fit the label at its measured width before shaping the caption at that width.
        _label.Text = "";
        _label.Size = new(textWidth, textHeight);
        _label.Text = text;
        Size = new(textWidth + 2 * HorizontalPadding, textHeight + 2 * VerticalPadding);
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
        var size = Size;
        var outline = new List<Vector2>();
        AddCorner(new(size.X - CornerRadius, CornerRadius), -QuarterTurn);
        AddCorner(size - new Vector2(CornerRadius, CornerRadius), 0);
        if (_pointerTarget.Y > size.Y)
        {
            float halfWidth = Mathf.Min(PointerHalfWidth, size.X * 0.5f - CornerRadius - PointerCornerGap);
            float inset = CornerRadius + PointerCornerGap + halfWidth;
            float center = Mathf.Clamp(_pointerTarget.X, inset, size.X - inset);
            float tipX = Mathf.Clamp(_pointerTarget.X, center - PointerHeight, center + PointerHeight);
            float tipY = Mathf.Min(_pointerTarget.Y, size.Y + PointerHeight);
            outline.Add(new(center + halfWidth, size.Y));
            outline.Add(new(tipX, tipY));
            outline.Add(new(center - halfWidth, size.Y));
        }

        AddCorner(new(CornerRadius, size.Y - CornerRadius), QuarterTurn);
        AddCorner(new(CornerRadius, CornerRadius), Mathf.Pi);
        // One outline keeps the pointer and backing joined through fractional canvas movement.
        DrawColoredPolygon([.. outline], BackingColor);

        void AddCorner(Vector2 center, float startAngle)
        {
            for (int segment = 0; segment <= CornerSegments; segment++)
                outline.Add(center + Vector2.FromAngle(startAngle + QuarterTurn * segment / CornerSegments) * CornerRadius);
        }
    }

}
