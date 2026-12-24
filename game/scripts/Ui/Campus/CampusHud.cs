using AAReborn.AssetLoading;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Ui.Menus;
using Godot;
using static AAReborn.Ui.Menus.ClassSetupScreen;

namespace AAReborn.Ui.Campus;

public partial class CampusHud : Control
{
    private const int RegularCommandCount = 10;
    private const int BefriendIndex = (int)CampusAction.GroupBefriend - (int)CampusAction.GroupStudyTogether;
    private const int MinimumBefriendClassSize = 3;
    private const int LunchCommandIndex = (int)CampusAction.GroupHaveLunch - (int)CampusAction.GroupStudyTogether;
    private const int RestCommandIndex = (int)CampusAction.GroupTakeRest - (int)CampusAction.GroupStudyTogether;
    private const int CommandListGap = 12;
    private const int TileGap = 8;
    internal const int TileSize = 48;
    internal const int CommandGap = 6;
    internal const int CommandFontSize = 16;
    private const int DayWidth = 88;
    private const int NameWidth = 226;
    private const int StripHeight = 32;
    private const int TileRadius = 10;
    internal const int RowRadius = 9;
    private static readonly Color Ink = new("102652");

    private static readonly string[] CommandLabels = ["Let's study", "Let's do sports", "Let's do club stuff", "Let's have lunch", "Let's rest", "Let's have fun", "Let's go eat", "Let's go to karaoke", "Be friends with…", "Gather around", "Let's have sex"];
    private static readonly bool Mobile = OS.HasFeature("mobile");
    internal static readonly int FooterButtonHeight = Mobile ? 50 : 44;
    internal static readonly Vector2 CommandSize = new(176, 44);

    private readonly List<Button> _commandChoices = [];
    private Button _advance = null!;
    private Label _advanceCaption = null!;
    private string _autoLabel = "";
    private Font _bold = null!;
    private int _classSize;
    private Control _commandList = null!;
    private Button _commands = null!;

    private DayOfWeek _day;
    private UiLayout.ControlInsets _insets;
    private Button _mapButton = null!;
    private CampusPeriod _period;
    private Button _roster = null!;
    private string _selectedTargetName = "";
    private Label _targetName = null!;
    private TextureRect _timeIcon = null!;

    internal Button MenuButton { get; private set; } = null!;
    private bool CanOpenRoster => _roster.IsVisibleInTree() && !_roster.Disabled;

    internal event Action? MapRequested;
    internal event Action? AdvanceRequested;
    internal event Action? RosterRequested;
    internal event Action? CommandsRequested;
    internal event Action<int>? CommandSelected;

    internal void Configure(DayOfWeek day, int classSize)
    {
        _day = day;
        _classSize = classSize;

        if (IsNodeReady())
            SetEnabled(_commandChoices[BefriendIndex], _classSize >= MinimumBefriendClassSize);
    }

    public override void _Ready()
    {
        SetProcessInput(false);
        MouseFilter = MouseFilterEnum.Ignore;
        Font font = GetThemeDefaultFont();

        _bold = font is SystemFont system
            ? new SystemFont
            {
                FontNames = system.FontNames,
                Fallbacks = system.Fallbacks,
                FontWeight = 700
            }
            : font;

        UiAppearance appearance = Assets.Instance.Appearance;
        _autoLabel = TextFor("auto", "PC AUTO MODE");
        _targetName = Caption(this, "TargetName", new Rect2(DayWidth, 0, NameWidth, StripHeight), 16);
        _targetName.HorizontalAlignment = HorizontalAlignment.Left;

        StyleBoxFlat strip = Box(appearance.Header with
        {
            A = .82f
        }, 0);

        strip.BorderColor = appearance.Primary.Lightened(.65f);
        strip.BorderWidthBottom = 2;
        strip.ContentMarginLeft = 10;
        strip.ContentMarginRight = 14;
        strip.CornerRadiusBottomRight = StripHeight / 2;
        _targetName.AddThemeStyleboxOverride("normal", strip);

        _timeIcon = AddWeekday(this);

        _insets = UiLayout.GameplayInsets(GetWindow());
        ShaderMaterial tileGloss = Gloss(new Vector2(TileSize, TileSize), TileRadius, .45f);
        MenuButton = GameplayMenu.AddButton(this, _insets);
        _commands = Tile("Commands", 0, appearance.Primary, tileGloss);
        _commands.ToggleMode = true;
        _commands.Pressed += ToggleCommands;
        _mapButton = Tile("Map", 1, new Color("03b778"), tileGloss);
        _mapButton.Pressed += () => MapRequested?.Invoke();
        _roster = Tile("Roster", 2, new Color("84c82b"), tileGloss);
        _roster.Pressed += () => RosterRequested?.Invoke();

        Vector2 advanceSize = new(Mobile ? 150 : 136, FooterButtonHeight);

        _advance = new Button
        {
            Name = "AdvancePeriod"
        };

        Place(this, _advance, new Rect2(Vector2.Zero, advanceSize));
        _advance.SetAnchorsPreset(LayoutPreset.BottomRight);
        _advance.Position = Size - advanceSize - new Vector2(_insets.Right, _insets.Bottom);
        Style(_advance, ButtonTheme(new Color("ffbf30"), RowRadius), Gloss(advanceSize, RowRadius));
        const int skipWidth = 22;
        const int skipInset = 10;

        var skip = new TextureRect
        {
            Name = "Skip",
            Texture = GD.Load<Texture2D>("res://game/textures/svgs/skip.svg"),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore
        };

        Place(_advance, skip, new Rect2(advanceSize.X - skipWidth - skipInset, 0, skipWidth, advanceSize.Y));
        _advanceCaption = Caption(_advance, "Caption", new Rect2(skipInset, 0, advanceSize.X - 2 * skipInset - skipWidth, advanceSize.Y), Mobile ? 18 : 17);
        _advanceCaption.AddThemeColorOverride("font_color", Ink);
        _advanceCaption.AddThemeColorOverride("font_outline_color", new Color("fff2ad"));
        _advance.Pressed += () => AdvanceRequested?.Invoke();

        _commandList = new Control
        {
            Name = "CommandList",
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false
        };

        AddChild(_commandList);
        _commandList.SetAnchorsPreset(LayoutPreset.TopRight);
        _commandList.Position = new Vector2(Size.X - _insets.Right - CommandListGap - TileSize - CommandSize.X, _insets.Top);
        Theme rowTheme = ButtonTheme(appearance.Primary.Darkened(.14f), RowRadius);
        ShaderMaterial rowGloss = Gloss(CommandSize, RowRadius);

        for (var index = 0; index < CommandLabels.Length; index++)
        {
            int actionId = index < RegularCommandCount ? index + (int)CampusAction.GroupStudyTogether : (int)CampusAction.GroupEncounter;
            string text = TextFor($"command.{index}", CommandLabels[index]);

            var choice = new Button
            {
                Name = $"Command{index:00}",
                AccessibilityName = text
            };

            Place(_commandList, choice, new Rect2(Vector2.Zero, CommandSize));
            _commandChoices.Add(choice);
            Style(choice, rowTheme, rowGloss);
            Caption(choice, "Caption", new Rect2(8, 0, CommandSize.X - 16, CommandSize.Y), CommandFontSize).Text = text;
            SetEnabled(choice, CampusGroupRules.Supports(actionId) && (actionId != (int)CampusAction.GroupBefriend || _classSize >= MinimumBefriendClassSize));
            choice.Pressed += SelectCommand;

            void SelectCommand()
            {
                if (!choice.IsVisibleInTree() || choice.Disabled)
                    return;

                ShowCommands(false);
                CommandSelected?.Invoke(actionId);
            }
        }
    }

    internal TextureRect AddWeekday(Control parent) => AddWeekday(parent, _day, _bold);

    internal static TextureRect AddWeekday(Control parent, DayOfWeek dayOfWeek, Font font)
    {
        var marker = new Panel
        {
            Name = "Weekday",
            MouseFilter = MouseFilterEnum.Ignore
        };

        Place(parent, marker, new Rect2(0, 0, DayWidth, StripHeight));
        StyleBoxFlat dayStyle = Box(Assets.Instance.Appearance.Primary.Darkened(.32f), 0);
        dayStyle.BorderWidthBottom = 2;
        dayStyle.BorderColor = Assets.Instance.Appearance.Primary.Lightened(.65f);
        marker.AddThemeStyleboxOverride("panel", dayStyle);

        var timeIcon = new TextureRect
        {
            Name = "TimeOfDay",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore
        };

        Place(marker, timeIcon, new Rect2(6, 3, 25, 25));
        Label day = Caption(marker, "Day", new Rect2(32, 0, DayWidth - 36, StripHeight), font);
        day.AddThemeFontSizeOverride("font_size", 16);
        var weekday = dayOfWeek.ToString();
        day.Text = TextFor($"weekday.{weekday}", weekday[..3].ToUpperInvariant());
        marker.AccessibilityName = day.Text;

        return timeIcon;
    }

    internal static Texture2D TimeIcon(CampusPeriod period)
    {
        return period switch
        {
            CampusPeriod.BeforeClass or CampusPeriod.Homeroom or CampusPeriod.MorningLessons or CampusPeriod.Exam => GD.Load<Texture2D>("res://game/textures/svgs/sunrise.svg"),
            CampusPeriod.Lunch or CampusPeriod.AfternoonLessons => GD.Load<Texture2D>("res://game/textures/svgs/sun.svg"),
            CampusPeriod.BeforeClubs or CampusPeriod.ClubActivity => GD.Load<Texture2D>("res://game/textures/svgs/sunset.svg"),
            CampusPeriod.Evening or CampusPeriod.Home => GD.Load<Texture2D>("res://game/textures/svgs/moon.svg"),
            _ => throw new ArgumentOutOfRangeException(nameof(period))
        };
    }

    internal void Refresh(CampusPeriod period, bool interactive, bool canAdvance, bool forcedTravel)
    {
        bool freeTime = CampusSchedule.IsFreeTime(period);
        bool navigation = freeTime && !forcedTravel;

        if (_commandList.Visible && (!interactive || !navigation || _period != period))
            ShowCommands(false);

        if (_period != period)
        {
            _period = period;

            _timeIcon.Texture = TimeIcon(period);

            // 565320 groups the advance art by schedule, including Saturday lunch and Sunday morning.
            string caption = period switch
            {
                CampusPeriod.BeforeClass when _day == DayOfWeek.Sunday => TextFor("evening", "Evening"),
                CampusPeriod.BeforeClass => TextFor("class", "Go to class"),
                CampusPeriod.Homeroom or CampusPeriod.MorningLessons or CampusPeriod.Lunch when _day != DayOfWeek.Saturday => TextFor("lessons", "Lessons"),
                CampusPeriod.Homeroom or CampusPeriod.MorningLessons or CampusPeriod.Lunch or CampusPeriod.AfternoonLessons or CampusPeriod.BeforeClubs => TextFor("clubs", "Club time"),
                CampusPeriod.ClubActivity or CampusPeriod.Evening or CampusPeriod.Home or CampusPeriod.Exam => TextFor("home", "Go home"),
                _ => throw new ArgumentOutOfRangeException(nameof(period))
            };

            _advanceCaption.Text = caption;
            _advance.AccessibilityName = caption;
        }

        bool autoPlayer = GameSession.EffectiveAutoPlayer;
        bool showName = autoPlayer || !forcedTravel;
        _targetName.Visible = showName;
        _targetName.Text = autoPlayer ? _autoLabel : _selectedTargetName;
        _commands.Visible = navigation;
        _mapButton.Visible = navigation;
        _roster.Visible = navigation;
        MenuButton.Visible = freeTime;
        SetEnabled(MenuButton, canAdvance);
        _advance.Visible = freeTime;
        SetEnabled(_commands, interactive);
        SetEnabled(_mapButton, interactive);
        SetEnabled(_roster, interactive && RosterRequested is not null);
        SetEnabled(_advance, canAdvance);
    }

    internal void SetTarget(string name)
    {
        _selectedTargetName = name;

        if (!GameSession.EffectiveAutoPlayer)
            _targetName.Text = name;
    }

    internal CampusHudCheckpoint CaptureCheckpoint()
    {
        Control? focusOwner = GetViewport().GuiGetFocusOwner();
        int commandIndex = focusOwner is Button button ? _commandChoices.IndexOf(button) : -1;

        CampusHudFocus focus = focusOwner switch
        {
            null => CampusHudFocus.None,
            _ when focusOwner == _mapButton => CampusHudFocus.Map,
            _ when focusOwner == _roster => CampusHudFocus.Roster,
            _ when focusOwner == _commands => CampusHudFocus.Commands,
            _ when focusOwner == _advance => CampusHudFocus.Advance,
            _ when commandIndex >= 0 => CampusHudFocus.CommandChoice,
            _ => CampusHudFocus.None
        };

        return new CampusHudCheckpoint(_selectedTargetName.Length != 0, _commandList.Visible, focus, commandIndex)
        {
            FocusHidden = focusOwner?.HasFocus(true) != true
        };
    }

    internal void RestoreCheckpoint(CampusHudCheckpoint checkpoint)
    {
        ShowCommands(checkpoint.CommandMenuOpen && _commands.Visible && !_commands.Disabled);

        Button? button = checkpoint.Focus switch
        {
            CampusHudFocus.None => null,
            CampusHudFocus.Map => _mapButton,
            CampusHudFocus.Roster => _roster,
            CampusHudFocus.Commands => _commands,
            CampusHudFocus.Advance => _advance,
            CampusHudFocus.CommandChoice when (uint)checkpoint.CommandIndex < (uint)_commandChoices.Count => _commandChoices[checkpoint.CommandIndex],
            CampusHudFocus.CommandChoice => null,
            _ => throw new InvalidOperationException($"Unknown campus HUD focus '{checkpoint.Focus}'.")
        };

        if (button is { Disabled: false } && button.IsVisibleInTree())
            button.GrabFocus(checkpoint.FocusHidden);
    }

    internal void RestoreMapFocus(bool hideFocus)
    {
        if (_mapButton.Visible && !_mapButton.Disabled)
            _mapButton.GrabFocus(hideFocus);
    }

    internal void RestoreRosterFocus(bool hideFocus)
    {
        if (CanOpenRoster)
            _roster.GrabFocus(hideFocus);
    }

    public override void _Input(InputEvent input)
    {
        if (MenuShortcuts.IsQuitShortcut(input))
            return;

        if (!IsVisibleInTree())
            return;

        if (input.IsActionPressed("menu_back") || input.IsActionPressed("ui_cancel"))
        {
            CloseCommands(input is InputEventMouseButton);
            GetViewport().SetInputAsHandled();
        }
        else if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } mouse)
        {
            Vector2 pointer = GetCanvasTransform().AffineInverse() * mouse.Position;

            if (_commands.GetGlobalRect().HasPoint(pointer))
                return;

            foreach (Button choice in _commandChoices)
            {
                if (choice.Visible && choice.GetGlobalRect().HasPoint(pointer))
                    return;
            }

            ShowCommands(false);
        }
    }

    internal bool CloseCommands(bool hideFocus)
    {
        if (!_commandList.Visible)
            return false;

        ShowCommands(false);
        _commands.GrabFocus(hideFocus);

        return true;
    }

    private void ToggleCommands()
    {
        ShowCommands(_commands.ButtonPressed);
        CommandsRequested?.Invoke();
    }

    private void ShowCommands(bool open)
    {
        _commands.SetPressedNoSignal(open);
        _commandList.Visible = open;
        SetProcessInput(open);

        if (!open)
            return;

        var top = 0;

        for (var index = 0; index < _commandChoices.Count; index++)
        {
            Button choice = _commandChoices[index];

            choice.Visible = index switch
            {
                LunchCommandIndex => _period == CampusPeriod.Lunch,
                RestCommandIndex => _period == CampusPeriod.BeforeClubs,
                _ => true
            };

            if (!choice.Visible)
                continue;

            choice.Position = new Vector2(0, top);
            top += (int)choice.Size.Y + CommandGap;
        }
    }

    private Button Tile(string name, int row, Color accent, ShaderMaterial gloss)
    {
        string id = name.ToLowerInvariant();

        var button = new Button
        {
            Name = name,
            AccessibilityName = TextFor(id, name)
        };

        Place(this, button, new Rect2(0, 0, TileSize, TileSize));
        button.SetAnchorsPreset(LayoutPreset.TopRight);
        button.Position = new Vector2(Size.X - _insets.Right - TileSize, _insets.Top + row * (TileSize + TileGap));
        Style(button, ButtonTheme(accent, TileRadius), gloss);

        var icon = new TextureRect
        {
            Name = "Icon",
            Texture = GD.Load<Texture2D>(id == "commands" ? "res://game/textures/svgs/commands_1.svg" : $"res://game/textures/svgs/{id}.svg"),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore
        };

        const int inset = 5;
        Place(button, icon, new Rect2(Vector2.Zero, button.Size).Grow(-inset));

        return button;
    }

    internal static ShaderMaterial Gloss(Vector2 size, int radius, float tilt = 0)
    {
        var material = new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://game/shaders/ui/campus_gloss.gdshader")
        };

        material.SetShaderParameter("extent", size);
        material.SetShaderParameter("radius", radius);
        material.SetShaderParameter("tilt", tilt);

        return material;
    }

    internal static Theme ButtonTheme(Color accent, int radius, bool gradient = false)
    {
        StyleBoxFlat normal = Box(gradient ? Colors.Transparent : accent, radius, accent.Lightened(.7f));
        normal.SetBorderWidthAll(1);
        normal.ShadowColor = new Color("06163688");
        normal.ShadowSize = gradient ? 0 : 5;
        normal.ShadowOffset = new Vector2(0, 2);
        Color hoverColor = gradient ? new Color(1, 1, 1, .15f) : accent.Lightened(.15f);
        StyleBoxFlat hover = Box(hoverColor, radius, UiAppearance.Highlight);
        hover.SetBorderWidthAll(2);
        var theme = new Theme();
        theme.SetStylebox("normal", "Button", normal);
        theme.SetStylebox("disabled", "Button", Box(new Color("405676"), radius, new Color("92a8c4")));
        theme.SetColor("font_disabled_color", "Button", Colors.White);
        theme.SetColor("icon_disabled_color", "Button", UiAppearance.DisabledTint);
        theme.SetStylebox("hover", "Button", hover);
        theme.SetStylebox("hover_pressed", "Button", hover);
        theme.SetStylebox("pressed", "Button", Box(gradient ? new Color(0, 0, 0, .12f) : hoverColor.Darkened(.18f), radius, UiAppearance.Highlight));
        theme.SetStylebox("focus", "Button", Box(Colors.Transparent, radius, UiAppearance.Highlight));

        return theme;
    }

    internal static void Style(Button button, Theme theme, ShaderMaterial gloss, Vector2? size = null)
    {
        button.Theme = theme;

        if (size.HasValue)
            button.Size = size.Value;

        var shine = new ColorRect
        {
            Name = "Gloss",
            Material = gloss,
            MouseFilter = MouseFilterEnum.Ignore
        };

        Place(button, shine, new Rect2(Vector2.Zero, button.Size));
    }

    private Label Caption(Control parent, string name, Rect2 bounds, int size)
    {
        Label label = Caption(parent, name, bounds, _bold);
        label.AddThemeFontSizeOverride("font_size", size);

        return label;
    }

    private static Label Caption(Control parent, string name, Rect2 bounds, Font font)
    {
        var label = new Label
        {
            Name = name,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };

        label.AddThemeFontOverride("font", font);
        label.AddThemeColorOverride("font_color", Colors.White);
        label.AddThemeColorOverride("font_outline_color", Ink);
        label.AddThemeConstantOverride("outline_size", 1);
        Place(parent, label, bounds);

        return label;
    }

    private static void SetEnabled(Button button, bool enabled)
    {
        if (button.Disabled != enabled)
            return;

        button.Disabled = !enabled;
        button.FocusMode = enabled ? FocusModeEnum.All : FocusModeEnum.None;
        button.Modulate = enabled ? Colors.White : UiAppearance.DisabledTint;
    }

    private static string TextFor(string key, string fallback) => Assets.Instance.Strings.Get("campus." + key, fallback);
}