using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

internal enum DecalHandle
{
    None,
    Move,
    Horizontal,
    Vertical,
    Rotate,
    Scale
}

internal sealed partial class SkinDecalGizmo : Control
{
    private const float CenterRadius = 5;
    private const float RingRadius = 25;
    private const float ArrowStart = 30;
    private const float ArrowTip = 46;
    private const float ArrowHead = 6;
    private const float ScaleOffset = 31;
    private const float SquareHalfSize = 4;
    private const float HitPadding = 3;
    private const float StrokeWidth = 2;
    private static readonly Color Outline = new("20292d");
    private static readonly Color HorizontalColor = new("f45054");
    private static readonly Color VerticalColor = new("61d56c");
    private static readonly Color RotationColor = new("85adff");
    private static readonly Color ScaleColor = new("e9aaff");
    private static readonly Rect2 ScaleSquare = new(Vector2.One * (ScaleOffset - SquareHalfSize), Vector2.One * (2 * SquareHalfSize));
    private DecalHandle _highlighted;
    private bool _active;

    public SkinDecalGizmo()
    {
        MouseFilter = MouseFilterEnum.Ignore;
    }

    internal DecalHandle Hit(Vector2 localOffset)
    {
        float radiusSquared = localOffset.LengthSquared();
        if (radiusSquared <= (CenterRadius + HitPadding) * (CenterRadius + HitPadding))
            return DecalHandle.Move;
        if (ScaleSquare.Grow(HitPadding).HasPoint(localOffset))
            return DecalHandle.Scale;
        if (localOffset.X >= ArrowStart - 1 && localOffset.X <= ArrowTip + HitPadding && Mathf.Abs(localOffset.Y) <= ArrowHead)
            return DecalHandle.Horizontal;
        if (-localOffset.Y >= ArrowStart - 1 && -localOffset.Y <= ArrowTip + HitPadding && Mathf.Abs(localOffset.X) <= ArrowHead)
            return DecalHandle.Vertical;
        if (radiusSquared >= (RingRadius - HitPadding) * (RingRadius - HitPadding) && radiusSquared <= (RingRadius + HitPadding) * (RingRadius + HitPadding))
            return DecalHandle.Rotate;

        return DecalHandle.None;
    }

    internal void Highlight(DecalHandle handle, bool active = false)
    {
        if (_highlighted == handle && _active == active)
            return;

        _highlighted = handle;
        _active = active;
        QueueRedraw();
    }

    public override void _Draw()
    {
        // Control resets culling to its zero-size layout rect before each draw.
        RenderingServer.CanvasItemSetCustomRect(GetCanvasItem(), false);
        DrawCircle(Vector2.Zero, RingRadius, Outline, false, StrokeWidth + 2, true);
        DrawCircle(Vector2.Zero, RingRadius, Tint(DecalHandle.Rotate, RotationColor), false, StrokeWidth, true);
        DrawArrow(Vector2.Right, Tint(DecalHandle.Horizontal, HorizontalColor));
        DrawArrow(Vector2.Up, Tint(DecalHandle.Vertical, VerticalColor));
        DrawRect(ScaleSquare.Grow(1), Outline);
        DrawRect(ScaleSquare, Tint(DecalHandle.Scale, ScaleColor));
        DrawCircle(Vector2.Zero, CenterRadius + 1, Outline, antialiased: true);
        DrawCircle(Vector2.Zero, CenterRadius, Tint(DecalHandle.Move, Colors.White), antialiased: true);
    }

    private Color Tint(DecalHandle handle, Color normal)
    {
        if (_highlighted != handle)
            return normal;
        return _active ? ModelRuleGizmo.ActiveColor : ModelRuleGizmo.HoverColor;
    }

    private void DrawArrow(Vector2 direction, Color color)
    {
        var tip = direction * ArrowTip;
        var headBase = direction * (ArrowTip - ArrowHead);
        var wing = direction.Orthogonal() * (ArrowHead - 2);
        var start = direction * ArrowStart;
        DrawLine(start, tip, Outline, StrokeWidth + 2, true);
        DrawLine(headBase - wing, tip, Outline, StrokeWidth + 2, true);
        DrawLine(headBase + wing, tip, Outline, StrokeWidth + 2, true);
        DrawLine(start, tip, color, StrokeWidth, true);
        DrawLine(headBase - wing, tip, color, StrokeWidth, true);
        DrawLine(headBase + wing, tip, color, StrokeWidth, true);
    }
}
