using AAReborn.AssetLoading;
using AAReborn.Ui.Campus;
using Godot;
using static AAReborn.Ui.Menus.ClassSetupScreen;

namespace AAReborn.Ui.Menus;

internal partial class GameplayMenu : Control
{
    private static readonly int ButtonRadius = CampusHud.FooterButtonHeight / 2;
    private const int RowHeight = 44;
    private const int Padding = 7;
    private const int SectionGap = 4;
    private const int PanelHeight = 2 * Padding + 5 * RowHeight + SectionGap;
    private readonly Panel _panel = new();
    private Button _save = null!;
    private Button _load = null!;

    internal event Action<MenuAction>? Selected;
    internal event Action? Dismissed;

    private static string RoomText(string key, string fallback)
    {
        return Assets.Instance.Strings.Get("roster." + key, fallback);
    }

    // DEVIATION: move system commands out of the roster so both gameplay screens offer direct access.
    internal static Button AddButton(Control hud, UiLayout.ControlInsets insets)
    {
        var button = new Button
        {
            Name = "Menu",
            Size = new Vector2(CampusHud.FooterButtonHeight, CampusHud.FooterButtonHeight),
            Icon = GD.Load<Texture2D>("res://game/textures/svgs/menu.svg"),
            IconAlignment = HorizontalAlignment.Center,
            ExpandIcon = true
        };

        hud.AddChild(button);
        button.SetAnchorsPreset(LayoutPreset.BottomLeft);
        button.Position = new Vector2(insets.Left, hud.Size.Y - insets.Bottom - button.Size.Y);
        button.AddThemeConstantOverride("icon_max_width", 36);
        CampusHud.Style(button, CampusHud.ButtonTheme(Assets.Instance.Appearance.Primary, ButtonRadius), CampusHud.Gloss(button.Size, ButtonRadius));
        button.AccessibilityName = RoomText("menu", "Menu");

        return button;
    }

    internal static void StyleButton(Button button)
    {
        button.AccessibilityName = RoomText("menu", "Menu");
        button.Theme = CampusHud.ButtonTheme(Assets.Instance.Appearance.Primary, ButtonRadius);
    }

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_panel);
        _panel.SetAnchorsPreset(LayoutPreset.BottomLeft);
        _panel.Size = new Vector2(184, PanelHeight);
        GuiInput += DismissOutside;
        _save = AddCommand(MenuAction.Save);
        _load = AddCommand(MenuAction.Load);
        AddCommand(MenuAction.Config);
        AddCommand(MenuAction.Title);
        AddCommand(MenuAction.Quit);
        RosterBars.BindMenuFocus(_panel);
        RefreshAppearance();
    }

    private Button AddCommand(MenuAction action)
    {
        var button = new Button
        {
            Name = action.ToString(),
            Alignment = HorizontalAlignment.Left,
            ClipText = true,
            ExpandIcon = true
        };

        int top = Padding + _panel.GetChildCount() * RowHeight + (action is MenuAction.Title or MenuAction.Quit ? SectionGap : 0);
        Place(_panel, button, new Rect2(Padding, top, _panel.Size.X - 2 * Padding, RowHeight));
        button.AddThemeFontSizeOverride("font_size", 16);
        button.AddThemeConstantOverride("icon_max_width", 26);
        button.AddThemeConstantOverride("h_separation", 12);
        WhiteText(button);
        button.Pressed += () => Selected?.Invoke(action);

        return button;
    }

    private void DismissOutside(InputEvent input)
    {
        if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
            Dismissed?.Invoke();
    }

    internal void Open(Button origin, bool canQuicksave, bool hideFocus)
    {
        _panel.Position = origin.GlobalPosition - GlobalPosition - new Vector2(0, PanelHeight + 8);
        _save.Disabled = !canQuicksave;
        Show();
        (canQuicksave ? _save : _load).GrabFocus(hideFocus);
    }

    internal void RefreshAppearance()
    {
        UiAppearance appearance = Assets.Instance.Appearance;
        StyleBoxFlat background = Box(appearance.Header, 12, appearance.Primary.Lightened(.6f));
        background.ShadowColor = new Color("02153899");
        background.ShadowSize = 10;
        _panel.AddThemeStyleboxOverride("panel", background);
        StyleBoxFlat normal = Box(Colors.Transparent, 7);
        StyleBoxFlat hover = Box(appearance.Primary.Darkened(.16f), 7);
        normal.ContentMarginLeft = hover.ContentMarginLeft = 12;

        _save.AddThemeStyleboxOverride("disabled", normal);
        SetCommand(MenuAction.Save, "disk", Assets.Instance.Strings.Get("bedroom.save", "Save"));
        SetCommand(MenuAction.Load, "folder", RoomText("load", "Load"));
        SetCommand(MenuAction.Config, "gear", RoomText("settings", "Settings"));
        SetCommand(MenuAction.Title, "home", RoomText("returnTitle", "Title"));
        SetCommand(MenuAction.Quit, "power", RoomText("quit", "Quit"));

        void SetCommand(MenuAction action, string icon, string caption)
        {
            Button command = _panel.GetNode<Button>(action.ToString());
            command.Text = caption;
            command.Icon = GD.Load<Texture2D>($"res://game/textures/svgs/{icon}.svg");
            command.AddThemeStyleboxOverride("normal", normal);
            command.AddThemeStyleboxOverride("hover", hover);
            command.AddThemeStyleboxOverride("pressed", hover);
            command.AddThemeStyleboxOverride("focus", hover);
        }
    }
}