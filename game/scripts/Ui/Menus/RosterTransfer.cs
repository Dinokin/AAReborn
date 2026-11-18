using Godot;

public partial class RosterTransfer : ClassMenuScreen
{
    private enum SortColumn
    {
        Name = 0,
        Personality = 1,
        Date = 2,
    }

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

    private const float TransferBackdropOpacity = .65f;
    private const int DateSortColumnWidth = 86;
    private const int OtherSortColumnWidth = 85;
    private const int SortHeaderTop = 168;
    private const int SortHeaderHeight = 24;
    private const int FirstSortHeaderArt = 5;
    private const int TransferListTop = 192;
    private const int TransferRowHeight = 32;
    private const int TransferListLeft = 728;
    private const int TransferListWidth = 256;
    private const int TransferClubTop = 240;
    private const int TransferClubLeft = 496;
    private const int TransferClubWidth = 288;
    private const int TransferLabelFontSize = 17;
    private const int SortArrowInset = 61;
    private static readonly Vector2 TransferScrollPosition = new(984, 192);
    private static readonly Vector2 TransferScrollSize = new(24, 296);
    private static readonly Vector2 TransferShowPosition = new(764, 520);
    private static readonly Vector2 TransferCancelPosition = new(844, 520);
    private static readonly Vector2 TransferDonePosition = new(924, 520);
    private static readonly Vector2 TransferClubDonePosition = new(704, 504);
    private static readonly Vector2 TransferRoundButtonSize = new(48, 48);
    private static readonly Color TransferEmptyTextColor = new("#e6e3ff");
    private static readonly Color TransferLabelColor = new("#17233b");
    private static readonly Rect2 TransferPreviewBounds = new(
        63,
        68,
        629,
        584);
    private static readonly Rect2 TransferTabsBounds = new(
        720,
        128,
        296,
        448);
    private static readonly Rect2 TransferGirlTabBounds = new(
        720,
        128,
        120,
        40);
    private static readonly Rect2 TransferBoyTabBounds = new(
        840,
        128,
        120,
        40);
    private static readonly Rect2 TransferSortIconBounds = new(
        0,
        168,
        24,
        24);
    private static readonly Rect2 TransferScrollUpBounds = new(
        984,
        168,
        24,
        24);
    private static readonly Rect2 TransferScrollDownBounds = new(
        984,
        488,
        24,
        24);
    private static readonly Rect2 TransferRowSelectionBounds = new(
        0,
        0,
        256,
        32);
    private static readonly Rect2 TransferRowTextBounds = new(
        27,
        0,
        224,
        32);
    private static readonly Rect2 TransferEmptyBounds = new(
        728,
        208,
        256,
        32);
    private static readonly Rect2 TransferCoverFrameBounds = new(
        1042,
        161,
        176,
        256);
    private static readonly Rect2 TransferCoverBounds = new(
        1050,
        169,
        160,
        240);
    private static readonly Rect2 TransferClubPanelBounds = new(
        488,
        192,
        304,
        368);
    private static readonly Rect2 TransferClubIconBounds = new(
        0,
        0,
        32,
        32);
    private static readonly Rect2 TransferClubSelectionBounds = new(
        32,
        0,
        256,
        32);
    private static readonly Rect2 TransferClubTextBounds = new(
        59,
        0,
        223,
        32);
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
    private SortColumn _sortColumn;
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
                TransferBackdropOpacity)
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
        var previewBounds = TransferPreviewBounds;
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

        _tabArt = AddArt(_picker, TransferTabsBounds);
        AddButton(_picker, "Girl", TransferGirlTabBounds).Pressed += () => SwitchGender(1);
        AddButton(_picker, "Boy", TransferBoyTabBounds).Pressed += () => SwitchGender(0);
        for (var sortHeaderIndex = 0; sortHeaderIndex < SortX.Length; sortHeaderIndex++)
        {
            var column = (SortColumn)sortHeaderIndex;
            float sortHeaderX = SortX[sortHeaderIndex];
            float sortHeaderWidth = sortHeaderIndex == (int)SortColumn.Date ? DateSortColumnWidth : OtherSortColumnWidth;
            var bounds = new Rect2(
                sortHeaderX,
                SortHeaderTop,
                sortHeaderWidth,
                SortHeaderHeight);
            global::Godot.Control headerParent = _picker;
            global::Godot.Rect2 headerBounds = bounds;
            string sortHeaderArt = $"sp_10_00_{sortHeaderIndex + FirstSortHeaderArt:00}.bmp";
            AddArt(headerParent, headerBounds, sortHeaderArt);
            string sortName = $"Sort{SortNames[sortHeaderIndex]}";
            AddButton(_picker, sortName, bounds).Pressed += () => SortCards(column);
        }
        _sortIcon = AddArt(_picker, TransferSortIconBounds);

        _scroll = new VScrollBar
        {
            Name = "ScrollBar",
            Position = TransferScrollPosition,
            Size = TransferScrollSize,
            Step = 1,
            CustomStep = 1,
            Page = RowCount,
        };
        var scrollStyle = new StyleBoxEmpty();
        _scroll.AddThemeStyleboxOverride("scroll", scrollStyle);
        var scrollFocusStyle = new StyleBoxEmpty();
        _scroll.AddThemeStyleboxOverride("scroll_focus", scrollFocusStyle);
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

        var scrollUp = AddButton(_picker, "ScrollUp", TransferScrollUpBounds);
        scrollUp.TextureHover = Texture("sp_01_02_04.bmp");
        scrollUp.Pressed += () => _scroll.Value--;
        var scrollDown = AddButton(_picker, "ScrollDown", TransferScrollDownBounds);
        scrollDown.TextureHover = Texture("sp_01_02_05.bmp");
        scrollDown.Pressed += () => _scroll.Value++;

        for (var rowPosition = 0; rowPosition < RowCount; rowPosition++)
        {
            var rowIndex = rowPosition;
            global::Godot.Control rowParent = _picker;
            string rowNodeName = $"CardRow{rowPosition}";
            float rowY = TransferListTop + TransferRowHeight * rowPosition;
            global::Godot.Rect2 rowBounds = new Rect2(
                TransferListLeft,
                rowY,
                TransferListWidth,
                TransferRowHeight);
            var rowButton = AddButton(rowParent, rowNodeName, rowBounds);
            rowButton.TextureNormal = Texture("sp_10_00_08.bmp");
            AddArt(rowButton, TransferRowSelectionBounds, "sp_10_00_09.tga").Name = "Selection";
            AddLabel(rowButton, TransferRowTextBounds).Name = "Text";
            rowButton.Pressed += () => SelectCard(rowIndex);
            _rows.Add(rowButton);
        }

        _empty = AddLabel(_picker, TransferEmptyBounds);
        _empty.Text = "No available cards";
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.AddThemeColorOverride("font_color", TransferEmptyTextColor);
        _empty.MouseFilter = MouseFilterEnum.Pass;
        AddArt(_picker, TransferCoverFrameBounds, "sp_10_00_10.bmp");
        _cover = AddArt(_picker, TransferCoverBounds);
        _cover.Name = "Cover";
        _cover.StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered;

        _show = AddRoundButton(_picker, "Show", TransferShowPosition);
        _show.Pressed += ShowCharacter;
        AddRoundButton(_picker, "Cancel", TransferCancelPosition).Pressed += Back;
        _done = AddRoundButton(_picker, "Done", TransferDonePosition);
        _done.Pressed += ChooseClub;
    }

    private void BuildClubPicker()
    {
        AddArt(_clubPicker, TransferClubPanelBounds, "sp_11_02_00.tga");
        for (var clubArrayIndex = 0; clubArrayIndex < Clubs.Count; clubArrayIndex++)
        {
            var clubIndex = clubArrayIndex;
            var club = Clubs[clubArrayIndex];
            global::Godot.Control clubRowsParent = _clubPicker;
            string clubRowName = $"ClubRow{clubArrayIndex}";
            float clubRowY = TransferClubTop + TransferRowHeight * clubArrayIndex;
            global::Godot.Rect2 clubRowBounds = new Rect2(
                TransferClubLeft,
                clubRowY,
                TransferClubWidth,
                TransferRowHeight);
            var clubRow = AddButton(clubRowsParent, clubRowName, clubRowBounds);
            clubRow.AccessibilityName = club.Name;
            global::Godot.Control clubIconParent = clubRow;
            global::Godot.Rect2 clubIconBounds = TransferClubIconBounds;
            string clubCategoryArt = $"sp_11_01_{club.Category:00}.tga";
            AddArt(clubIconParent, clubIconBounds, clubCategoryArt);
            var selection = AddArt(clubRow, TransferClubSelectionBounds, "sp_11_00_01.tga");
            selection.Name = "Selection";
            AddLabel(clubRow, TransferClubTextBounds).Text = club.Name;
            clubRow.Pressed += () => SelectClub(clubIndex);
            _clubSelections.Add(selection);
        }
        AddRoundButton(_clubPicker, "ClubDone", TransferClubDonePosition).Pressed += Finish;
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
        var bounds = new Rect2(position, TransferRoundButtonSize);
        var button = AddButton(parent, name, bounds);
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
        label.AddThemeColorOverride("font_color", TransferLabelColor);
        label.AddThemeFontSizeOverride("font_size", TransferLabelFontSize);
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

    private void SortCards(SortColumn column)
    {
        _ascending = _sortColumn == column ? !_ascending : column != SortColumn.Date;
        _sortColumn = column;
        OrderCards();
        var selectedIndex = _selected is null ? -1 : _visibleCards.IndexOf(_selected);
        global::Godot.VScrollBar cardScroll = _scroll;
        double selectedCardOffset = Math.Max(0, selectedIndex);
        cardScroll.SetValueNoSignal(selectedCardOffset);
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
        string[] parameters = ["left", "right"];
        naturalCompare.Parse("left.naturalnocasecmp_to(right)", parameters);

        int CompareText(string left, string right)
        {
            inputs[0] = left;
            inputs[1] = right;

            return naturalCompare.Execute(inputs).AsInt32();
        }

        _visibleCards.Sort(
            (left, right) =>
        {
            int order;
            switch (_sortColumn)
            {
                case SortColumn.Name:
                    order = 0;
                    break;
                case SortColumn.Personality:
                    string leftPersonality = Personality(left);
                    string rightPersonality = Personality(right);
                    order = CompareText(leftPersonality, rightPersonality);
                    break;
                case SortColumn.Date:
                    order = left.Modified.CompareTo(right.Modified);
                    break;
                default:
                    order = 0;
                    break;
            }
            if (order == 0)
            {
                string leftName = CardName(left);
                string rightName = CardName(right);
                order = CompareText(leftName, rightName);
            }

            if (order == 0)
            {
                order = CompareText(left.Path, right.Path);
            }

            return _ascending ? order : -order;
        });

        var sortIcon = _sortIcon;
        int sortX = SortX[(int)_sortColumn] + SortArrowInset;
        float sortY = _sortIcon.Position.Y;
        sortIcon.Position = new Vector2(sortX, sortY);
        string sortArt = _ascending ? "sp_01_02_08.tga" : "sp_01_02_09.tga";
        _sortIcon.Texture = Texture(sortArt);
    }

    private void RefreshRows()
    {
        for (var rowIndex = 0; rowIndex < RowCount; rowIndex++)
        {
            var rowButton = _rows[rowIndex];
            var cardIndex = (int)_scroll.Value + rowIndex;
            rowButton.Visible = cardIndex < _visibleCards.Count;
            if (!rowButton.Visible)
            {
                continue;
            }

            var card = _visibleCards[cardIndex];
            var personality = Personality(card);
            var name = CardName(card);
            var text = personality.Length == 0 ? name : $"[{personality}] {name}";
            rowButton.GetNode<Label>("Text").Text = text;
            rowButton.GetNode<TextureRect>("Selection").Visible = card == _selected;
            rowButton.AccessibilityName = text;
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

    private void SelectCard(int rowIndex)
    {
        var cardIndex = (int)_scroll.Value + rowIndex;
        if (cardIndex >= _visibleCards.Count)
        {
            return;
        }

        _selected = _visibleCards[cardIndex];
        _cover.Texture = CharacterCards.CoverTexture(_selected.Member) ?? CharacterCards.PortraitTexture(_selected.Member.Portrait);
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

    private void SelectClub(int clubIndex)
    {
        UpdateClubSelection(clubIndex);
        SelectionChanged?.Invoke();
    }

    private void UpdateClubSelection(int clubIndex)
    {
        _club = clubIndex;
        for (var clubRowIndex = 0; clubRowIndex < _clubSelections.Count; clubRowIndex++)
        {
            _clubSelections[clubRowIndex].Visible = clubRowIndex == _club;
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
