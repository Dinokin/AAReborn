using Godot;

internal readonly record struct CampusRosterStatus(bool AtHome, bool CanTrack);

public partial class RosterScreen : ClassMenuScreen
{
    private enum RosterSeatArt
    {
        Male = 0,
        Female = 1,
        Teacher = 2,
    }

    private const int RosterQuitButtonX = 8;
    private const int RosterTitleButtonX = 80;
    private const int RosterLoadButtonX = 152;
    private const int RosterConfigButtonX = 224;
    private const int RosterClothesButtonX = 936;
    private const int RosterRandomButtonX = 1152;
    private const int RosterFooterY = 664;
    private const int RosterFooterSize = 48;
    private const int SeatFamilyY = 29;
    private const int SeatGivenY = 50;
    private const int SeatClubY = 71;
    private const int SeatLabelX = 88;
    private const int SeatLabelWidth = 114;
    private const int SeatLabelHeight = 20;
    private const int SeatLabelFontSize = 17;
    private static readonly Vector2 RosterSeatSize = new(210, 101);
    private static readonly Vector2 RosterPortraitPosition = new(9, 9);
    private static readonly Vector2 RosterPortraitSize = new(70, 84);
    private static readonly Vector2 RosterBadgePosition = new(4, 4);
    private static readonly Vector2 RosterBadgeSize = new(28, 28);
    private static readonly Vector2 RosterHomePosition = new(57, 70);
    private static readonly Vector2 RosterHomeSize = new(22, 22);
    private static readonly Color RosterLabelColor = new("#17233b");

    private sealed record Seat(
        TextureButton Button,
        TextureRect Selection,
        TextureRect Portrait,
        TextureRect Badge,
        TextureRect HomeMarker,
        Label Family,
        Label Given,
        Label Club);

    public event Action<string>? OperationFailed;
    public event Action? TransferOutRequested;
    public event Action? MemberChanged;
    public event Action<MenuAction, Control>? ActionRequested;
    public event Action? PickerOpened;
    public event Action? PickerBacked;
    public event Action? CardSelected;
    public event Action? SeatClicked;
    internal event Action<int>? CampusTargetSelected;
    internal Func<int, CampusRosterStatus>? ReadCampusStatus
    {
        get; set;
    }
    internal event Action<Action, bool>? WardrobeClosing;
    internal event Action<MenuSound>? WardrobePresetCue;

    private static readonly Vector2[] SeatPositions =
    [
        new(87, 92), new(87, 200), new(87, 308), new(87, 416), new(87, 524),
        new(311, 92), new(311, 200), new(311, 308), new(311, 416), new(311, 524),
        new(535, 200), new(535, 308), new(535, 416), new(535, 524),
        new(759, 92), new(759, 200), new(759, 308), new(759, 416), new(759, 524),
        new(983, 92), new(983, 200), new(983, 308), new(983, 416), new(983, 524),
        new(535, 92),
    ];

    private readonly List<Seat> _seats = [];
    private readonly Texture2D?[] _seatArt = new Texture2D?[(int)RosterSeatArt.Teacher + 1];
    private int _selected = -1;
    private RosterTransfer? _transfer;
    private WardrobeScreen? _wardrobe;
    private ClassData? _draft;
    private Texture2D? _emptyStudent;
    private Texture2D? _emptyTeacher;
    private TextureButton _transferIn = null!;
    private TextureButton _transferOut = null!;
    private TextureButton _random = null!;
    private TextureButton _clothes = null!;
    private bool _selectPlayer;
    private bool _campusRoster;
    private Func<int, bool>? _conversationSubject;

    internal void ConfigureCampus(bool statue)
    {
        _campusRoster = true;
        _statueRoster = statue;
    }

    internal void ConfigureConversationSubjects(Func<int, bool> eligible)
    {
        ConfigureCampus(statue: false);
        _conversationSubject = eligible;
    }

    public override void _Ready()
    {
        if (_conversationSubject is null)
        {
            AddFooterButton(
                "Quit",
                "sp_07_01_00.tga",
                RosterQuitButtonX,
                MenuAction.Quit);
            AddFooterButton(
                "Title",
                "sp_07_01_01.tga",
                RosterTitleButtonX,
                MenuAction.Title);
            AddFooterButton(
                "Load",
                "sp_07_01_03.tga",
                RosterLoadButtonX,
                MenuAction.Load);
            AddFooterButton(
                "Config",
                "sp_07_01_16.tga",
                RosterConfigButtonX,
                MenuAction.Config);
        }
        _clothes = AddFooterButton("Clothes", "sp_07_01_12.tga", RosterClothesButtonX);
        _clothes.Pressed += () =>
        {
            if (!_clothes.Disabled)
            {
                ActionRequested?.Invoke(MenuAction.Clothes, _clothes);
            }
        };
        _random = AddFooterButton("Random", "sp_07_01_15.tga", RosterRandomButtonX);
        _random.Pressed += Randomize;
        if (_statueRoster)
        {
            AddRecordButtons();
        }

        _transferIn = GetNode<TextureButton>("TransferIn");
        _transferOut = GetNode<TextureButton>("TransferOut");
        base._Ready();
        if (MissingAssets)
        {
            return;
        }

        _selectPlayer = !_campusRoster && GameSession.Instance.IsMorning;
        _clothes.Visible = _transferIn.Visible = _transferOut.Visible = _random.Visible = !_selectPlayer && !_campusRoster;

        _emptyStudent = Texture("sp_09_01_06.bmp");
        _emptyTeacher = Texture("sp_09_01_07.bmp");
        for (var artIndex = 0; artIndex < _seatArt.Length; artIndex++)
        {
            string memberArt = $"sp_09_01_{artIndex:00}.tga";
            _seatArt[artIndex] = Texture(memberArt);
        }

        var cancel = GetNode<TextureButton>("Cancel");
        cancel.TextureNormal = Texture("sp_07_01_08.tga");
        cancel.Visible = _conversationSubject is null;
        _transferIn.TextureNormal = Texture("sp_07_01_14.tga");
        _transferOut.TextureNormal = Texture("sp_07_01_13.tga");
        _transferIn.Pressed += PickCard;
        _transferOut.Pressed += () => TransferOutRequested?.Invoke();

        var seatContainer = GetNode<Control>("Seats");
        for (var seatIndex = 0; seatIndex < SeatPositions.Length; seatIndex++)
        {
            AddSeat(seatContainer, seatIndex);
        }

        ReloadRoster();
    }

    private TextureButton AddFooterButton(
        string name,
        string asset,
        int x,
        MenuAction? action = null)
    {
        var button = new TextureButton
        {
            Name = name,
            AccessibilityName = name,
            Position = new Vector2(x, RosterFooterY),
            Size = new Vector2(RosterFooterSize, RosterFooterSize),
            IgnoreTextureSize = true,
            StretchMode = TextureButton.StretchModeEnum.Scale,
            TextureNormal = Texture(asset),
        };
        if (action is not null)
        {
            button.Pressed += () => ActionRequested?.Invoke(action.Value, button);
        }

        AddChild(button);

        return button;
    }

    private void AddSeat(Control container, int seatIndex)
    {
        var button = new TextureButton
        {
            Name = $"Seat{seatIndex}",
            Position = SeatPositions[seatIndex],
            Size = RosterSeatSize,
            IgnoreTextureSize = true,
            StretchMode = TextureButton.StretchModeEnum.Scale,
        };
        button.Pressed += () => ActivateSeat(seatIndex);
        container.AddChild(button);

        var selection = new TextureRect
        {
            Name = "Selection",
            Texture = Texture("sp_09_01_05.tga"),
            Visible = false,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        button.AddChild(selection);

        var portrait = new TextureRect
        {
            Name = "Portrait",
            Position = RosterPortraitPosition,
            Size = RosterPortraitSize,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        button.AddChild(portrait);

        var badge = new TextureRect
        {
            Name = "CharacterBadge",
            Position = RosterBadgePosition,
            Size = RosterBadgeSize,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        button.AddChild(badge);
        var home = new TextureRect
        {
            Name = "HomeMarker",
            Texture = Texture("sp_09_02_04.tga"),
            Position = RosterHomePosition,
            Size = RosterHomeSize,
            Visible = false,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        button.AddChild(home);
        global::System.Collections.Generic.List<global::RosterScreen.Seat> seatControls = _seats;
        global::Godot.TextureButton seatButton = button;
        global::Godot.TextureRect selectionArt = selection;
        global::Godot.TextureRect portraitArt = portrait;
        global::Godot.TextureRect badgeArt = badge;
        global::Godot.Label familyLabel = AddSeatLabel(button, "Family", SeatFamilyY);
        global::Godot.Label givenLabel = AddSeatLabel(button, "Given", SeatGivenY);
        global::Godot.Label clubLabel = AddSeatLabel(button, "Club", SeatClubY);
        global::RosterScreen.Seat seatControlsRecord = new Seat(
            seatButton,
            selectionArt,
            portraitArt,
            badgeArt,
            home,
            familyLabel,
            givenLabel,
            clubLabel);
        seatControls.Add(seatControlsRecord);
        StyleButton(button, "sp_09_01_03.bmp", "sp_09_01_04.bmp");
    }

    private static Label AddSeatLabel(Control parent, string name, int y)
    {
        var label = new Label
        {
            Name = name,
            Position = new Vector2(SeatLabelX, y),
            Size = new Vector2(SeatLabelWidth, SeatLabelHeight),
            MouseFilter = MouseFilterEnum.Ignore,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
        };
        label.AddThemeFontSizeOverride("font_size", SeatLabelFontSize);
        label.AddThemeColorOverride("font_color", RosterLabelColor);
        parent.AddChild(label);

        return label;
    }

    private void ReloadRoster()
    {
        _draft = GameSession.Instance.ActiveDetails();
        for (var seatIndex = 0; seatIndex < _seats.Count; seatIndex++)
        {
            RefreshSeat(seatIndex);
        }

        RefreshActions();
    }

    private void RefreshSeat(int seatIndex)
    {
        var seat = _seats[seatIndex];
        var teacher = seatIndex == SeatPositions.Length - 1;
        if (_draft is not null && _draft.Roster.TryGetValue(seatIndex, out var member))
        {
            bool player = seatIndex == _draft.PlayerSeat;
            seat.Button.TextureNormal = _seatArt[teacher ? (int)RosterSeatArt.Teacher : member.Gender];
            seat.Portrait.Texture = CharacterCards.PortraitTexture(member.Portrait);
            seat.Badge.Texture = player ? Texture("sp_09_02_05.tga") :
                Assets.Instance.PersonalityBadge(member.Personality);
            seat.Family.Text = member.Family;
            seat.Given.Text = member.Given;
            seat.Club.Text = _draft.Clubs[member.Club].Name;
            seat.Button.AccessibilityName = $"{member.Given} {member.Family}".StripEdges();
            var programs = GameSession.Instance.Modules?.Programs(seatIndex) ?? [];
            seat.Button.TooltipText = string.Join('\n', programs.Select(ProgramStatusText));
            CampusRosterStatus? status = _campusRoster && !_statueRoster && _conversationSubject is null
                ? ReadCampusStatus?.Invoke(seatIndex) : null;
            seat.HomeMarker.Visible = status?.AtHome == true;
            if (_campusRoster)
            {
                seat.Button.Disabled = _conversationSubject is { } eligible ? !eligible(seatIndex) : player && !_statueRoster || status is { CanTrack: false };
                seat.Button.MouseFilter = MouseFilterEnum.Stop;
                RefreshButtonArt(seat.Button);
            }

            return;
        }

        seat.Button.TextureNormal = teacher ? _emptyTeacher : _emptyStudent;
        seat.Portrait.Texture = null;
        seat.Badge.Texture = null;
        seat.HomeMarker.Hide();
        seat.Button.TooltipText = "";
        seat.Family.Text = "";
        seat.Given.Text = "";
        seat.Club.Text = "";
        seat.Button.AccessibilityName = teacher ? "Teacher seat" : $"Empty seat {seatIndex + 1}";
        if (_campusRoster)
        {
            seat.Button.Disabled = true;
            seat.Button.MouseFilter = MouseFilterEnum.Ignore;
            RefreshButtonArt(seat.Button);
            seat.Button.GetNode<TextureRect>("DisabledShade").Hide();
        }
    }

    private static string ProgramStatusText(AauProgramStatus program)
    {
        return program.Reason is { } reason ? $"{program.Name} — {reason}" : $"{program.Name} — Ready";
    }

    private void ActivateSeat(int seatIndex)
    {
        if (_statueRoster)
        {
            SelectRecordSeat(seatIndex);

            return;
        }
        if (_campusRoster)
        {
            if (_draft is not null && _draft.Roster.ContainsKey(seatIndex) &&
                (_conversationSubject?.Invoke(seatIndex) ?? ReadCampusStatus?.Invoke(seatIndex).CanTrack ?? seatIndex != _draft.PlayerSeat))
            {
                CampusTargetSelected?.Invoke(seatIndex);
            }

            return;
        }

        if (_selectPlayer)
        {
            int? previousPlayerSeat = _draft?.PlayerSeat;
            if (GameSession.Instance.TrySelectPlayer(seatIndex) && previousPlayerSeat != seatIndex)
            {
                _draft = GameSession.Instance.ActiveDetails();
                if (previousPlayerSeat is { } oldSeat)
                {
                    RefreshSeat(oldSeat);
                }

                RefreshSeat(seatIndex);
            }
            SeatClicked?.Invoke();

            return;
        }

        if (_selected >= 0)
        {
            _seats[_selected].Selection.Hide();
        }

        _selected = seatIndex;
        _seats[seatIndex].Selection.Show();
        RefreshActions();
        SeatClicked?.Invoke();
    }

    private void RefreshActions()
    {
        var occupied = _selected >= 0 && _draft?.Roster.ContainsKey(_selected) == true;
        bool editing = !_selectPlayer && !_campusRoster;
        _transferIn.Disabled = !editing || _draft is null || _selected < 0 || occupied;
        _transferOut.Disabled = !editing || !occupied;
        _clothes.Disabled = !editing || !occupied;
        _random.Disabled = !editing || _draft is null;
        RefreshButtonArt(_transferIn);
        RefreshButtonArt(_transferOut);
        RefreshButtonArt(_clothes);
        RefreshButtonArt(_random);
    }

    internal void OpenWardrobe()
    {
        if (_wardrobe is not null || _draft is null || !_draft.Roster.TryGetValue(_selected, out var member))
        {
            return;
        }

        int seat = _selected;
        _wardrobe = new WardrobeScreen
        {
            Name = "Wardrobe",
            Member = member,
            GameplayAppearance = GameSession.Instance.Modules?.ModelAppearance(seat, member),
            ProcessMode = ProcessModeEnum.Always
        };
        _wardrobe.SelectionChanged += () => CardSelected?.Invoke();
        _wardrobe.PresetCue += cue => WardrobePresetCue?.Invoke(cue);
        _wardrobe.Closed += () => WardrobeClosing?.Invoke(
            CloseWardrobe,
            false);
        _wardrobe.Applied += (clothes, all) => WardrobeClosing?.Invoke(
            () =>
        {
            GameSession.Instance.ApplyWardrobe(seat, clothes, all);
            ReloadRoster();
            CloseWardrobe();
        },
            true);
        GetViewport().GuiGetFocusOwner()?.ReleaseFocus();
        ProcessMode = ProcessModeEnum.Disabled;
        AddChild(_wardrobe);
        _wardrobe.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    private void CloseWardrobe()
    {
        _wardrobe?.Hide();
        _wardrobe?.QueueFree();
        _wardrobe = null;
        ProcessMode = ProcessModeEnum.Inherit;
        RestoreActionFocus();
    }

    private void PickCard()
    {
        if (_transferIn.Disabled || _transfer is not null || _draft is null)
        {
            return;
        }

        _transfer = new RosterTransfer
        {
            Name = "CharacterSelector",
            ProcessMode = ProcessModeEnum.Always,
            Cards = CharacterCards.Catalog(),
            Clubs = _draft.Clubs,
        };
        _transfer.Closed += ClosePicker;
        _transfer.SelectionChanged += () => PickerOpened?.Invoke();
        _transfer.ListAction += () => CardSelected?.Invoke();
        _transfer.Confirmed += () => SeatClicked?.Invoke();
        _transfer.Backed += () => PickerBacked?.Invoke();
        _transfer.Completed += TransferIn;
        GetViewport().GuiGetFocusOwner()?.ReleaseFocus();
        ProcessMode = ProcessModeEnum.Disabled;
        AddChild(_transfer);
        _transfer.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        PickerOpened?.Invoke();
    }

    private void ClosePicker()
    {
        _transfer?.Hide();
        _transfer?.QueueFree();
        _transfer = null;
        ProcessMode = ProcessModeEnum.Inherit;
        RestoreActionFocus();
    }

    private void TransferIn(RosterMember member, int club)
    {
        ClosePicker();
        bool invalid = _draft is null || _draft.Roster.ContainsKey(_selected) || club < 0 || club >= _draft.Clubs.Count;
        if (!invalid)
        {
            var saves = GameSession.Instance;
            int seat = _selected;
            var selectedMember = member with
            {
                Club = club
            };
            try
            {
                invalid = !saves.SetMember(seat, selectedMember);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                OperationFailed?.Invoke(error.Message);

                return;
            }
        }

        if (invalid)
        {
            OperationFailed?.Invoke("The character could not be added to this class.");

            return;
        }

        ReloadRoster();
        MemberChanged?.Invoke();
    }

    private void Randomize()
    {
        if (_random.Disabled || _draft is null)
        {
            return;
        }

        using var lowercase = new Expression();
        using var expressionInputs = new Godot.Collections.Array
        {
            ""
        };
        string[] parameters = ["filename"];
        lowercase.Parse("filename.to_lower()", parameters);

        string FilenameKey(RosterMember member)
        {
            expressionInputs[0] = member.CardFilename;

            return lowercase.Execute(expressionInputs).AsString();
        }

        var roster = _draft.Roster.Count == _seats.Count ? new Dictionary<int, RosterMember>() : new(_draft.Roster);
        var usedNames = roster.Values.Select(
            FilenameKey).ToHashSet();
        global::System.Collections.Generic.IEnumerable<int> vacantSeats = Enumerable.Range(0, _seats.Count).Where(
            seatIndex => !roster.ContainsKey(seatIndex));
        var vacancies = new Queue<int>(
            vacantSeats);
        var initialSize = roster.Count;
        var cards = CharacterCards.Catalog();
        for (var cardIndex = cards.Count - 1; cardIndex > 0; cardIndex--)
        {
            var swap = (int)(GD.Randi() % (uint)(cardIndex + 1));
            (cards[cardIndex], cards[swap]) = (cards[swap], cards[cardIndex]);
        }

        foreach (var card in cards)
        {
            if (vacancies.Count == 0)
            {
                break;
            }

            var names = usedNames;
            string filename = FilenameKey(card.Member);
            if (!names.Add(filename))
            {
                continue;
            }

            int maximumClubIndex = _draft.Clubs.Count - 1;
            var club = GD.RandRange(0, maximumClubIndex);
            roster[vacancies.Dequeue()] = card.Member with
            {
                Club = club
            };
        }

        if (roster.Count == initialSize)
        {
            OperationFailed?.Invoke("No unused character cards were found in data/save/Female or data/save/Male.");

            return;
        }
        try
        {
            if (!GameSession.Instance.ReplaceRoster(roster))
            {
                OperationFailed?.Invoke("The class roster could not be randomized.");

                return;
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            OperationFailed?.Invoke(error.Message);

            return;
        }

        ReloadRoster();
        MemberChanged?.Invoke();
    }

    internal bool HandlesCameraButton(InputEvent input)
    {
        return _wardrobe?.HandlesCameraButton(input) == true || _transfer?.HandlesCameraButton(input) == true;
    }

    public override void Back()
    {
        if (_recordModal is not null)
        {
            CloseRecordModal();
        }
        else if (_wardrobe is not null)
        {
            _wardrobe.Back();
        }
        else if (_transfer is not null)
        {
            _transfer.Back();
        }
        else
        {
            EmitClosed();
        }
    }

    public void TransferOut()
    {
        GameSession.Instance.RemoveMember(_selected);
        ReloadRoster();
        MemberChanged?.Invoke();
    }

    public override void RestoreActionFocus()
    {
        if (_selected >= 0)
        {
            _seats[_selected].Button.GrabFocus();
        }
    }
}
