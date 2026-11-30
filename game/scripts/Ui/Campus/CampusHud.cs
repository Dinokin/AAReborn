using AAReborn.AssetLoading;
using AAReborn.Gameplay;
using Godot;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Ui.Menus;

namespace AAReborn.Ui.Campus;

public partial class CampusHud : ClassMenuScreen
{
    private const int RegularCommandCount = 10;
    private const int MinimumBefriendClassSize = 3;
    private const int LunchCommandIndex = (int)CampusAction.GroupHaveLunch - (int)CampusAction.GroupStudyTogether;
    private const int RestCommandIndex = (int)CampusAction.GroupTakeRest - (int)CampusAction.GroupStudyTogether;
    private const int CommandsButtonY = 8;
    private const int MapButtonY = 64;
    private const int RosterButtonY = 120;
    private const int AdvanceButtonY = 664;
    private const int CommandListX = 1080;
    private const int CommandListTop = 8;
    private const int CommandRowHeight = 32;
    private const int ToolbarX = 1224;
    private static readonly Vector2 TargetBackgroundSize = new(320, 32);
    private static readonly Vector2 TargetNamePosition = new(8, 0);
    private static readonly Vector2 TargetNameSize = new(304, 32);
    private static readonly Vector2 WeekdayPosition = new(320, 0);
    private static readonly Vector2 WeekdaySize = new(32, 32);
    private static readonly Vector2 CommandSize = new(136, 24);
    private static readonly Vector2 ToolbarButtonSize = new(48, 48);

    private enum AdvanceButtonArt
    {
        Class = 3,
        Lessons = 4,
        Club = 5,
        Home = 6,
        Evening = 7,
    }

    private static readonly string[] CommandLabels =
    [
        "Let's study", "Let's do sports", "Let's do club stuff", "Let's have lunch", "Let's rest",
        "Let's have fun", "Let's go eat", "Let's go to karaoke", "Be friends with…", "Gather around", "Let's have sex",
    ];

    private DayOfWeek _day;
    private int _classSize;
    private CampusPeriod _period;
    private TextureButton _mapButton = null!;
    private TextureButton _advance = null!;
    private TextureButton _roster = null!;
    private TextureButton _commands = null!;
    private Control _commandList = null!;
    private readonly List<TextureButton> _commandChoices = [];
    private TextureRect _targetBackground = null!;
    private Label _targetName = null!;
    private string _selectedTargetName = "";
    private TextureRect _weekday = null!;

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

        _targetBackground = new TextureRect
        {
            Name = "TargetBackground",
            Texture = Assets.Instance.Texture("sp_06_01_01.tga"),
            Size = TargetBackgroundSize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        AddChild(_targetBackground);
        _targetName = new Label
        {
            Name = "TargetName",
            Position = TargetNamePosition,
            Size = TargetNameSize,
            VerticalAlignment = VerticalAlignment.Center,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _targetName.AddThemeColorOverride("font_color", Colors.White);
        AddChild(_targetName);

        string weekdayArt = $"sp_06_02_{(int)_day:00}.tga";
        _weekday = new TextureRect
        {
            Name = "Weekday",
            AccessibilityName = _day.ToString(),
            Texture = Assets.Instance.Texture(weekdayArt),
            Position = WeekdayPosition,
            Size = WeekdaySize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        AddChild(_weekday);

        // These slots and their original hit bounds are defined by AA2Play 0x561480.
        _commands = AddButton(
            "Commands",
            "Commands",
            "sp_03_00_00.tga",
            CommandsButtonY,
            ToggleCommands);
        _mapButton = AddButton(
            "Map",
            "Map",
            "sp_03_00_01.tga",
            MapButtonY,
            () => MapRequested?.Invoke());
        _roster = AddButton(
            "Roster",
            "Roster",
            "sp_03_00_02.tga",
            RosterButtonY,
            () => RosterRequested?.Invoke());
        _advance = AddButton(
            "AdvancePeriod",
            "Go to class",
            "sp_03_00_03.tga",
            AdvanceButtonY,
            () => AdvanceRequested?.Invoke());

        _commandList = new Control
        {
            Name = "CommandList",
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false
        };
        AddChild(_commandList);
        for (int commandIndex = 0; commandIndex < CommandLabels.Length; commandIndex++)
        {
            int actionId = commandIndex < RegularCommandCount ? commandIndex + (int)CampusAction.GroupStudyTogether : (int)CampusAction.GroupEncounter;
            string commandArt = $"sp_03_01_{commandIndex:00}.tga";
            var art = Assets.Instance.Texture(commandArt);
            var commandButton = new TextureButton
            {
                Name = $"Command{commandIndex:00}",
                Size = CommandSize,
                TextureNormal = art,
                TextureDisabled = art,
                IgnoreTextureSize = true,
                StretchMode = TextureButton.StretchModeEnum.Scale,
                AccessibilityName = CommandLabels[commandIndex],
                Disabled = !CampusGroupRules.Supports(actionId) || actionId == (int)CampusAction.GroupBefriend && _classSize < MinimumBefriendClassSize,
            };
            _commandList.AddChild(commandButton);
            _commandChoices.Add(commandButton);
            StyleButton(commandButton, "sp_03_02_00.bmp", "sp_03_02_01.bmp");
            commandButton.Pressed += () =>
            {
                if (!commandButton.IsVisibleInTree() || commandButton.Disabled)
                {
                    return;
                }

                _commandList.Hide();
                CommandSelected?.Invoke(actionId);
            };
        }

    }

    internal void Refresh(
        CampusPeriod period,
        bool interactive,
        bool? canAdvance = null,
        bool forcedTravel = false)
    {
        bool freeTime = CampusSchedule.IsFreeTime(period);
        if (!interactive || _period != period)
        {
            _commandList.Hide();
        }

        _period = period;
        bool autoPlayerEnabled = GameSession.EffectiveAutoPlayer;
        bool showNameBar = autoPlayerEnabled || !forcedTravel;
        _targetBackground.Visible = showNameBar;
        _targetName.Visible = showNameBar;
        _targetName.Text = autoPlayerEnabled ? "PC AUTO MODE" : _selectedTargetName;
        // 43A310 sets the weekday X to 0 during forced manual travel. 564D50 draws only the advance button.
        _weekday.Position = showNameBar ? WeekdayPosition : Vector2.Zero;
        _commands.Visible = freeTime && !forcedTravel;
        _mapButton.Visible = freeTime && !forcedTravel;
        _roster.Visible = freeTime && !forcedTravel;
        _advance.Visible = freeTime;

        var (asset, advanceLabel) = (period, _day) switch
        {
            (CampusPeriod.BeforeClass, DayOfWeek.Sunday) => (AdvanceButtonArt.Evening, "Evening"),
            (CampusPeriod.BeforeClass, _) => (AdvanceButtonArt.Class, "Go to class"),
            (CampusPeriod.Lunch, DayOfWeek.Saturday) => (AdvanceButtonArt.Club, "Club time"),
            (CampusPeriod.Lunch, _) => (AdvanceButtonArt.Lessons, "Lessons"),
            (CampusPeriod.BeforeClubs, _) => (AdvanceButtonArt.Club, "Club time"),
            (CampusPeriod.Homeroom or CampusPeriod.MorningLessons or CampusPeriod.AfternoonLessons or CampusPeriod.ClubActivity or
                CampusPeriod.Evening or CampusPeriod.Home or CampusPeriod.Exam, _) => (AdvanceButtonArt.Home, "Go home"),
            _ => (AdvanceButtonArt.Home, "Go home"),
        };
        string advanceArt = $"sp_03_00_{(int)asset:00}.tga";
        _advance.TextureNormal = Assets.Instance.Texture(advanceArt);
        _advance.AccessibilityName = advanceLabel;

        // NoOrder filters NPC actions in 583EF0. The manual notebook's 565DD0 has its own period gate.
        SetEnabled(_commands, interactive);
        SetEnabled(_mapButton, interactive);
        global::Godot.TextureButton rosterButton = _roster;
        bool rosterEnabled = interactive && RosterRequested is not null;
        SetEnabled(rosterButton, rosterEnabled);
        global::Godot.TextureButton advanceButton = _advance;
        bool advanceEnabled = canAdvance ?? interactive;
        SetEnabled(advanceButton, advanceEnabled);
    }

    internal void SetTarget(string name)
    {
        _selectedTargetName = name;
        if (!GameSession.EffectiveAutoPlayer)
            _targetName.Text = name;
    }

    internal CampusHudCheckpoint CaptureCheckpoint()
    {
        var focusOwner = GetViewport().GuiGetFocusOwner();
        int commandIndex = focusOwner is TextureButton button ? _commandChoices.IndexOf(button) : -1;
        var focus = focusOwner switch
        {
            null => CampusHudFocus.None,
            _ when focusOwner == _mapButton => CampusHudFocus.Map,
            _ when focusOwner == _roster => CampusHudFocus.Roster,
            _ when focusOwner == _commands => CampusHudFocus.Commands,
            _ when focusOwner == _advance => CampusHudFocus.Advance,
            _ when commandIndex >= 0 => CampusHudFocus.CommandChoice,
            _ => CampusHudFocus.None
        };

        return new(_selectedTargetName.Length != 0, _commandList.Visible, focus, commandIndex)
        {
            FocusHidden = focusOwner?.HasFocus(ignoreHiddenFocus: true) != true
        };
    }

    internal void RestoreCheckpoint(CampusHudCheckpoint checkpoint)
    {
        _commandList.Visible = checkpoint.CommandMenuOpen && _commands.Visible && !_commands.Disabled;
        var button = checkpoint.Focus switch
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
        {
            _mapButton.GrabFocus(hideFocus);
        }
    }

    internal void RestoreRosterFocus(bool hideFocus)
    {
        if (_roster.IsVisibleInTree() && !_roster.Disabled)
        {
            _roster.GrabFocus(hideFocus);
        }
    }

    public override void _Input(InputEvent input)
    {
        if (MenuShortcuts.IsQuitShortcut(input))
        {
            return;
        }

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
            int rowY = CommandListTop;
            for (int commandIndex = 0; commandIndex < _commandChoices.Count; commandIndex++)
            {
                var choice = _commandChoices[commandIndex];
                choice.Visible = commandIndex switch
                {
                    LunchCommandIndex => _period == CampusPeriod.Lunch,
                    RestCommandIndex => _period == CampusPeriod.BeforeClubs,
                    _ => true,
                };
                if (!choice.Visible)
                {
                    continue;
                }

                choice.Position = new Vector2(CommandListX, rowY);
                rowY += CommandRowHeight;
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
            Position = new Vector2(ToolbarX, y),
            Size = ToolbarButtonSize,
            TextureNormal = Assets.Instance.Texture(file),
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
