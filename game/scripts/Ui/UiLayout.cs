using AAReborn.Rendering.Rooms;
using Godot;

namespace AAReborn.Ui;

internal static class UiLayout
{
    internal static Vector2 Frame => RoomArtwork.Frame;

    internal static ControlInsets GameplayInsets(Window window, int desktopInset = 12)
    {
        if (!OS.HasFeature("mobile"))
            return new ControlInsets(desktopInset, desktopInset, desktopInset, desktopInset);

        const int side = 40;
        const int vertical = 28;
        Rect2I safe = DisplayServer.GetDisplaySafeArea();
        Vector2I farEdge = DisplayServer.ScreenGetSize() - safe.End;
        Vector2 scale = window.GetStretchTransform().Scale;
        Vector2 minimum = new(side, vertical);
        Vector2 start = (safe.Position / scale).Ceil().Max(minimum);
        Vector2 end = (farEdge / scale).Ceil().Max(minimum);

        return new ControlInsets(start.X, start.Y, end.X, end.Y);
    }

    internal static void CenterFrame(Control control)
    {
        control.Size = Frame;
        control.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.Center, Control.LayoutPresetMode.KeepSize);
    }

    // Convert authored coordinates to margins from the chosen anchors, even when opened in a larger window.
    internal static void Anchor(Control control, Control.LayoutPreset preset)
    {
        control.SetAnchorsPreset(preset, true);
        control.OffsetLeft -= Frame.X * control.AnchorLeft;
        control.OffsetTop -= Frame.Y * control.AnchorTop;
        control.OffsetRight -= Frame.X * control.AnchorRight;
        control.OffsetBottom -= Frame.Y * control.AnchorBottom;
    }

    internal readonly record struct ControlInsets(float Left, float Top, float Right, float Bottom);
}