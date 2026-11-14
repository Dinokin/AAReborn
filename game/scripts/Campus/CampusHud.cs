using Godot;

public partial class CampusHud : ClassMenuScreen
{
    private static readonly string[] CommandLabels =
    [
        "Let's study", "Let's do sports", "Let's do club stuff", "Let's have lunch", "Let's rest",
        "Let's have fun", "Let's go eat", "Let's go to karaoke", "Be friends with…", "Gather around", "Let's have sex",
    ];

    private DayOfWeek _day;
    private int _classSize;
    private CampusPeriod _period;
    private TextureButton _map = null!;
    private TextureButton _advance = null!;
    private TextureButton _roster = null!;
    private TextureButton _commands = null!;
    private Control _commandList = null!;
    private readonly List<TextureButton> _commandChoices = [];
    private Label _targetName = null!;
    private Label _notice = null!;

    internal event Action? MapRequested;
    internal event Action? AdvanceRequested;
    internal event Action? RosterRequested;
    internal event Action? CommandsRequested;
    internal event Action<int>? CommandSelected;

    internal void Configure(DayOfWeek day, int classSize)
    {
        _day = day;
        _classSize = classSize;
    }

    public override void _Ready()
    {
        CloseOnEscape = false;
        MouseFilter = MouseFilterEnum.Ignore;
        PrepareButtonArt();

        AddChild(new TextureRect
        {
            Name = "TargetBackground",
            Texture = Texture("sp_06_01_01.tga"),
            Size = new Vector2(320, 32),
            MouseFilter = MouseFilterEnum.Ignore,
        });
        _targetName = new Label
        {
            Name = "TargetName",
            Position = new Vector2(8, 0),
            Size = new Vector2(304, 32),
            VerticalAlignment = VerticalAlignment.Center,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _targetName.AddThemeColorOverride("font_color", Colors.White);
        AddChild(_targetName);

        AddChild(new TextureRect
        {
            Name = "Weekday",
            AccessibilityName = _day.ToString(),
            Texture = Texture($"sp_06_02_{(int)_day:00}.tga"),
            Position = new Vector2(320, 0),
            Size = new Vector2(32, 32),
            MouseFilter = MouseFilterEnum.Ignore,
        });

        // These slots and their original hit bounds are defined by AA2Play 0x561480.
        _commands = AddButton(
            "Commands",
            "Commands",
            "sp_03_00_00.tga",
            8,
            ToggleCommands);
        _map = AddButton(
            "Map",
            "Map",
            "sp_03_00_01.tga",
            64,
            () => MapRequested?.Invoke());
        _roster = AddButton(
            "Roster",
            "Roster",
            "sp_03_00_02.tga",
            120,
            () => RosterRequested?.Invoke());
        _advance = AddButton(
            "AdvancePeriod",
            "Go to class",
            "sp_03_00_03.tga",
            664,
            () => AdvanceRequested?.Invoke());

        _commandList = new Control
        {
            Name = "CommandList",
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false
        };
        AddChild(_commandList);
        for (int index = 0; index < CommandLabels.Length; index++)
        {
            int command = index < 10 ? index + 53 : 117;
            var art = Texture($"sp_03_01_{index:00}.tga");
            var choice = new TextureButton
            {
                Name = $"Command{index:00}",
                Size = new Vector2(136, 24),
                TextureNormal = art,
                TextureDisabled = art,
                IgnoreTextureSize = true,
                StretchMode = TextureButton.StretchModeEnum.Scale,
                AccessibilityName = CommandLabels[index],
                Disabled = !CampusGroupRules.SupportsPlayer(command) || command == 61 && _classSize < 3,
            };
            _commandList.AddChild(choice);
            _commandChoices.Add(choice);
            StyleButton(choice, "sp_03_02_00.bmp", "sp_03_02_01.bmp");
            choice.Pressed += () =>
            {
                if (!choice.IsVisibleInTree() || choice.Disabled)
                {
                    return;
                }

                _commandList.Hide();
                CommandSelected?.Invoke(command);
            };
        }

        _notice = new Label
        {
            Name = "Notice",
            Position = new Vector2(8, 40),
            MouseFilter = MouseFilterEnum.Ignore
        };
        _notice.AddThemeColorOverride("font_outline_color", new Color(0.06f, 0.10f, 0.22f));
        _notice.AddThemeConstantOverride("outline_size", 5);
        AddChild(_notice);
    }

    internal void Refresh(CampusPeriod period, bool interactive, bool? canAdvance = null)
    {
        bool freeTime = CampusSchedule.IsFreeTime(period);
        if (!interactive || _period != period)
        {
            _commandList.Hide();
        }

        _period = period;
        _commands.Visible = _map.Visible = _roster.Visible = _advance.Visible = freeTime;

        var (asset, action) = (period, _day) switch
        {
            (CampusPeriod.BeforeClass, DayOfWeek.Sunday) => (7, "Evening"),
            (CampusPeriod.BeforeClass, _) => (3, "Go to class"),
            (CampusPeriod.Lunch, DayOfWeek.Saturday) => (5, "Club time"),
            (CampusPeriod.Lunch, _) => (4, "Lessons"),
            (CampusPeriod.BeforeClubs, _) => (5, "Club time"),
            _ => (6, "Go home"),
        };
        _advance.TextureNormal = Texture($"sp_03_00_{asset:00}.tga");
        _advance.AccessibilityName = action;

        // NoOrder filters NPC actions in 583EF0. The manual notebook's 565DD0 has its own period gate.
        SetEnabled(_commands, interactive);
        SetEnabled(_map, interactive);
        SetEnabled(_roster, interactive && RosterRequested is not null);
        SetEnabled(_advance, canAdvance ?? interactive);
    }

    internal void ShowNotice(string notice)
    {
        _notice.Text = notice;
    }

    internal void SetTarget(string name)
    {
        _targetName.Text = name;
    }

    internal void RestoreMapFocus()
    {
        if (_map.Visible && !_map.Disabled)
        {
            _map.GrabFocus();
        }
    }

    internal void RestoreRosterFocus()
    {
        if (_roster.IsVisibleInTree() && !_roster.Disabled)
        {
            _roster.GrabFocus();
        }
    }

    public override void _Input(InputEvent input)
    {
        if (_commandList is not { Visible: true } || !IsVisibleInTree())
        {
            return;
        }

        if (input.IsActionPressed("ui_cancel"))
        {
            _commandList.Hide();
            GetViewport().SetInputAsHandled();
        }
        else if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
        {
            var pointer = GetGlobalMousePosition();
            if (!_commands.GetGlobalRect().HasPoint(pointer) &&
                !_commandChoices.Any(
                    choice => choice.Visible && choice.GetGlobalRect().HasPoint(pointer)))
            {
                _commandList.Hide();
            }
        }
    }

    private void ToggleCommands()
    {
        _commandList.Visible = !_commandList.Visible;
        if (_commandList.Visible)
        {
            // The native notebook adds lunch or rest to the regular command list in those periods.
            int y = 8;
            for (int index = 0; index < _commandChoices.Count; index++)
            {
                var choice = _commandChoices[index];
                choice.Visible = index switch
                {
                    3 => _period == CampusPeriod.Lunch,
                    4 => _period == CampusPeriod.BeforeClubs,
                    _ => true,
                };
                if (!choice.Visible)
                {
                    continue;
                }

                choice.Position = new Vector2(1080, y);
                y += 32;
            }
        }
        CommandsRequested?.Invoke();
    }

    private TextureButton AddButton(
        string name,
        string label,
        string file,
        int y,
        Action pressed)
    {
        var button = new TextureButton
        {
            Name = name,
            AccessibilityName = label,
            Position = new Vector2(1224, y),
            Size = new Vector2(48, 48),
            TextureNormal = Texture(file),
            IgnoreTextureSize = true,
            StretchMode = TextureButton.StretchModeEnum.Scale,
        };
        AddChild(button);
        StyleButton(button, "sp_03_00_10.bmp", "sp_03_00_09.bmp");
        button.Pressed += () =>
        {
            if (button.IsVisibleInTree() && !button.Disabled)
            {
                pressed();
            }
        };

        return button;
    }

    private void SetEnabled(TextureButton button, bool enabled)
    {
        button.Disabled = !enabled;
        RefreshButtonArt(button);
    }
}
