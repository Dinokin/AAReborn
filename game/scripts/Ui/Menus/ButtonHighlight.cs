using Godot;

namespace AAReborn.Ui.Menus;

internal static class ButtonHighlight
{
    internal static ColorRect AddFeedback(Button button, ShaderMaterial fill, float highlight, float scale)
    {
        var art = new ColorRect
        {
            Material = fill,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            ShowBehindParent = true,
            PivotOffsetRatio = Vector2.One / 2
        };

        button.AddChild(art);
        art.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        button.MouseEntered += Refresh;
        button.MouseExited += Refresh;
        button.FocusEntered += Refresh;
        button.FocusExited += Refresh;
        button.ButtonDown += Refresh;
        button.ButtonUp += Refresh;

        return art;

        void Refresh()
        {
            bool highlighted = !button.Disabled && (button.IsHovered() || button.HasFocus());
            float brightness = button.IsPressed() ? .8f : highlighted ? highlight : 1;
            art.Modulate = new Color(brightness, brightness, brightness);

            if (scale != 1)
                art.Scale = highlighted ? Vector2.One * scale : Vector2.One;
        }
    }
}