using AAReborn.AssetLoading;
using Godot;
using static AAReborn.Ui.UiStyle;

namespace AAReborn.Ui.Campus;

internal abstract partial class CampusPicker : FormScreen
{
    private const int Columns = 2;
    private const int RowPitch = 62;
    private const int Top = 68;
    private readonly ButtonGroup _group = new();
    private int _columnPitch;
    private Panel _panel = null!;

    protected Panel BuildPicker(string title, int count, int columnPitch, int bottom)
    {
        ApplyControlTheme();

        foreach (string state in new[]
        {
            "normal",
            "hover",
            "pressed"
        })
        {
            var style = (StyleBoxFlat)Theme.GetStylebox(state, "Button");
            style.ContentMarginLeft = style.ContentMarginRight = 12;
        }

        _columnPitch = columnPitch;

        var shade = new ColorRect
        {
            Color = Assets.Instance.Appearance.Header with
            {
                A = .48f
            }
        };

        AddChild(shade);
        shade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        int width = Columns * columnPitch + 24;
        int height = Top + (count + Columns - 1) / Columns * RowPitch + bottom;
        _panel = Card(this, title, new Rect2((1280 - width) / 2, (720 - height) / 2, width, height));
        UiLayout.Anchor(_panel, LayoutPreset.Center);

        var close = new Button
        {
            Name = "Close",
            AccessibilityName = TextFor("common.close", "Close"),
            Icon = GD.Load<Texture2D>("res://game/textures/svgs/close_2.svg"),
            IconAlignment = HorizontalAlignment.Center,
            ExpandIcon = true
        };

        close.AddThemeConstantOverride("icon_max_width", 22);
        Place(_panel, close, new Rect2(width - 50, 7, 40, 40));
        ApplyButtonStyle(close, ButtonTheme(Primary, 20), Gloss(close.Size, 20));
        close.Pressed += Back;

        return _panel;
    }

    protected Button AddOption(int index, string name, string caption, Texture2D icon)
    {
        var button = new Button
        {
            Name = name,
            Text = caption,
            AccessibilityName = caption,
            Icon = icon,
            ExpandIcon = true,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            ToggleMode = true,
            ButtonGroup = _group,
            Alignment = HorizontalAlignment.Left
        };

        button.AddThemeConstantOverride("icon_max_width", 40);
        button.AddThemeConstantOverride("h_separation", 10);
        Place(_panel, button, new Rect2(16 + index % Columns * _columnPitch, Top + index / Columns * RowPitch, _columnPitch - 8, RowPitch - 8));

        return button;
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (!MenuShortcuts.IsQuitShortcut(input))
            base._UnhandledInput(input);
    }
}