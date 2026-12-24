using AAReborn.AssetLoading;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.ClassSaves;
using Godot;
using Array = Godot.Collections.Array;

namespace AAReborn.Ui.Menus;

public partial class ClassSetupScreen : Control
{
    protected static readonly Color Ink = new("132d54");
    protected static readonly Color Muted = new("50719b");
    protected static readonly Color Gold = new("ffcb43");
    protected static readonly Color Edge = new("a2c5ed");
    private FontVariation _bold = null!;
    private ShaderMaterial _hover = null!;
    private ShaderMaterial _normal = null!;
    protected Button Done { get; private set; } = null!;
    protected TextureButton Cancel { get; private set; } = null!;
    protected Color Primary => Assets.Instance.Appearance.Primary;
    protected Color Selection => Assets.Instance.Appearance.Selection;

    protected static int CompareNatural(Expression comparison, Array inputs, string left, string right)
    {
        if (left == right && !left.StartsWith('.'))
            return 0;

        if (!left.StartsWith('.') && !right.StartsWith('.'))
        {
            ReadOnlySpan<char> leftRemaining = left;
            ReadOnlySpan<char> rightRemaining = right;

            while (!leftRemaining.IsEmpty && !rightRemaining.IsEmpty)
            {
                char first = leftRemaining[0];
                char second = rightRemaining[0];

                if (!char.IsAscii(first) || !char.IsAscii(second) || first == 0 || second == 0)
                    break;

                if (char.IsAsciiDigit(first))
                {
                    if (!char.IsAsciiDigit(second))
                        return -1;

                    int firstLength = DigitCount(leftRemaining);
                    int secondLength = DigitCount(rightRemaining);
                    ReadOnlySpan<char> firstDigits = leftRemaining[..firstLength].TrimStart('0');
                    ReadOnlySpan<char> secondDigits = rightRemaining[..secondLength].TrimStart('0');

                    if (firstDigits.Length != secondDigits.Length)
                        return firstDigits.Length.CompareTo(secondDigits.Length);

                    int digits = firstDigits.SequenceCompareTo(secondDigits);

                    if (digits != 0)
                        return digits;

                    leftRemaining = leftRemaining[firstLength..];
                    rightRemaining = rightRemaining[secondLength..];

                    continue;
                }

                if (char.IsAsciiDigit(second))
                    return 1;

                int order = char.ToUpperInvariant(first).CompareTo(char.ToUpperInvariant(second));

                if (order != 0)
                    return order;

                leftRemaining = leftRemaining[1..];
                rightRemaining = rightRemaining[1..];
            }

            if (leftRemaining.IsEmpty && (rightRemaining.IsEmpty || rightRemaining[0] != 0))
                return rightRemaining.IsEmpty ? 0 : -1;

            if (rightRemaining.IsEmpty && !leftRemaining.IsEmpty && leftRemaining[0] != 0)
                return 1;
        }

        inputs[0] = left;
        inputs[1] = right;

        return comparison.Execute(inputs).AsInt32();

        static int DigitCount(ReadOnlySpan<char> text)
        {
            var length = 1;

            while (length < text.Length && char.IsAsciiDigit(text[length]))
                length++;

            return length;
        }
    }

    public event Action? Closed;

    protected static string TextFor(string key, string fallback) => Assets.Instance.Strings.Get(key, fallback);

    protected void BuildFrame(string title, string action, Vector2 actionCenter, bool back = false)
    {
        // DEVIATION: original used fixed bitmap panels. Use the shared scaled canvas for translated controls and keep the gate art separate.
        var backdrop = new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://game/shaders/ui/class_menu.gdshader")
        };

        backdrop.SetShaderParameter("header", Assets.Instance.Appearance.Header);

        var gate = new TextureRect
        {
            Texture = Assets.Instance.Texture(OriginalCampusRooms.Artwork, "MP00_00.bmp"),
            Material = backdrop,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore
        };

        AddChild(gate);
        gate.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        gate.OffsetTop = RosterBars.HeaderHeight;
        gate.Resized += ResizeGate;
        ResizeGate();

        void ResizeGate()
        {
            backdrop.SetShaderParameter("gate_size", gate.Size);
        }

        ApplyControlTheme();
        _normal = Fill(Primary);
        _hover = Fill(Primary, true);

        Cancel = new TextureButton
        {
            Name = "Cancel",
            IgnoreTextureSize = true,
            AccessibilityName = back ? TextFor("common.back", "Back") : TextFor("common.close", "Close")
        };

        AddChild(Cancel);
        var bars = new RosterBars(this, Cancel, false, back);
        bars.Refresh(title);
        Cancel.Pressed += Back;
        Vector2 buttonSize = new(1280 * TitleMenu.RowWidthFraction, 720 * TitleMenu.RowHeightFraction);
        Done = ActionButton(this, "Done", action.ToUpperInvariant(), new Rect2(actionCenter - buttonSize / 2, buttonSize));
        UiLayout.Anchor(Done, LayoutPreset.Center);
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

    protected Button ActionButton(Control parent, string name, string text, Rect2 bounds)
    {
        var button = new Button
        {
            Name = name,
            Text = text,
            ClipText = true
        };

        Place(parent, button, bounds);
        var empty = new StyleBoxEmpty();
        button.AddThemeStyleboxOverride("normal", empty);
        button.AddThemeStyleboxOverride("hover", empty);
        button.AddThemeStyleboxOverride("pressed", empty);
        button.AddThemeStyleboxOverride("disabled", empty);
        button.AddThemeStyleboxOverride("focus", empty);
        button.AddThemeFontSizeOverride("font_size", 20);
        WhiteText(button);
        button.AddThemeColorOverride("font_disabled_color", Colors.White);
        button.AddThemeColorOverride("font_shadow_color", new Color("001841"));
        button.AddThemeConstantOverride("shadow_outline_size", 3);

        var art = new ColorRect
        {
            MouseFilter = MouseFilterEnum.Ignore,
            ShowBehindParent = true
        };

        button.AddChild(art);
        art.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        button.MouseEntered += Refresh;
        button.MouseExited += Refresh;
        button.FocusEntered += Refresh;
        button.FocusExited += Refresh;
        art.Material = _normal;

        return button;

        void Refresh()
        {
            art.Material = !button.Disabled && (button.IsHovered() || button.HasFocus()) ? _hover : _normal;
        }
    }

    protected internal static void WhiteText(Button button)
    {
        button.AddThemeColorOverride("font_color", Colors.White);
        button.AddThemeColorOverride("font_hover_color", Colors.White);
        button.AddThemeColorOverride("font_pressed_color", Colors.White);
        button.AddThemeColorOverride("font_focus_color", Colors.White);
    }

    internal static ShaderMaterial Fill(Color accent, bool highlighted = false)
    {
        var material = new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://game/shaders/ui/title_button.gdshader")
        };

        ApplyFillColors(material, accent, highlighted);

        return material;
    }

    internal static void ApplyFillColors(ShaderMaterial material, Color accent, bool highlighted = false)
    {
        material.SetShaderParameter("accent", highlighted ? accent.Lightened(.15f) : accent);
        material.SetShaderParameter("highlight", highlighted ? UiAppearance.Highlight : Colors.Transparent);
    }

    protected void EnableDone(bool enabled)
    {
        Done.Disabled = !enabled;
        Done.FocusMode = enabled ? FocusModeEnum.All : FocusModeEnum.None;
        Done.Modulate = enabled ? Colors.White : UiAppearance.DisabledTint;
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

    protected internal static StyleBoxFlat Box(Color color, int radius, Color? border = null)
    {
        var style = new StyleBoxFlat
        {
            BgColor = color
        };

        style.SetCornerRadiusAll(radius);

        if (border.HasValue)
        {
            style.BorderColor = border.Value;
            style.SetBorderWidthAll(2);
        }

        return style;
    }

    protected internal static void Place(Control parent, Control child, Rect2 bounds)
    {
        parent.AddChild(child);
        child.Position = bounds.Position;
        child.Size = bounds.Size;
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

    protected static bool UpdateNameCount(Label counter, string name, int limit)
    {
        int? bytes = ClassSaveFile.HeaderTextBytes(name);
        bool fits = bytes <= limit;
        counter.Text = bytes.HasValue ? $"{bytes} / {limit} bytes" : "Not in Shift-JIS";
        counter.AddThemeColorOverride("font_color", fits ? Muted : Colors.DarkRed);

        return fits;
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

    public virtual void RestoreActionFocus(bool hideFocus = false)
    {
    }
}