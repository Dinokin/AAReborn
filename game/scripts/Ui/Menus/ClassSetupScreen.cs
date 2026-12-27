using AAReborn.AssetLoading;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.ClassSaves;
using Godot;
using static AAReborn.Ui.UiStyle;

namespace AAReborn.Ui.Menus;

public abstract partial class ClassSetupScreen : FormScreen
{
    private ShaderMaterial _hover = null!;
    private ShaderMaterial _normal = null!;
    protected Button Done { get; private set; } = null!;
    protected TextureButton Cancel { get; private set; } = null!;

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
        var bars = new RosterBars(this, Cancel, back ? BarLayout.Back : BarLayout.Close);
        bars.Refresh(title);
        Cancel.Pressed += Back;
        Vector2 buttonSize = new(1280 * TitleMenu.RowWidthFraction, 720 * TitleMenu.RowHeightFraction);
        Done = ActionButton(this, "Done", action.ToUpperInvariant(), new Rect2(actionCenter - buttonSize / 2, buttonSize));
        UiLayout.Anchor(Done, LayoutPreset.Center);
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

    protected void EnableDone(bool enabled)
    {
        Done.Disabled = !enabled;
        Done.FocusMode = enabled ? FocusModeEnum.All : FocusModeEnum.None;
        Done.Modulate = enabled ? Colors.White : UiAppearance.DisabledTint;
    }

    protected static bool UpdateNameCount(Label counter, string name, int limit)
    {
        int? bytes = ClassSaveFile.HeaderTextBytes(name);
        bool fits = bytes <= limit;
        counter.Text = bytes.HasValue ? $"{bytes} / {limit} bytes" : "Not in Shift-JIS";
        counter.AddThemeColorOverride("font_color", fits ? Muted : Colors.DarkRed);

        return fits;
    }

    internal void FocusDone()
    {
        Done.GrabFocus();
    }

    public virtual void RestoreActionFocus(bool hideFocus = false)
    {
    }
}