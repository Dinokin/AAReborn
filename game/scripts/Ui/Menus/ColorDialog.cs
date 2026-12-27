using Godot;

namespace AAReborn.Ui.Menus;

internal sealed partial class ColorDialog : FormScreen
{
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
}