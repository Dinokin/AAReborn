using AAReborn.AssetLoading;
using Godot;
using static AAReborn.Ui.UiStyle;

namespace AAReborn.Ui;

public abstract partial class FormScreen : Control
{
    protected static readonly Color Ink = new("132d54");
    protected static readonly Color Muted = new("50719b");
    protected static readonly Color Gold = new("ffcb43");
    protected static readonly Color Edge = new("a2c5ed");
    private FontVariation _bold = null!;
    protected Color Primary => Assets.Instance.Appearance.Primary;
    protected Color Selection => Assets.Instance.Appearance.Selection;

    public event Action? Closed;

    protected static string TextFor(string key, string fallback) => Assets.Instance.Strings.Get(key, fallback);

    protected static Button Command(Control parent, string name, string text, Rect2 bounds)
    {
        var button = new Button
        {
            Name = name,
            Text = text,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };

        button.AddThemeFontSizeOverride("font_size", 16);
        Place(parent, button, bounds);

        return button;
    }

    protected void ApplyControlTheme()
    {
        _bold = new FontVariation
        {
            BaseFont = GetThemeDefaultFont(),
            VariationEmbolden = 1.1f
        };

        Theme = new Theme
        {
            DefaultFontSize = 17
        };

        Theme.SetStylebox("normal", "Button", Box(new Color("f6fbff"), 10, Edge));
        Theme.SetStylebox("hover", "Button", Box(Primary.Lightened(.85f), 10, Primary));
        Theme.SetStylebox("pressed", "Button", Box(Primary.Lightened(.8f), 10, UiAppearance.Highlight));
        Theme.SetStylebox("hover_pressed", "Button", Theme.GetStylebox("pressed", "Button"));
        Theme.SetStylebox("disabled", "Button", Box(new Color("ccd9ea"), 10, Edge));
        Theme.SetStylebox("focus", "Button", Box(Colors.Transparent, 10, UiAppearance.Highlight));
        Theme.SetFont("font", "Button", _bold);
        Theme.SetColor("font_color", "Button", Ink);
        Theme.SetColor("font_hover_color", "Button", Ink);
        Theme.SetColor("font_focus_color", "Button", Ink);
        Theme.SetColor("font_pressed_color", "Button", Ink);
        Theme.SetColor("font_hover_pressed_color", "Button", Ink);
        Theme.SetColor("font_disabled_color", "Button", new Color("354e70"));
    }

    protected Panel Card(Control parent, string title, Rect2 bounds)
    {
        var panel = new Panel();
        StyleBoxFlat paper = Box(new Color("f4f9fffa"), 13, Colors.White);
        paper.ShadowColor = new Color("081f48aa");
        paper.ShadowSize = 12;
        panel.AddThemeStyleboxOverride("panel", paper);
        Place(parent, panel, bounds);
        StyleBoxFlat bar = Box(Primary.Darkened(.24f), 11);
        bar.CornerRadiusBottomLeft = bar.CornerRadiusBottomRight = 0;
        var band = new Panel();
        band.AddThemeStyleboxOverride("panel", bar);
        Place(panel, band, new Rect2(2, 2, bounds.Size.X - 4, 52));

        if (title.Length > 0)
        {
            Caption(panel, "✦", new Rect2(24, 0, 26, 54), 21).AddThemeColorOverride("font_color", Gold);
            Caption(panel, title, new Rect2(54, 0, bounds.Size.X - 78, 54), 19).AddThemeColorOverride("font_color", Colors.White);
        }

        return panel;
    }

    protected Label Caption(Control parent, string text, Rect2 bounds, int size = 17)
    {
        var label = new Label
        {
            Text = text,
            VerticalAlignment = VerticalAlignment.Center,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            MouseFilter = MouseFilterEnum.Ignore
        };

        label.AddThemeFontOverride("font", _bold);
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", Ink);
        Place(parent, label, bounds);

        return label;
    }

    protected LineEdit Field(Control parent, string caption, Rect2 bounds, int limit)
    {
        var field = new LineEdit
        {
            AccessibilityName = caption,
            MaxLength = limit,
            MouseDefaultCursorShape = CursorShape.Arrow
        };

        StyleBoxFlat input = Box(Colors.White, 8, Edge);
        input.ContentMarginLeft = input.ContentMarginRight = 15;
        field.AddThemeStyleboxOverride("normal", input);
        field.AddThemeStyleboxOverride("focus", Box(Colors.Transparent, 8, Primary));
        field.AddThemeColorOverride("font_color", Ink);
        field.AddThemeColorOverride("caret_color", Ink);
        field.AddThemeColorOverride("selection_color", Primary.Darkened(.26f));
        field.AddThemeFontSizeOverride("font_size", 21);
        Place(parent, field, bounds);

        return field;
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (!input.IsActionPressed("ui_cancel"))
            return;

        GetViewport().SetInputAsHandled();
        Back();
    }

    public virtual void Back()
    {
        Closed?.Invoke();
    }
}