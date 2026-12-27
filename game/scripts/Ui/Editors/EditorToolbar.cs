using Godot;
using static AAReborn.Ui.Editors.EditorTheme;
using static Godot.Control;

namespace AAReborn.Ui.Editors;

internal static class EditorToolbar
{
    internal static HBoxContainer ToolbarRow(Control parent)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", ToolbarGap);
        parent.AddChild(row);

        return row;
    }

    internal static Button ToolbarAction(HBoxContainer row, string label, string icon, Action? pressed = null)
    {
        var button = new Button
        {
            Icon = EditorIcons.Get(icon),
            CustomMinimumSize = Vector2.One * (Mobile && row.GetParent() is PanelContainer ? TouchToolbarButtonSize : ToolbarButtonSize),
            AccessibilityName = label,
            TooltipText = label,
            Flat = true,
            IconAlignment = HorizontalAlignment.Center,
            MouseDefaultCursorShape = CursorShape.PointingHand
        };

        button.AddThemeConstantOverride("icon_max_width", ToolbarIconSize);
        row.AddChild(button);

        if (pressed is not null)
            button.Pressed += pressed.Invoke;

        return button;
    }

    internal static HBoxContainer PhotoRow(Container page, string label)
    {
        var row = new HBoxContainer();
        page.AddChild(row);
        Label caption = Text(row, label);
        caption.CustomMinimumSize = new Vector2(106, EditorRowHeight);
        caption.VerticalAlignment = VerticalAlignment.Center;

        return row;
    }

    internal static Button PhotoAction(Container parent, string label, Action action)
    {
        var button = new Button
        {
            Text = label,
            MouseFilter = MouseFilterEnum.Pass,
            CustomMinimumSize = new Vector2(0, EditorControlHeight)
        };

        parent.AddChild(button);
        button.Pressed += action;

        return button;
    }
}