using Godot;

namespace AAReborn.Ui;

internal static class ButtonHighlight
{
    internal static void Bind(BaseButton button, CanvasItem highlight)
    {
        // Godot redraws when focus visibility changes, even if the focus owner stays the same.
        button.Draw += Refresh;
        Refresh();

        void Refresh()
        {
            highlight.Visible = !button.Disabled && (button.IsHovered() || button.HasFocus(ignoreHiddenFocus: true));
        }
    }
}
