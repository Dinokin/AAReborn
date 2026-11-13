using Godot;

public partial class RosterTransfer : ClassMenuScreen
{
    internal event Action<RosterMember, int>? Completed;
    internal event Action? SelectionChanged;
    internal event Action? ListAction;
    internal event Action? Confirmed;
    internal event Action? Backed;

    internal IReadOnlyList<CharacterCard> Cards
    {
        get;
        init;
    } = [];
    internal IReadOnlyList<Club> Clubs
    {
        get;
        init;
    } = [];

    private const int RowCount = 10;
    private static readonly Rect2 ListBounds = new(
        728,
        168,
        280,
        344);
    private static readonly string[] TabArt = ["sp_10_00_04.tga", "sp_10_00_03.tga"];
    private static readonly int[] SortX = [728, 813, 898];
    private static readonly string[] SortNames = ["Name", "Personality", "Date"];

    private readonly Control _picker = new()
    {
        Name = "CardPicker",
        MouseFilter = MouseFilterEnum.Ignore
    };
    private readonly Control _clubPicker = new()
    {
        Name = "ClubPicker",
        MouseFilter = MouseFilterEnum.Ignore
    };
    private readonly List<TextureButton> _rows = [];
    private readonly List<TextureRect> _clubSelections = [];
    private TextureRect _tabArt = null!;
    private TextureRect _cover = null!;
    private CharacterPreview _preview = null!;
    private TextureRect _sortIcon = null!;
    private VScrollBar _scroll = null!;
    private TextureButton _show = null!;
    private TextureButton _done = null!;
    private Label _empty = null!;
    private List<CharacterCard> _visibleCards = [];
    private CharacterCard? _selected;
    private int _club;
    private int _gender = 1;
    private int _sortColumn;
    private bool _ascending = true;

    public override void _Ready()
    {
        PrepareButtonArt();
        var backdrop = new ColorRect
        {
            Color = new Color(
                0.01f,
                0.02f,
                0.07f,
                0.65f)
        };
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(backdrop);
        AddChild(_picker);
        AddChild(_clubPicker);
        BuildCardPicker();
        BuildClubPicker();
        _clubPicker.Hide();
        FilterCards();
    }

    private void BuildCardPicker()
    {
        var previewBounds = new Rect2(
            63,
            68,
            629,
            584);
        AddArt(_picker, previewBounds, "sp_10_00_00.tga");
        AddArt(_picker, previewBounds, "sp_10_00_01.bmp");
        _preview = new CharacterPreview
        {
            Name = "CharacterPreview",
            LightingProfile = 0,
            Position = previewBounds.Position,
            Size = previewBounds.Size,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        };
        _picker.AddChild(_preview);
        AddArt(_picker, previewBounds, "sp_10_00_02.tga");

        _tabArt = AddArt(_picker, new Rect2(
            720,
            128,
            296,
            448));
        AddButton(_picker, "Girl", new Rect2(
            720,
            128,
            120,
            40)).Pressed += () => SwitchGender(1);
        AddButton(_picker, "Boy", new Rect2(
            840,
            128,
            120,
            40)).Pressed += () => SwitchGender(0);
        for (var index = 0; index < SortX.Length; index++)
        {
            var column = index;
            var bounds = new Rect2(
                SortX[index],
                168,
                index == 2 ? 86 : 85,
                24);
            AddArt(_picker, bounds, $"sp_10_00_{index + 5:00}.bmp");
            AddButton(_picker, $"Sort{SortNames[index]}", bounds).Pressed += () => SortCards(column);
        }
        _sortIcon = AddArt(_picker, new Rect2(
            0,
            168,
            24,
            24));

        _scroll = new VScrollBar
        {
            Name = "ScrollBar",
            Position = new Vector2(984, 192),
            Size = new Vector2(24, 296),
            Step = 1,
            CustomStep = 1,
            Page = RowCount,
        };
        _scroll.AddThemeStyleboxOverride("scroll", new StyleBoxEmpty());
        _scroll.AddThemeStyleboxOverride("scroll_focus", new StyleBoxEmpty());
        var grabber = new StyleBoxTexture
        {
            Texture = Texture("sp_01_02_03.tga")
        };
        foreach (var style in new[]
        {
            "grabber",
            "grabber_highlight",
            "grabber_pressed"
        })
        {
            _scroll.AddThemeStyleboxOverride(style, grabber);
        }

        _scroll.ValueChanged += _ => RefreshRows();
        _picker.AddChild(_scroll);

        var scrollUp = AddButton(_picker, "ScrollUp", new Rect2(
            984,
            168,
            24,
            24));
        scrollUp.TextureHover = Texture("sp_01_02_04.bmp");
        scrollUp.Pressed += () => _scroll.Value--;
        var scrollDown = AddButton(_picker, "ScrollDown", new Rect2(
            984,
            488,
            24,
            24));
        scrollDown.TextureHover = Texture("sp_01_02_05.bmp");
        scrollDown.Pressed += () => _scroll.Value++;

        for (var index = 0; index < RowCount; index++)
        {
            var rowIndex = index;
            var row = AddButton(_picker, $"CardRow{index}", new Rect2(
                728,
                192 + 32 * index,
                256,
                32));
            row.TextureNormal = Texture("sp_10_00_08.bmp");
            AddArt(row, new Rect2(
                0,
                0,
                256,
                32), "sp_10_00_09.tga").Name = "Selection";
            AddLabel(row, new Rect2(
                27,
                0,
                224,
                32)).Name = "Text";
            row.Pressed += () => SelectCard(rowIndex);
            _rows.Add(row);
        }

        _empty = AddLabel(_picker, new Rect2(
            728,
            208,
            256,
            32));
        _empty.Text = "No available cards";
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.AddThemeColorOverride("font_color", new Color("#e6e3ff"));
        _empty.MouseFilter = MouseFilterEnum.Pass;
        AddArt(_picker, new Rect2(
            1042,
            161,
            176,
            256), "sp_10_00_10.bmp");
        _cover = AddArt(_picker, new Rect2(
            1050,
            169,
            160,
            240));
        _cover.Name = "Cover";
        _cover.StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered;

        _show = AddRoundButton(_picker, "Show", new Vector2(764, 520));
        _show.Pressed += ShowCharacter;
        AddRoundButton(_picker, "Cancel", new Vector2(844, 520)).Pressed += Back;
        _done = AddRoundButton(_picker, "Done", new Vector2(924, 520));
        _done.Pressed += ChooseClub;
    }

    private void BuildClubPicker()
    {
        AddArt(_clubPicker, new Rect2(
            488,
            192,
            304,
            368), "sp_11_02_00.tga");
        for (var index = 0; index < Clubs.Count; index++)
        {
            var clubIndex = index;
            var club = Clubs[index];
            var row = AddButton(_clubPicker, $"ClubRow{index}", new Rect2(
                496,
                240 + 32 * index,
                288,
                32));
            row.AccessibilityName = club.Name;
            AddArt(row, new Rect2(
                0,
                0,
                32,
                32), $"sp_11_01_{club.Category:00}.tga");
            var selection = AddArt(row, new Rect2(
                32,
                0,
                256,
                32), "sp_11_00_01.tga");
            selection.Name = "Selection";
            AddLabel(row, new Rect2(
                59,
                0,
                223,
                32)).Text = club.Name;
            row.Pressed += () => SelectClub(clubIndex);
            _clubSelections.Add(selection);
        }
        AddRoundButton(_clubPicker, "ClubDone", new Vector2(704, 504)).Pressed += Finish;
    }

    private TextureRect AddArt(Control parent, Rect2 bounds, string? asset = null)
    {
        var art = new TextureRect
        {
            Position = bounds.Position,
            Size = bounds.Size,
            MouseFilter = MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            Texture = asset is null ? null : Texture(asset),
        };
        parent.AddChild(art);

        return art;
    }

    private static TextureButton AddButton(Control parent, string name, Rect2 bounds)
    {
        var button = new TextureButton
        {
            Name = name,
            AccessibilityName = name,
            Position = bounds.Position,
            Size = bounds.Size,
            IgnoreTextureSize = true,
            StretchMode = TextureButton.StretchModeEnum.Scale,
        };
        parent.AddChild(button);

        return button;
    }

    private TextureButton AddRoundButton(Control parent, string name, Vector2 position)
    {
        var button = AddButton(parent, name, new Rect2(position, new Vector2(48, 48)));
        StyleButton(button);

        return button;
    }

    private static Label AddLabel(Control parent, Rect2 bounds)
    {
        var label = new Label
        {
            Position = bounds.Position,
            Size = bounds.Size,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
        };
        label.AddThemeColorOverride("font_color", new Color("#17233b"));
        label.AddThemeFontSizeOverride("font_size", 17);
        parent.AddChild(label);

        return label;
    }

    private void SwitchGender(int gender)
    {
        if (_gender == gender)
        {
            return;
        }

        _gender = gender;
        _selected = null;
        _cover.Texture = null;
        FilterCards();
        SelectionChanged?.Invoke();
    }

    private void FilterCards()
    {
        _tabArt.Texture = Texture(TabArt[_gender]);
        _visibleCards = Cards.Where(
            card => card.Member.Gender == _gender).ToList();
        OrderCards();
        _scroll.MaxValue = Math.Max(RowCount, _visibleCards.Count);
        _scroll.SetValueNoSignal(0);
        RefreshRows();
    }

    private void SortCards(int column)
    {
        _ascending = _sortColumn == column ? !_ascending : column != 2;
        _sortColumn = column;
        OrderCards();
        var selectedIndex = _selected is null ? -1 : _visibleCards.IndexOf(_selected);
        _scroll.SetValueNoSignal(Math.Max(0, selectedIndex));
        RefreshRows();
        SelectionChanged?.Invoke();
    }

    private void OrderCards()
    {
        // The C# bindings do not expose Godot's natural string comparison.
        using var naturalCompare = new Expression();
        using var inputs = new Godot.Collections.Array
        {
            "",
            ""
        };
        naturalCompare.Parse("left.naturalnocasecmp_to(right)", ["left", "right"]);

        int CompareText(string left, string right)
        {
            inputs[0] = left;
            inputs[1] = right;

            return naturalCompare.Execute(inputs).AsInt32();
        }

        _visibleCards.Sort(
            (left, right) =>
        {
            var order = _sortColumn switch
            {
                1 => CompareText(Personality(left), Personality(right)),
                2 => left.Modified.CompareTo(right.Modified),
                _ => 0,
            };
            if (order == 0)
            {
                order = CompareText(CardName(left), CardName(right));
            }

            if (order == 0)
            {
                order = CompareText(left.Path, right.Path);
            }

            return _ascending ? order : -order;
        });

        _sortIcon.Position = new Vector2(SortX[_sortColumn] + 61, _sortIcon.Position.Y);
        _sortIcon.Texture = Texture(_ascending ? "sp_01_02_08.tga" : "sp_01_02_09.tga");
    }

    private void RefreshRows()
    {
        for (var index = 0; index < RowCount; index++)
        {
            var row = _rows[index];
            var cardIndex = (int)_scroll.Value + index;
            row.Visible = cardIndex < _visibleCards.Count;
            if (!row.Visible)
            {
                continue;
            }

            var card = _visibleCards[cardIndex];
            var personality = Personality(card);
            var name = CardName(card);
            var text = personality.Length == 0 ? name : $"[{personality}] {name}";
            row.GetNode<Label>("Text").Text = text;
            row.GetNode<TextureRect>("Selection").Visible = card == _selected;
            row.AccessibilityName = text;
        }

        _empty.Visible = _visibleCards.Count == 0;
        _show.Disabled = _done.Disabled = _selected is null;
        RefreshButtonArt(_show);
        RefreshButtonArt(_done);
    }

    private static string CardName(CharacterCard card)
    {
        return $"{card.Member.Family} {card.Member.Given}".StripEdges();
    }

    private static string Personality(CharacterCard card)
    {
        return card.Member.Personality >= 0 && card.Member.Personality < GameSettings.Personalities.Length
            ? GameSettings.Personalities[card.Member.Personality] : "";
    }

    private void SelectCard(int row)
    {
        var index = (int)_scroll.Value + row;
        if (index >= _visibleCards.Count)
        {
            return;
        }

        _selected = _visibleCards[index];
        _cover.Texture = RosterCard.CoverTexture(_selected.Member) ?? RosterCard.PortraitTexture(_selected.Member.Portrait);
        RefreshRows();
        ListAction?.Invoke();
    }

    private void ShowCharacter()
    {
        if (_selected is null)
        {
            return;
        }

        _preview.Display(_selected);
        SelectionChanged?.Invoke();
    }

    internal bool HandlesCameraButton(InputEvent input)
    {
        return _preview.HandlesCameraButton(input);
    }

    private void ChooseClub()
    {
        if (_selected is null || Clubs.Count == 0)
        {
            return;
        }

        UpdateClubSelection(0);
        _picker.Hide();
        _clubPicker.Show();
        Confirmed?.Invoke();
    }

    private void SelectClub(int index)
    {
        UpdateClubSelection(index);
        SelectionChanged?.Invoke();
    }

    private void UpdateClubSelection(int index)
    {
        _club = index;
        for (var row = 0; row < _clubSelections.Count; row++)
        {
            _clubSelections[row].Visible = row == _club;
        }
    }

    private void Finish()
    {
        if (_selected is not null)
        {
            Completed?.Invoke(_selected.Member, _club);
        }
    }

    public override void Back()
    {
        Backed?.Invoke();
        if (_clubPicker.Visible)
        {
            _clubPicker.Hide();
            _picker.Show();
        }
        else
        {
            EmitClosed();
        }
    }

    public override void _Input(InputEvent input)
    {
        if (!_picker.Visible || input is not InputEventMouseButton { Pressed: true } mouse ||
            mouse.ButtonIndex is not (MouseButton.WheelUp or MouseButton.WheelDown))
        {
            return;
        }

        if (MakeInputLocal(mouse) is InputEventMouseButton local && ListBounds.HasPoint(local.Position))
        {
            _scroll.Value += mouse.ButtonIndex == MouseButton.WheelUp ? -1 : 1;
            GetViewport().SetInputAsHandled();
        }
    }
}
