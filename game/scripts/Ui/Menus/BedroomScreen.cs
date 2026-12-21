using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Content.Original;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using Godot;
using Timer = Godot.Timer;
using static AAReborn.Ui.Menus.ClassSetupScreen;

namespace AAReborn.Ui.Menus;

public partial class BedroomScreen : Control
{
    private static readonly Rect2 PrimaryBounds = new(1044, 642, 206, 62);
    private static readonly Color Gold = new("ffba27");
    private static readonly Color Ink = new("081d48");
    private readonly StyleBoxEmpty _empty = new();

    private readonly Control _hud = new()
    {
        Name = "HUD",
        MouseFilter = MouseFilterEnum.Ignore
    };

    private readonly TextureRect _period = IconRect();

    private readonly ColorRect _saved = new()
    {
        Name = "Saved",
        Visible = false,
        MouseFilter = MouseFilterEnum.Ignore
    };

    private TextureRect _background = null!;
    private FontVariation _bold = null!;
    private Button _depart = null!;
    private Button _load = null!;
    private Label _notice = null!;
    private ShaderMaterial _primaryFill = null!;
    private Button _quit = null!;
    private Button _roster = null!;
    private Button _save = null!;
    private Button _sleep = null!;
    private Label _time = null!;
    private Timer _timer = null!;
    private Button _title = null!;
    private Label _weekday = null!;

    public event Action<MenuAction, Control>? ActionRequested;
    public event Action? Closed;

    public override void _Ready()
    {
        _background = GetNode<TextureRect>("Background");
        UiLayout.ExtendArtwork(_background);
        _timer = GetNode<Timer>("SavedTimer");
        _timer.Timeout += _saved.Hide;

        _bold = new FontVariation
        {
            BaseFont = GetThemeDefaultFont(),
            VariationEmbolden = 1.1f
        };

        // DEVIATION: replace the fixed bitmap controls with scalable labels and icons. The entire caption is clickable.
        Place(this, _hud, new Rect2(0, 0, 1280, 720));

        var badge = new Panel
        {
            Name = "Day",
            MouseFilter = MouseFilterEnum.Ignore
        };

        Place(_hud, badge, new Rect2(30, 24, 146, 40));
        Place(badge, _period, new Rect2(6, 5, 30, 30));
        _weekday = Caption(badge, new Rect2(40, 3, 91, 18), 13);
        _time = Caption(badge, new Rect2(40, 20, 91, 16), 11);
        _time.AddThemeColorOverride("font_color", new Color("aeedff"));
        Label star = Caption(badge, new Rect2(130, 4, 13, 17), 11);
        star.Text = "✦";
        star.AddThemeColorOverride("font_color", new Color("91eaff"));

        // Keep file actions together, away from the controls that leave the class.
        Vector2 utilitySize = new(108, 48);
        float footerTop = PrimaryBounds.GetCenter().Y - utilitySize.Y / 2;
        _title = ActionButton(MenuAction.Title, new Rect2(new Vector2(30, footerTop), utilitySize), true);
        _quit = ActionButton(MenuAction.Quit, new Rect2(new Vector2(146, footerTop), utilitySize), true);
        _save = ActionButton(MenuAction.Save, new Rect2(new Vector2(858, 20), utilitySize), true);
        _load = ActionButton(MenuAction.Load, new Rect2(new Vector2(974, 20), utilitySize), true);
        _roster = ActionButton(MenuAction.Roster, new Rect2(1106, 18, 144, 52));
        _sleep = ActionButton(MenuAction.Sleep, PrimaryBounds);
        _depart = ActionButton(MenuAction.Depart, PrimaryBounds);

        Place(_hud, _saved, new Rect2(473, 310, 334, 100));

        var check = new Panel
        {
            MouseFilter = MouseFilterEnum.Ignore
        };

        check.AddThemeStyleboxOverride("panel", Box(Gold, 19));
        Place(_saved, check, new Rect2(50, 31, 38, 38));
        Label tick = Caption(check, new Rect2(0, 0, 38, 38), 24);
        tick.HorizontalAlignment = HorizontalAlignment.Center;
        tick.Text = "✓";
        tick.AddThemeColorOverride("font_color", Ink);
        tick.AddThemeConstantOverride("outline_size", 0);
        _notice = Caption(_saved, new Rect2(94, 0, 192, 100), 23);
        _notice.HorizontalAlignment = HorizontalAlignment.Center;
        _title.SetAnchorsPreset(LayoutPreset.BottomLeft);
        _quit.SetAnchorsPreset(LayoutPreset.BottomLeft);
        _save.SetAnchorsPreset(LayoutPreset.TopRight);
        _load.SetAnchorsPreset(LayoutPreset.TopRight);
        _roster.SetAnchorsPreset(LayoutPreset.TopRight);
        _sleep.SetAnchorsPreset(LayoutPreset.BottomRight);
        _depart.SetAnchorsPreset(LayoutPreset.BottomRight);
        _saved.SetAnchorsPreset(LayoutPreset.Center);
        _hud.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        LoadRoom();
        RefreshAppearance();
    }

    private static string TextFor(string id, string fallback) => Assets.Instance.Strings.Get("bedroom." + id, fallback);

    private static TextureRect IconRect() => new()
    {
        Name = "Icon",
        MouseFilter = MouseFilterEnum.Ignore,
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered
    };

    private static Texture2D Icon(string id) => Assets.Instance.Appearance.Icon(id, "bedroom") ?? GD.Load<Texture2D>($"res://game/textures/bedroom/{id}.svg");

    private Label Caption(Control parent, Rect2 bounds, int size)
    {
        var label = new Label
        {
            Name = "Caption",
            VerticalAlignment = VerticalAlignment.Center,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            MouseFilter = MouseFilterEnum.Ignore
        };

        label.AddThemeFontOverride("font", _bold);
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", Colors.White);
        label.AddThemeColorOverride("font_outline_color", Ink);
        label.AddThemeConstantOverride("outline_size", 3);
        Place(parent, label, bounds);

        return label;
    }

    private Button ActionButton(MenuAction action, Rect2 bounds, bool compact = false)
    {
        var button = new Button
        {
            Name = action.ToString()
        };

        button.AddThemeStyleboxOverride("normal", _empty);
        button.AddThemeStyleboxOverride("hover", _empty);
        button.AddThemeStyleboxOverride("pressed", _empty);
        button.AddThemeStyleboxOverride("disabled", _empty);
        button.AddThemeStyleboxOverride("focus", _empty);
        Place(_hud, button, bounds);

        var fill = new ColorRect
        {
            Name = "Fill",
            MouseFilter = MouseFilterEnum.Ignore
        };

        Place(button, fill, new Rect2(Vector2.Zero, bounds.Size));
        fill.PivotOffset = fill.Size / 2;
        Place(button, IconRect(), compact ? new Rect2(9, 11, 26, 26) : new Rect2(12, (bounds.Size.Y - 34) / 2, 34, 34));
        Rect2 labelBounds = compact ? new Rect2(35, 0, 56, 48) : new Rect2(47, 0, bounds.Size.X - 68, bounds.Size.Y);
        Label caption = Caption(button, labelBounds, compact ? 14 : 16);

        if (action != MenuAction.Roster)
        {
            caption.AddThemeColorOverride("font_color", new Color("402608"));
            caption.AddThemeColorOverride("font_outline_color", new Color("ffec9faa"));
            caption.AddThemeConstantOverride("outline_size", 2);
        }

        caption.HorizontalAlignment = HorizontalAlignment.Center;
        button.Pressed += () => ActionRequested?.Invoke(action, button);
        button.MouseEntered += Highlight;
        button.MouseExited += Highlight;
        button.FocusEntered += Highlight;
        button.FocusExited += Highlight;

        return button;

        void Highlight()
        {
            bool active = !button.Disabled && (button.IsHovered() || button.HasFocus());
            fill.Modulate = active ? new Color(1.32f, 1.32f, 1.32f) : Colors.White;
            fill.Scale = active ? Vector2.One * 1.07f : Vector2.One;
        }
    }

    private static ShaderMaterial Gloss(Color color, float span)
    {
        ShaderMaterial material = Fill(color);
        material.SetShaderParameter("half_span", span);

        return material;
    }

    private static void SetAction(Button button, string text, string icon, ShaderMaterial material)
    {
        button.GetNode<ColorRect>("Fill").Material = material;
        button.GetNode<TextureRect>("Icon").Texture = Icon(icon);
        button.GetNode<Label>("Caption").Text = text;
        button.AccessibilityName = text;
    }

    internal void RefreshAppearance()
    {
        UiAppearance appearance = Assets.Instance.Appearance;
        StyleBoxFlat plate = Box(appearance.Header.Lightened(.06f), 20, appearance.Primary.Lightened(.66f));
        plate.ShadowSize = 6;
        plate.ShadowColor = new Color("05193877");
        _hud.GetNode<Panel>("Day").AddThemeStyleboxOverride("panel", plate);
        TitlePrompt.StyleMessage(_saved);
        _notice.Text = TextFor("saved", "Game saved");
        ShaderMaterial utility = Gloss(Gold, 65);
        SetAction(_quit, TextFor("quit", "Quit"), "power", utility);
        SetAction(_title, TextFor("title", "Title"), "home", utility);
        SetAction(_save, TextFor("save", "Save"), "disk", utility);
        SetAction(_load, TextFor("load", "Load"), "folder", utility);
        SetAction(_roster, TextFor("roster", "Roster").ToUpperInvariant(), "people", Gloss(appearance.Primary, 88));
        _primaryFill = Gloss(Gold, 117);
        SetAction(_sleep, TextFor("sleep", "Sleep").ToUpperInvariant(), "bed", _primaryFill);
        RefreshHud();
    }

    public void RefreshRoom()
    {
        LoadRoom();
        RefreshHud();
    }

    private void LoadRoom()
    {
        GameSession saves = GameSession.Instance;
        ClassData? active = saves.ActiveDetails();
        CampusRoom room = active is not null && active.Roster.TryGetValue(active.PlayerSeat, out RosterMember? player) && player.Gender == 1 ? CampusRoom.FemaleHome : CampusRoom.MaleHome;
        LoadBackground(_background, room, saves.IsMorning);
        _hud.Visible = _background.Texture is not null;
        GetNode<Label>("MissingAssets").Visible = !_hud.Visible;
    }

    internal static void LoadBackground(TextureRect background, CampusRoom room, bool morning)
    {
        string file = OriginalCampusRooms.ReadPrivateBackdrops((int)room).FirstOrDefault()?.File ?? $"MP{(int)room}_00.bmp";
        background.Texture = Assets.Instance.Texture(OriginalCampusRooms.Artwork, morning ? file : "Y_" + file);
        bool wide = background.Texture is { } texture && texture.GetSize().Aspect() > UiLayout.Frame.Aspect();
        background.StretchMode = wide ? TextureRect.StretchModeEnum.Scale : TextureRect.StretchModeEnum.KeepAspectCovered;

        UiLayout.FitArtwork(background);
    }

    private void RefreshHud()
    {
        GameSession saves = GameSession.Instance;
        bool morning = saves.IsMorning;
        bool sunday = saves.Weekday == DayOfWeek.Sunday;
        var day = saves.Weekday.ToString();
        _weekday.Text = TextFor(day.ToLowerInvariant(), day).ToUpperInvariant();
        _time.Text = morning ? TextFor("morning", "Morning") : TextFor("night", "Night");
        _period.Texture = Icon(morning ? "sun" : "moon");
        _save.Visible = _load.Visible = _sleep.Visible = !morning;
        _depart.Visible = morning;
        _quit.Visible = OS.HasFeature("pc");
        _sleep.Disabled = !saves.CanSleep;
        _depart.Disabled = !saves.CanLeaveBedroom;
        Button primary = morning ? _depart : _sleep;
        primary.Modulate = primary.Disabled ? UiAppearance.DisabledTint : Colors.White;

        if (morning)
        {
            string text = sunday ? TextFor("out", "Go out") : TextFor("campus", "Go to school");
            SetAction(_depart, text.ToUpperInvariant(), sunday ? "out" : "campus", _primaryFill);
        }
    }

    public void ShowSaved()
    {
        _saved.Show();
        _timer.Start();
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (_hud.Visible || !input.IsActionPressed("ui_cancel"))
            return;

        GetViewport().SetInputAsHandled();
        Closed?.Invoke();
    }
}