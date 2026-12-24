using System.Globalization;
using Godot;

namespace AAReborn.Ui.Menus;

public partial class ClassSetupScreen
{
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

    internal void ShowColorDialog(string title, Color original, Action<Color> apply)
    {
        ApplyControlTheme();

        var shade = new ColorRect
        {
            Color = new Color("04143388")
        };

        AddChild(shade);
        shade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Panel panel = Card(this, title, new Rect2(384, 117, 512, 486));
        UiLayout.Anchor(panel, LayoutPreset.Center);
        panel.Name = "Dialog";
        Button cancel = Command(panel, "Cancel", TextFor("common.cancel", "Cancel"), new Rect2(24, 422, 168, 46));
        Button done = Command(panel, "Done", TextFor("common.done", "Done"), new Rect2(320, 422, 168, 46));
        Color selected = original;
        BindColorPicker(panel, original, color => selected = color);
        cancel.Pressed += Back;
        done.Pressed += Accept;
        cancel.GrabFocus(true);

        void Accept()
        {
            if (selected != original)
                apply(selected);

            Back();
        }
    }

    protected void BindColorPicker(Panel panel, Color original, Action<Color> change, bool inline = false)
    {
        var picker = new ColorPicker
        {
            Name = "Picker",
            Color = original,
            EditAlpha = false,
            PresetsVisible = false,
            SlidersVisible = false,
            SamplerVisible = false,
            ColorModesVisible = false,
            HexVisible = false
        };

        picker.AddThemeConstantOverride("h_width", inline ? 24 : 48);
        picker.AddThemeConstantOverride("sv_height", inline ? 204 : 258);
        picker.AddThemeConstantOverride("h_separation", 14);
        Place(panel, picker, inline ? new Rect2(0, 0, 395, 218) : new Rect2(24, 74, panel.Size.X - 48, 258));
        float sampleWidth = (panel.Size.X - 260) / 2;
        Button before = Command(panel, "Original", "", inline ? new Rect2(0, 222, 45, 40) : new Rect2(24, 348, sampleWidth, 50));
        before.AccessibilityName = TextFor("wardrobe.original", "Original color");
        StyleBoxFlat old = Box(original, 7, Edge);
        StyleBoxFlat chosen = Box(original, 7, Edge);
        var current = new Panel();
        current.AddThemeStyleboxOverride("panel", chosen);
        Place(panel, current, inline ? new Rect2(54, 222, 45, 40) : new Rect2(58 + sampleWidth, 348, sampleWidth, 50));

        before.AddThemeStyleboxOverride("normal", old);
        before.AddThemeStyleboxOverride("hover", inline ? Box(original, 7, Gold) : old);
        StyleBoxFlat pressed = inline ? Box(original, 7, Primary) : old;
        before.AddThemeStyleboxOverride("pressed", pressed);
        before.AddThemeStyleboxOverride("hover_pressed", pressed);

        if (!inline)
            Caption(panel, "›", new Rect2(34 + sampleWidth, 347, 24, 50), 26);

        LineEdit hex = Field(panel, TextFor("wardrobe.hex", "Hex color"), inline ? new Rect2(246, 222, 140, 40) : new Rect2(panel.Size.X - 188, 348, 164, 50), 7);
        Button? done = inline ? null : panel.GetNode<Button>("Done");
        hex.Name = "Hex";
        hex.Text = "#" + original.ToHtml(false).ToUpperInvariant();
        hex.Alignment = HorizontalAlignment.Center;
        before.Pressed += Restore;
        picker.ColorChanged += Pick;
        hex.TextChanged += EnterHex;

        if (inline)
            hex.FocusExited += ShowHex;

        void ShowHex()
        {
            hex.Text = "#" + picker.Color.ToHtml(false).ToUpperInvariant();
        }

        void Pick(Color color)
        {
            SetColor(color);
            done?.Disabled = false;
            ShowHex();
        }

        void EnterHex(string text)
        {
            ReadOnlySpan<char> digits = text.AsSpan().TrimStart('#');

            if (digits.Length != 6 || !uint.TryParse(digits, NumberStyles.AllowHexSpecifier, null, out uint rgb))
            {
                done?.Disabled = true;

                return;
            }

            done?.Disabled = false;
            picker.Color = new Color((rgb << 8) | byte.MaxValue);
            SetColor(picker.Color);
        }

        void Restore()
        {
            picker.Color = original;
            Pick(original);
        }

        void SetColor(Color color)
        {
            chosen.BgColor = color;
            change(color);
        }
    }
}