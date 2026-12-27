using Godot;
using static AAReborn.Ui.Editors.EditorTheme;
using static Godot.Control;

namespace AAReborn.Ui.Editors;

internal static class EditorColorControls
{
    private const int CompactColorWidth = 160;
    private const int CompactColorHeight = 120;
    private const int CompactHueWidth = 14;
    internal const int ColorPopoverWidth = 250;
    private const int RgbHexInputLength = 7;
    private static readonly Vector2 ColorControlSize = new(32, 24);
    private static readonly Vector2 ColorHexSize = new(70, 24);

    internal static ColorControlRow BuildColorField(VBoxContainer parent, string caption, ColorFieldBinding field, Action<Button, ColorPicker> open)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", ChoiceRowSeparation);
        parent.AddChild(row);
        Label text = Text(row, caption);
        text.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        text.VerticalAlignment = VerticalAlignment.Center;

        var swatch = new Button
        {
            CustomMinimumSize = ColorControlSize,
            MouseFilter = MouseFilterEnum.Pass,
            ToggleMode = true,
            AccessibilityName = $"Edit {field.Label}",
            MouseDefaultCursorShape = CursorShape.PointingHand
        };

        row.AddChild(swatch);

        var hex = new LineEdit
        {
            CustomMinimumSize = ColorHexSize,
            MaxLength = RgbHexInputLength,
            AccessibilityName = $"{field.Label} hex value"
        };

        row.AddChild(hex);
        Color color = field.Initial;

        StyleBoxFlat normal = Box(color);
        StyleBoxFlat pressed = Box(color, Accent);
        swatch.AddThemeStyleboxOverride("normal", normal);
        swatch.AddThemeStyleboxOverride("hover", pressed);
        swatch.AddThemeStyleboxOverride("pressed", pressed);
        swatch.AddThemeStyleboxOverride("hover_pressed", pressed);

        void DisplayColor(Color selected)
        {
            if (selected != color)
            {
                color = selected;
                normal.BgColor = selected;
                pressed.BgColor = selected;
            }

            string formatted = "#" + selected.ToHtml(false).ToUpperInvariant();
            hex.Text = formatted;
            swatch.TooltipText = formatted;
        }

        void SelectColor(Color selected)
        {
            // DEVIATION: shorthand RGBA input could show a transparent swatch for an opaque RGB edit. Keep both representations identical.
            selected.A = 1;
            DisplayColor(selected);
            field.Changed(selected);
        }

        DisplayColor(color);

        swatch.Pressed += OpenPicker;
        hex.TextSubmitted += SubmitColor;

        return new ColorControlRow(row, hex, DisplayColor);

        void OpenPicker()
        {
            var picker = new ColorPicker
            {
                Color = color,
                EditAlpha = false,
                EditIntensity = false,
                ColorMode = ColorPicker.ColorModeType.Hsv,
                ColorModesVisible = false,
                SamplerVisible = false,
                PresetsVisible = false,
                HexVisible = true
            };

            picker.AddThemeConstantOverride("sv_width", CompactColorWidth);
            picker.AddThemeConstantOverride("sv_height", CompactColorHeight);
            picker.AddThemeConstantOverride("h_width", CompactHueWidth);
            open(swatch, picker);
            picker.ColorChanged += SelectColor;
            picker.FindNextValidFocus()?.GrabFocus();
        }

        void SubmitColor(string hexText)
        {
            if (Color.HtmlIsValid(hexText))
            {
                var selected = Color.FromHtml(hexText);
                SelectColor(selected);
            }
            else
            {
                DisplayColor(color);
            }
        }
    }

    internal readonly record struct ColorControlRow(HBoxContainer Row, LineEdit Hex, Action<Color> Display);
    internal readonly record struct ColorFieldBinding(string Label, Color Initial, Action<Color> Changed);
}