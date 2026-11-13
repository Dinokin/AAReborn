using Godot;

public partial class RosterScreen : ClassMenuScreen
{
    private sealed record Seat(
        TextureButton Button,
        TextureRect Selection,
        TextureRect Portrait,
        TextureRect Badge,
        Label Family,
        Label Given,
        Label Club);

    public event Action<string>? OperationFailed;
    public event Action? TransferOutRequested;
    public event Action? MemberChanged;
    public event Action<string, Control>? ActionRequested;
    public event Action? PickerOpened;
    public event Action? PickerBacked;
    public event Action? CardSelected;
    public event Action? SeatClicked;
    internal event Action<int>? CampusTargetSelected;
    internal event Action<Action, bool>? WardrobeClosing;
    internal event Action<int>? WardrobePresetCue;

    private static readonly Vector2[] SeatPositions =
    [
        new(983, 92), new(983, 200), new(983, 308), new(983, 416), new(983, 524),
        new(759, 92), new(759, 200), new(759, 308), new(759, 416), new(759, 524),
        new(535, 200), new(535, 308), new(535, 416), new(535, 524),
        new(311, 92), new(311, 200), new(311, 308), new(311, 416), new(311, 524),
        new(87, 92), new(87, 200), new(87, 308), new(87, 416), new(87, 524),
        new(535, 92),
    ];

    private readonly List<Seat> _seats = [];
    private readonly Texture2D?[] _memberArt = new Texture2D?[3];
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
                8,
                "quit");
            AddFooterButton(
                "Title",
                "sp_07_01_01.tga",
                80,
                "title");
            AddFooterButton(
                "Load",
                "sp_07_01_03.tga",
                152,
                "load");
            AddFooterButton(
                "Config",
                "sp_07_01_16.tga",
                224,
                "config");
        }
        _clothes = AddFooterButton("Clothes", "sp_07_01_12.tga", 936);
        _clothes.Pressed += () =>
        {
            if (!_clothes.Disabled)
            {
                ActionRequested?.Invoke("clothes", _clothes);
            }
        };
        _random = AddFooterButton("Random", "sp_07_01_15.tga", 1152);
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

        _selectPlayer = !_campusRoster && ClassSaves.Instance.IsMorning;
        _clothes.Visible = _transferIn.Visible = _transferOut.Visible = _random.Visible = !_selectPlayer && !_campusRoster;

        _emptyStudent = Texture("sp_09_01_06.bmp");
        _emptyTeacher = Texture("sp_09_01_07.bmp");
        for (var index = 0; index < _memberArt.Length; index++)
        {
            _memberArt[index] = Texture($"sp_09_01_{index:00}.tga");
        }

        var cancel = GetNode<TextureButton>("Cancel");
        cancel.TextureNormal = Texture("sp_07_01_08.tga");
        cancel.Visible = _conversationSubject is null;
        _transferIn.TextureNormal = Texture("sp_07_01_14.tga");
        _transferOut.TextureNormal = Texture("sp_07_01_13.tga");
        _transferIn.Pressed += PickCard;
        _transferOut.Pressed += () => TransferOutRequested?.Invoke();

        var seatContainer = GetNode<Control>("Seats");
        for (var index = 0; index < SeatPositions.Length; index++)
        {
            AddSeat(seatContainer, index);
        }

        ReloadRoster();
    }

    private TextureButton AddFooterButton(
        string name,
        string asset,
        int x,
        string? action = null)
    {
        var button = new TextureButton
        {
            Name = name,
            AccessibilityName = name,
            Position = new Vector2(x, 664),
            Size = new Vector2(48, 48),
            IgnoreTextureSize = true,
            StretchMode = TextureButton.StretchModeEnum.Scale,
            TextureNormal = Texture(asset),
        };
        if (action is not null)
        {
            button.Pressed += () => ActionRequested?.Invoke(action, button);
        }

        AddChild(button);

        return button;
    }

    private void AddSeat(Control container, int index)
    {
        var button = new TextureButton
        {
            Name = $"Seat{index}",
            Position = SeatPositions[index],
            Size = new Vector2(210, 101),
            IgnoreTextureSize = true,
            StretchMode = TextureButton.StretchModeEnum.Scale,
        };
        button.Pressed += () => ActivateSeat(index);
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
            Position = new Vector2(9, 9),
            Size = new Vector2(70, 84),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        button.AddChild(portrait);

        var badge = new TextureRect
        {
            Name = "CharacterBadge",
            Position = new Vector2(4, 4),
            Size = new Vector2(28, 28),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        button.AddChild(badge);
        _seats.Add(new Seat(
            button,
            selection,
            portrait,
            badge,
            AddSeatLabel(button, "Family", 29),
            AddSeatLabel(button, "Given", 50),
            AddSeatLabel(button, "Club", 71)));
        if (_campusRoster)
        {
            StyleButton(button, "sp_09_01_03.bmp", "sp_09_01_04.bmp");
        }
    }

    private static Label AddSeatLabel(Control parent, string name, int y)
    {
        var label = new Label
        {
            Name = name,
            Position = new Vector2(88, y),
            Size = new Vector2(114, 20),
            MouseFilter = MouseFilterEnum.Ignore,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
        };
        label.AddThemeFontSizeOverride("font_size", 17);
        label.AddThemeColorOverride("font_color", new Color("#17233b"));
        parent.AddChild(label);

        return label;
    }

    private void ReloadRoster()
    {
        _draft = ClassSaves.Instance.ActiveDetails();
        for (var index = 0; index < _seats.Count; index++)
        {
            RefreshSeat(index);
        }

        RefreshActions();
    }

    private void RefreshSeat(int index)
    {
        var seat = _seats[index];
        var teacher = index == SeatPositions.Length - 1;
        if (_draft is not null && _draft.Roster.TryGetValue(index, out var member))
        {
            bool player = index == _draft.PlayerSeat;
            seat.Button.TextureNormal = _memberArt[teacher ? 2 : member.Gender];
            seat.Portrait.Texture = RosterCard.PortraitTexture(member.Portrait);
            seat.Badge.Texture = player ? Texture("sp_09_02_05.tga") :
                Assets.Instance.PersonalityBadge(member.Personality);
            seat.Family.Text = member.Family;
            seat.Given.Text = member.Given;
            seat.Club.Text = _draft.Clubs[member.Club].Name;
            seat.Button.AccessibilityName = $"{member.Given} {member.Family}".StripEdges();
            if (_campusRoster)
            {
                seat.Button.Disabled = _conversationSubject is { } eligible ? !eligible(index) : player && !_statueRoster;
                seat.Button.MouseFilter = MouseFilterEnum.Stop;
                RefreshButtonArt(seat.Button);
            }

            return;
        }

        seat.Button.TextureNormal = teacher ? _emptyTeacher : _emptyStudent;
        seat.Portrait.Texture = null;
        seat.Badge.Texture = null;
        seat.Family.Text = "";
        seat.Given.Text = "";
        seat.Club.Text = "";
        seat.Button.AccessibilityName = teacher ? "Teacher seat" : $"Empty seat {index + 1}";
        if (_campusRoster)
        {
            seat.Button.Disabled = true;
            seat.Button.MouseFilter = MouseFilterEnum.Ignore;
            RefreshButtonArt(seat.Button);
            seat.Button.GetNode<TextureRect>("DisabledShade").Hide();
        }
    }

    private void ActivateSeat(int index)
    {
        if (_statueRoster)
        {
            SelectRecordSeat(index);

            return;
        }
        if (_campusRoster)
        {
            if (_draft is not null && _draft.Roster.ContainsKey(index) &&
                (_conversationSubject?.Invoke(index) ?? index != _draft.PlayerSeat))
            {
                CampusTargetSelected?.Invoke(index);
            }

            return;
        }

        if (_selectPlayer)
        {
            int? previous = _draft?.PlayerSeat;
            if (ClassSaves.Instance.TrySelectPlayer(index) && previous != index)
            {
                _draft = ClassSaves.Instance.ActiveDetails();
                if (previous is { } oldSeat)
                {
                    RefreshSeat(oldSeat);
                }

                RefreshSeat(index);
            }
            SeatClicked?.Invoke();

            return;
        }

        if (_selected >= 0)
        {
            _seats[_selected].Selection.Hide();
        }

        _selected = index;
        _seats[index].Selection.Show();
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
            ProcessMode = ProcessModeEnum.Always
        };
        _wardrobe.SelectionChanged += () => CardSelected?.Invoke();
        _wardrobe.PresetCue += cue => WardrobePresetCue?.Invoke(cue);
        _wardrobe.Closed += () => WardrobeClosing?.Invoke(CloseWardrobe, false);
        _wardrobe.Applied += (clothes, all) => WardrobeClosing?.Invoke(
            () =>
        {
            ClassSaves.Instance.ApplyWardrobe(seat, clothes, all);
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
            Cards = RosterCard.Catalog(),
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
        if (_draft is null || _draft.Roster.ContainsKey(_selected) || club < 0 || club >= _draft.Clubs.Count ||
            !ClassSaves.Instance.SetMember(_selected, member with
            {
                Club = club
            }))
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
        using var input = new Godot.Collections.Array
        {
            ""
        };
        lowercase.Parse("filename.to_lower()", ["filename"]);

        string FilenameKey(RosterMember member)
        {
            input[0] = member.CardFilename;

            return lowercase.Execute(input).AsString();
        }

        var roster = _draft.Roster.Count == _seats.Count ? new Dictionary<int, RosterMember>() : new(_draft.Roster);
        var usedNames = roster.Values.Select(FilenameKey).ToHashSet();
        var vacancies = new Queue<int>(
            Enumerable.Range(0, _seats.Count).Where(
                index => !roster.ContainsKey(index)));
        var initialSize = roster.Count;
        var cards = RosterCard.Catalog();
        for (var index = cards.Count - 1; index > 0; index--)
        {
            var swap = (int)(GD.Randi() % (uint)(index + 1));
            (cards[index], cards[swap]) = (cards[swap], cards[index]);
        }

        foreach (var card in cards)
        {
            if (vacancies.Count == 0)
            {
                break;
            }

            if (!usedNames.Add(FilenameKey(card.Member)))
            {
                continue;
            }

            var club = GD.RandRange(0, _draft.Clubs.Count - 1);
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
        if (!ClassSaves.Instance.ReplaceRoster(roster))
        {
            OperationFailed?.Invoke("The class roster could not be randomized.");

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
        ClassSaves.Instance.RemoveMember(_selected);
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
