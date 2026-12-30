using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Gameplay.Class;
using AAReborn.Rendering.Characters;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Storage.Cards;
using Godot;
using Timer = Godot.Timer;
using static AAReborn.Ui.UiStyle;

namespace AAReborn.Ui.Menus;

public partial class RosterTransfer : FormScreen
{
    private const int Rows = 5;
    private const int BadgeSize = 14;
    private const int Columns = 2;
    private const int RowPitch = 84;
    private const int RowInset = 4;
    private const int BufferedRows = Rows + 1;
    private const int GridHeight = Rows * RowPitch;
    private const int CatalogWidth = 794;
    private const int CompactWidth = 568;
    private const int GridInset = 30;
    private const int RowTextInset = 102;
    private const int MaximumBadgeWidth = (CatalogWidth - GridInset) / Columns - RowTextInset;
    private const int PreviewInset = 3;
    private const int PanelHeight = 494;
    private const int PanelTop = (RosterBars.HeaderHeight + RosterBars.FooterTop - PanelHeight) / 2;
    private static readonly Rect2 SummaryBounds = new(RosterBars.SideInset, PanelTop, 340, PanelHeight);
    private static readonly Rect2 CatalogBounds = new(1280 - RosterBars.SideInset - CatalogWidth, PanelTop, CatalogWidth, PanelHeight);

    private readonly TextureButton _advance = new()
    {
        Name = "Done",
        IgnoreTextureSize = true
    };

    private readonly Panel _browser = new()
    {
        Name = "Browser"
    };

    private readonly Panel _choices = new()
    {
        Name = "Choices"
    };

    private readonly Control _content = new()
    {
        Name = "Cards",
        MouseFilter = MouseFilterEnum.Pass
    };

    private readonly CardCover _cover = new()
    {
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        MouseFilter = MouseFilterEnum.Ignore
    };

    private readonly Button _direction = new()
    {
        Name = "Direction"
    };

    private readonly ScrollContainer _grid = new()
    {
        Name = "Grid",
        HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        FollowFocus = true,
        ScrollDeadzone = 8,
        ScrollVerticalCustomStep = RowPitch
    };

    private readonly List<Entry> _matches = [];

    private readonly Node2D _modelLayer = new()
    {
        Name = "ModelLayer"
    };

    private readonly NaturalNameOrder _naturalCompare = new();
    private readonly Texture2D?[] _portraits = new Texture2D?[BufferedRows * Columns];

    private readonly TextureButton _previous = new()
    {
        Name = "Previous",
        IgnoreTextureSize = true
    };

    private readonly Row[] _rows = new Row[BufferedRows * Columns];

    private readonly Timer _searchDelay = new()
    {
        OneShot = true,
        WaitTime = 0.15
    };

    private readonly Button _show = new()
    {
        Name = "Show",
        ClipText = true
    };

    private readonly Button _sort = new()
    {
        Name = "Sort",
        ClipText = true
    };

    private readonly Control _sortOverlay = new()
    {
        Name = "SortOverlay",
        Visible = false
    };

    private readonly Panel _stage = new()
    {
        Name = "Stage",
        Visible = false
    };

    private readonly Panel _summary = new()
    {
        Name = "Summary"
    };

    private readonly Panel _tools = new()
    {
        Name = "Tools"
    };

    private readonly Button _zoom = new()
    {
        Name = "Zoom",
        Text = "+",
        ToggleMode = true
    };

    internal FilterState Filters;

    private Entry[] _catalog = [];
    private int _club;
    private Panel _clubs = null!;
    private Label _empty = null!;
    private int _firstRow;
    private Label _name = null!;
    private CharacterPreview? _preview;
    private RosterMember? _previewMember;
    private bool _returnToClubs;
    private VScrollBar _scroll = null!;
    private LineEdit _search = null!;
    private Entry? _selected;
    private Label _trait = null!;
    private int ColumnCount => _stage.Visible ? 1 : Columns;
    internal IReadOnlyList<CharacterCardSummary> Cards { get; init; } = [];
    internal IReadOnlyList<Club> Clubs { get; init; } = [];
    internal event Action<CharacterCardSummary, int>? Completed;
    internal event Action? SelectionChanged;
    internal event Action? ListAction;
    internal event Action? Confirmed;
    internal event Action? Backed;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _naturalCompare.Dispose();

        base.Dispose(disposing);
    }

    public override void _Ready()
    {
        // DEVIATION: keep the roster behind the searchable card grid and load the live model only on request.
        ApplyControlTheme();

        var shade = new ColorRect
        {
            Color = new Color("061736c9")
        };

        AddChild(shade);
        shade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var close = new TextureButton
        {
            Name = "Cancel",
            AccessibilityName = TextFor("common.close", "Close"),
            IgnoreTextureSize = true
        };

        AddChild(close);
        var bars = new RosterBars(this, close);
        bars.Refresh(TextFor("roster.transferIn", "Transfer in"));
        close.Pressed += ClosePicker;
        AddChild(_previous);
        AddChild(_advance);
        bars.SetupFooter(_previous, RosterBars.SideInset, LayoutPreset.BottomLeft);
        bars.SetupFooter(_advance, RosterBars.RightColumn, LayoutPreset.BottomRight);
        _previous.GetNode<ColorRect>("Fill").Material = RosterBars.FooterFill(Primary.Darkened(.52f));
        _advance.GetNode<ColorRect>("Fill").Material = RosterBars.FooterFill(Primary);
        _previous.GetNode<TextureRect>("Icon").Texture = GD.Load<Texture2D>("res://game/textures/svgs/return.svg");
        _advance.GetNode<TextureRect>("Icon").Texture = GD.Load<Texture2D>("res://game/textures/svgs/in.svg");
        _previous.Pressed += Back;
        _advance.Pressed += Advance;
        BuildSummary();
        BuildBrowser();
        BuildClubs();
        BuildSortMenu();
        LayoutBrowser();
        _catalog = new Entry[Cards.Count];
        _matches.EnsureCapacity(Cards.Count);

        for (var index = 0; index < Cards.Count; index++)
        {
            CharacterCardSummary card = Cards[index];
            string name = $"{card.Family} {card.Given}".StripEdges();
            _catalog[index] = new Entry(card, name.Length == 0 ? Path.GetFileNameWithoutExtension(card.Path) : name, Assets.Instance.Personalities.DisplayName(card.Personality));
        }

        StyleBadges();
        OrderCards();
        UpdateStep();
    }

    private static TextureRect Picture() => new()
    {
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        MouseFilter = MouseFilterEnum.Ignore
    };

    private void BuildSummary()
    {
        Place(this, _summary, SummaryBounds);
        UiLayout.Anchor(_summary, LayoutPreset.Center);
        _summary.AddThemeStyleboxOverride("panel", Box(Assets.Instance.Appearance.Header.Lightened(.05f), 14, Colors.White));
        _cover.Name = "Cover";
        Place(_summary, _cover, new Rect2(55, 19, 230, 298));
        _name = Caption(_summary, "", new Rect2(12, 323, 316, 40), 22);
        _name.HorizontalAlignment = HorizontalAlignment.Center;
        _name.AddThemeColorOverride("font_color", Colors.White);
        _trait = Caption(_summary, "", new Rect2(20, 366, 300, 30));
        _trait.HorizontalAlignment = HorizontalAlignment.Center;
        _trait.AddThemeColorOverride("font_color", Primary.Lightened(.82f));
        _show.Text = TextFor("transfer.preview", "Preview");
        Place(_summary, _show, new Rect2(94, 417, 152, 48));
        _show.Pressed += ShowCharacter;

        Place(this, _stage, new Rect2(RosterBars.SideInset, PanelTop, 566, PanelHeight));
        UiLayout.Anchor(_stage, LayoutPreset.Center);
        _stage.AddThemeStyleboxOverride("panel", Box(Primary.Lightened(.78f), 14, Colors.White));
        _stage.AddChild(_modelLayer);
        GetWindow().SizeChanged += AlignPreview;
        Place(_stage, _zoom, new Rect2(502, 14, 48, 48));
        _zoom.AddThemeFontSizeOverride("font_size", 26);
        _zoom.Pressed += Zoom;
        StepButton("PreviousCard", "‹", 12, -1);
        StepButton("NextCard", "›", 506, 1);

        void StepButton(string name, string text, int left, int delta)
        {
            var button = new Button
            {
                Name = name,
                Text = text
            };

            button.AddThemeFontSizeOverride("font_size", 30);
            Place(_stage, button, new Rect2(left, 223, 48, 48));
            button.Pressed += () => StepCard(delta);
        }
    }

    private void BuildBrowser()
    {
        Place(this, _browser, CatalogBounds);
        UiLayout.Anchor(_browser, LayoutPreset.Center);
        _browser.AddThemeStyleboxOverride("panel", Box(new Color("eef5ff"), 14, Colors.White));
        _tools.AddThemeStyleboxOverride("panel", Box(Primary.Darkened(.25f), 12));
        Place(_browser, _tools, new Rect2(2, 2, CatalogWidth - 4, 60));
        var tabs = new ButtonGroup();
        AddTab(CardGender.Girl, TextFor("load.girls", "Girls"), 10);
        AddTab(CardGender.Boy, TextFor("load.boys", "Boys"), 90);
        string hint = TextFor("transfer.search", "Search by name");
        _search = Field(_tools, hint, new Rect2(170, 9, 350, 42), 0);
        _search.Name = "Search";
        _search.Text = Filters.Query;
        _search.PlaceholderText = hint;
        _search.ClearButtonEnabled = true;
        _search.AddThemeFontSizeOverride("font_size", 16);
        _search.AddThemeColorOverride("font_placeholder_color", Muted);
        AddChild(_searchDelay);
        _searchDelay.Timeout += DisplayModel;
        _search.TextChanged += text => FilterCards(text, true);
        Place(_tools, _direction, new Rect2(0, 9, 44, 42));
        _direction.AddThemeFontSizeOverride("font_size", 22);
        _direction.Pressed += ReverseOrder;
        Place(_browser, _grid, new Rect2(0, 67, CatalogWidth - 8, GridHeight));
        _grid.AddChild(_content);
        _scroll = _grid.GetVScrollBar();
        _scroll.AddThemeStyleboxOverride("scroll", Box(Edge, 6));
        _scroll.AddThemeStyleboxOverride("grabber", Box(Primary, 6));
        _scroll.AddThemeStyleboxOverride("grabber_highlight", Box(UiAppearance.Highlight, 6));
        _scroll.ValueChanged += ScrollRows;
        _empty = Caption(_browser, TextFor("transfer.empty", "No matching cards"), new Rect2(12, 233, CatalogWidth - 24, 48));
        _empty.HorizontalAlignment = HorizontalAlignment.Center;

        for (var index = 0; index < _rows.Length; index++)
            BuildRow(index);

        void AddTab(CardGender gender, string text, int left)
        {
            var tab = new Button
            {
                Name = gender.ToString(),
                Text = text,
                ToggleMode = true,
                ButtonGroup = tabs,
                ButtonPressed = Filters.Gender == gender,
                ClipText = true
            };

            Place(_tools, tab, new Rect2(left, 9, 72, 42));
            tab.Pressed += () => SwitchGender(gender);
        }
    }

    private void BuildRow(int index)
    {
        var button = new Button
        {
            Name = $"CardRow{index}",
            Visible = false,
            MouseFilter = MouseFilterEnum.Pass,
            ToggleMode = true
        };

        _content.AddChild(button);
        TextureRect portrait = Picture();
        portrait.StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered;
        Place(button, portrait, new Rect2(7, 7, 62, 62));
        Label name = Caption(button, "", new Rect2(82, 7, 260, 32), 18);
        Label badge = Caption(button, "", new Rect2(82, 41, 260, 26), BadgeSize);
        badge.HorizontalAlignment = HorizontalAlignment.Center;
        badge.ClipText = true;
        badge.MaxLinesVisible = 1;
        _rows[index] = new Row(button, portrait, name, badge);
        button.Pressed += SelectRow;

        void SelectRow()
        {
            SelectCard(_rows[index].Item!);
        }
    }

    private void LayoutBrowser()
    {
        int columns = ColumnCount;
        int width = _stage.Visible ? CompactWidth : CatalogWidth;
        _browser.OffsetLeft = CatalogBounds.End.X - width - UiLayout.Frame.X / 2;
        _browser.Size = new Vector2(width, CatalogBounds.Size.Y);
        _tools.Size = new Vector2(width - 4, 60);
        _search.Size = new Vector2(width - 398, 42);
        _sort.Position = new Vector2(width - 220, 9);
        _direction.Position = new Vector2(width - 60, 9);
        _grid.Size = new Vector2(width - 8, GridHeight);
        _empty.Size = new Vector2(width - 24, 48);
        int pitch = (width - GridInset) / columns;

        for (var index = 0; index < _rows.Length; index++)
        {
            Row row = _rows[index];
            row.Left = 12 + index % columns * pitch;

            if (row.Top >= 0)
                row.Button.Position = new Vector2(row.Left, row.Top);

            row.Button.Size = new Vector2(pitch - 8, RowPitch - RowInset * 2);
            row.Name.Size = new Vector2(pitch - RowTextInset, 32);
        }
    }

    private void BuildClubs()
    {
        _clubs = Card(this, TextFor("transfer.chooseClub", "Choose a club"), CatalogBounds);
        UiLayout.Anchor(_clubs, LayoutPreset.Center);
        _clubs.Name = "ClubPicker";
        _clubs.Hide();
        var group = new ButtonGroup();
        _clubs.Theme = new Theme();

        foreach (string state in new[]
        {
            "normal",
            "hover",
            "pressed",
            "hover_pressed"
        })
        {
            var style = (StyleBoxFlat)Theme.GetStylebox(state, "Button").Duplicate();
            style.ContentMarginLeft = style.ContentMarginRight = 16;
            _clubs.Theme.SetStylebox(state, "Button", style);
        }

        for (var index = 0; index < Clubs.Count; index++)
        {
            int slot = index;
            Club club = Clubs[index];

            var button = new Button
            {
                Name = $"ClubRow{index}",
                Text = club.Name,
                Icon = ClubIcons.ActivityIcon(club.Category),
                ExpandIcon = true,
                ClipText = true,
                Alignment = HorizontalAlignment.Left,
                ToggleMode = true,
                ButtonGroup = group
            };

            button.AddThemeConstantOverride("icon_max_width", 48);
            button.AddThemeConstantOverride("h_separation", 14);
            button.AddThemeFontSizeOverride("font_size", 21);
            Place(_clubs, button, new Rect2(18 + index % Columns * 384, 72 + index / Columns * 104, 374, 93));
            button.Pressed += Choose;

            void Choose()
            {
                _club = slot;
                SelectionChanged?.Invoke();
            }
        }
    }

    private void SwitchGender(CardGender gender)
    {
        if (Filters.Gender == gender)
            return;

        Filters.Gender = gender;
        StyleBadges();
        FilterCards(Filters.Query);
        SelectionChanged?.Invoke();
    }

    private void StyleBadges()
    {
        Color accent = Filters.Gender == CardGender.Girl ? Selection : Primary;
        StyleBoxFlat badge = Box(accent.Lightened(.86f), 13);
        Color lettering = accent.Darkened(.38f);

        foreach (Row row in _rows)
        {
            row.Badge.AddThemeStyleboxOverride("normal", badge);
            row.Badge.AddThemeColorOverride("font_color", lettering);
        }
    }

    private void BuildSortMenu()
    {
        _sort.Pressed += OpenSortMenu;
        Place(_tools, _sort, new Rect2(0, 9, 152, 42));
        Place(_sort, Decoration(GD.Load<Texture2D>("res://game/textures/svgs/dropdown_2.svg"), Ink), new Rect2(127, 12, 18, 18));
        StyleBoxFlat normal = Box(Colors.White, 8);
        StyleBoxFlat hover = Box(Primary.Lightened(.88f), 8, Primary);
        normal.ContentMarginRight = hover.ContentMarginRight = 25;
        _sort.AddThemeStyleboxOverride("normal", normal);
        _sort.AddThemeStyleboxOverride("hover", hover);
        _sort.AddThemeStyleboxOverride("pressed", hover);
        AddChild(_sortOverlay);
        _sortOverlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _sortOverlay.GuiInput += DismissSort;
        StyleBoxFlat paper = Box(new Color("f4f9ff"), 11, Edge);
        paper.ShadowColor = new Color("081f48aa");
        paper.ShadowSize = 10;
        _choices.AddThemeStyleboxOverride("panel", paper);
        Place(_sortOverlay, _choices, new Rect2(0, 0, 184, 146));
        UiLayout.Anchor(_choices, LayoutPreset.Center);
        var group = new ButtonGroup();
        AddChoice(SortColumn.Name, TextFor("transfer.name", "Name"));
        AddChoice(SortColumn.Personality, TextFor("transfer.personality", "Personality"));
        AddChoice(SortColumn.Date, TextFor("transfer.date", "Date"));
        RosterBars.BindMenuFocus(_choices);

        void AddChoice(SortColumn column, string text)
        {
            var choice = new Button
            {
                Name = column.ToString(),
                Text = text,
                ClipText = true,
                ToggleMode = true,
                ButtonGroup = group,
                ButtonPressed = column == Filters.Column
            };

            Place(_choices, choice, new Rect2(6, 6 + (int)column * 46, 172, 42));
            choice.Pressed += () => ChangeSort(column);
        }

        void DismissSort(InputEvent input)
        {
            if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                CloseSortMenu();
        }
    }

    private void OpenSortMenu()
    {
        Rect2 bounds = _sort.GetGlobalRect();
        _choices.Position = bounds.End - _sortOverlay.GlobalPosition + new Vector2(-_choices.Size.X, 5);
        _sortOverlay.Show();
        _choices.GetChild<Button>((int)Filters.Column).GrabFocus(!_sort.HasFocus(true));
        SelectionChanged?.Invoke();
    }

    private void CloseSortMenu()
    {
        bool hideFocus = GetViewport().GuiGetFocusOwner()?.HasFocus(true) != true;
        _sortOverlay.Hide();
        _sort.GrabFocus(hideFocus);
    }

    private void ChangeSort(SortColumn column)
    {
        CloseSortMenu();

        if (Filters.Column == column)
            return;

        Filters.Column = column;
        Filters.Ascending = column != SortColumn.Date;
        OrderCards();
        SelectionChanged?.Invoke();
    }

    private void ReverseOrder()
    {
        Filters.Ascending = !Filters.Ascending;
        OrderCards();
        SelectionChanged?.Invoke();
    }

    private void OrderCards()
    {
        Array.Sort(_catalog, Compare);
        _sort.Text = _choices.GetChild<Button>((int)Filters.Column).Text;
        _direction.Text = Filters.Ascending ? "↑" : "↓";
        _direction.AccessibilityName = TextFor("transfer.reverse", "Reverse sort order");
        FilterCards(Filters.Query);

        int Compare(Entry left, Entry right)
        {
            int order = Filters.Column switch
            {
                SortColumn.Name => 0,
                SortColumn.Personality => _naturalCompare.Compare(left.Personality, right.Personality),
                SortColumn.Date => left.Card.Modified.CompareTo(right.Card.Modified),
                _ => throw new InvalidOperationException()
            };

            if (order == 0)
                order = _naturalCompare.Compare(left.Name, right.Name);

            if (order == 0)
                order = _naturalCompare.Compare(left.Card.Path, right.Card.Path);

            return Filters.Ascending ? order : -order;
        }
    }

    private void FilterCards(string query, bool typing = false)
    {
        Filters.Query = query;
        _matches.Clear();
        var selected = 0;

        foreach (Entry item in _catalog)
        {
            if (item.Card.Gender != (int)Filters.Gender || !item.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                continue;

            if (ReferenceEquals(item, _selected))
                selected = _matches.Count;

            _matches.Add(item);
        }

        _empty.Visible = _matches.Count == 0;

        if (_empty.Visible && _stage.Visible)
            HidePreview();

        UpdateScroll(selected);
        RefreshRows();
        SetSelection(_matches.Count == 0 ? null : _matches[selected], typing);
    }

    private void UpdateScroll(int index)
    {
        int columns = ColumnCount;
        int count = (_matches.Count + columns - 1) / columns;
        int height = count * RowPitch;
        _content.CustomMinimumSize = new Vector2(0, height);
        // Selection needs the new range before the container's next layout pass.
        _grid.GetMinimumSize();
        _scroll.Page = GridHeight;
        _scroll.MaxValue = height;
        _grid.ScrollVertical = index / columns * RowPitch;
    }

    private void ScrollRows(double offset)
    {
        if ((int)offset / RowPitch != _firstRow)
            RefreshRows();
    }

    private void RefreshRows()
    {
        int columns = ColumnCount;
        _firstRow = _grid.ScrollVertical / RowPitch;
        int first = _firstRow * columns;
        int capacity = BufferedRows * columns;
        int visible = Math.Min(capacity, _matches.Count - first);

        // Keep each card in the same slot as it moves through the viewport, including partially visible rows.
        for (var index = 0; index < visible; index++)
        {
            Entry item = _matches[first + index];
            int slot = (first + index) % capacity;

            if (ReferenceEquals(_rows[slot].Item, item))
                continue;

            _portraits[slot] = PortraitFor(item);
        }

        for (var index = 0; index < _rows.Length; index++)
        {
            int slot = index < capacity ? (first + index) % capacity : index;
            Row row = _rows[slot];

            if (index >= visible)
            {
                if (row.Top >= 0)
                {
                    row.Button.Hide();
                    row.Top = -1;
                }

                continue;
            }

            Entry item = _matches[first + index];
            int top = RowInset + (first + index) / columns * RowPitch;

            if (row.Top < 0 || !ReferenceEquals(row.Item, item))
                row.Button.SetPressedNoSignal(ReferenceEquals(item, _selected));

            if (row.Top < 0)
                row.Button.Show();

            if (row.Top != top)
            {
                row.Top = top;
                row.Button.Position = new Vector2(row.Left, top);
            }

            if (ReferenceEquals(row.Item, item))
                continue;

            row.Item = item;
            row.Name.Text = item.Name;
            row.Button.AccessibilityName = $"{item.Name} · {item.Personality}";
            row.Portrait.Texture = _portraits[slot];
            _portraits[slot] = null;
            row.Badge.Text = item.Personality;
            float textWidth = row.Badge.GetThemeFont("font").GetStringSize(item.Personality, fontSize: BadgeSize).X;
            row.Badge.Size = new Vector2(Math.Min(MaximumBadgeWidth, textWidth + 24), 26);
        }
    }

    private Texture2D? PortraitFor(Entry item)
    {
        foreach (Row row in _rows)
        {
            if (ReferenceEquals(row.Item, item))
                return row.Portrait.Texture;
        }

        return CharacterCardImages.PngTexture(item.Card.Portrait);
    }

    private void SelectCard(Entry item)
    {
        SetSelection(item);
        ListAction?.Invoke();
    }

    private void SetSelection(Entry? item, bool typing = false)
    {
        foreach (Row row in _rows)
        {
            if (row.Top < 0)
                continue;

            if (ReferenceEquals(row.Item, item))
                row.Button.SetPressedNoSignal(true);
            else if (ReferenceEquals(row.Item, _selected))
                row.Button.SetPressedNoSignal(false);
        }

        if (ReferenceEquals(item, _selected) && item is not null)
        {
            if (!typing && !_searchDelay.IsStopped())
                DisplayModel();

            return;
        }

        _searchDelay.Stop();
        _selected = item;
        _previewMember = item?.Card.ReadPreview();
        _name.Text = item?.Name ?? "";
        _trait.Text = item?.Personality ?? "";
        _cover.ShowPng(_previewMember?.NativeCard);

        if (item is not null && _cover.Texture is null)
            _cover.Texture = PortraitFor(item);

        if (item is not null && _previewMember is null)
        {
            ShowUnavailable();

            if (_stage.Visible)
                HidePreview();

            return;
        }

        RefreshSelectionActions();

        if (!_stage.Visible)
            return;

        if (typing)
            _searchDelay.Start();
        else
            DisplayModel();
    }

    private void StepCard(int delta)
    {
        int index = (_matches.IndexOf(_selected!) + delta + _matches.Count) % _matches.Count;
        int top = index * RowPitch;
        _grid.ScrollVertical = Math.Clamp(_grid.ScrollVertical, Math.Max(0, top + RowPitch - GridHeight), top);
        SelectCard(_matches[index]);
    }

    public override void _ExitTree()
    {
        GetWindow().SizeChanged -= AlignPreview;
    }

    private void AlignPreview()
    {
        if (_preview is null)
            return;

        // Godot rounds Control positions before scaling. Keep the fractional offset on a Node2D so the texture lands on physical pixels.
        Transform2D screen = GetWindow().GetFinalTransform() * _stage.GetGlobalTransformWithCanvas();
        Vector2 origin = screen * new Vector2(PreviewInset, PreviewInset);
        _modelLayer.Position = screen.AffineInverse() * origin.Round();
        _preview.Size = (_preview.RenderSize * screen.Scale).Round() / screen.Scale;
    }

    private void ShowCharacter()
    {
        Vector2I size = (Vector2I)_stage.Size - Vector2I.One * (PreviewInset * 2);

        _preview = new CharacterPreview
        {
            Name = "CharacterPreview",
            LightingProfile = 0,
            RenderSize = size,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize
        };

        _modelLayer.AddChild(_preview);
        AlignPreview();
        _returnToClubs = _clubs.Visible;
        _clubs.Hide();
        _stage.Show();
        _summary.Hide();
        _browser.Show();
        LayoutBrowser();
        UpdateScroll(_matches.IndexOf(_selected!));
        RefreshRows();
        DisplayModel();
        UpdateStep();
        SelectionChanged?.Invoke();
    }

    private void DisplayModel()
    {
        _searchDelay.Stop();

        if (_preview is null || !_stage.Visible || _previewMember is null)
            return;

        _preview.Display(_previewMember);
        _zoom.SetPressedNoSignal(false);
        _zoom.Text = "+";
        _zoom.Disabled = !_preview.PreviewAvailable;
    }

    private void Zoom()
    {
        if (_zoom.ButtonPressed)
        {
            _preview!.FrameHead();
            _zoom.Text = "−";
        }
        else
        {
            _preview!.ResetCamera();
            _zoom.Text = "+";
        }
    }

    private void HidePreview()
    {
        _searchDelay.Stop();
        _stage.Hide();
        _preview!.QueueFree();
        _preview = null;
        _summary.Show();
        _clubs.Visible = _returnToClubs && _matches.Count > 0;
        _browser.Visible = !_clubs.Visible;
        LayoutBrowser();

        if (_matches.Count > 0)
        {
            UpdateScroll(_matches.IndexOf(_selected!));
            RefreshRows();
        }

        UpdateStep();
    }

    internal bool HandlesCameraButton(InputEvent input) => _preview?.HandlesCameraButton(input) == true;

    private void UpdateStep()
    {
        bool choosing = _clubs.Visible;
        _previous.Visible = choosing || _stage.Visible;
        RosterBars.SetFooterCaption(_previous, TextFor("common.back", "Back"));
        RosterBars.SetFooterCaption(_advance, choosing ? TextFor("roster.transferIn", "Transfer in") : TextFor("transfer.chooseClub", "Choose club"));
    }

    private void Advance()
    {
        if (_selected is null || _previewMember is null || Clubs.Count == 0)
            return;

        if (_clubs.Visible)
        {
            Completed?.Invoke(_selected.Card, _club);

            return;
        }

        if (_stage.Visible)
            HidePreview();

        if (!_clubs.Visible)
        {
            _browser.Hide();
            _clubs.Show();
            _club = 0;
            _clubs.GetNode<Button>("ClubRow0").ButtonPressed = true;
            UpdateStep();
        }

        Confirmed?.Invoke();
    }

    private void RefreshSelectionActions()
    {
        _show.Disabled = _previewMember is null;
        _advance.Disabled = _previewMember is null || Clubs.Count == 0;
        _advance.FocusMode = _advance.Disabled ? FocusModeEnum.None : FocusModeEnum.All;
        _advance.Modulate = _advance.Disabled ? UiAppearance.DisabledTint : Colors.White;
    }

    internal void ShowUnavailable()
    {
        // DEVIATION: a failed confirmation left the outdated model available for preview.
        if (_previewMember is not null)
        {
            _previewMember = null;
            _cover.ShowPng(null);
            _cover.Texture = PortraitFor(_selected!);
        }

        _trait.Text = "Card changed or removed";
        RefreshSelectionActions();
    }

    private void ClosePicker()
    {
        Backed?.Invoke();
        base.Back();
    }

    public override void Back()
    {
        Backed?.Invoke();

        if (_sortOverlay.Visible)
        {
            CloseSortMenu();
        }
        else if (_stage.Visible)
        {
            HidePreview();
        }
        else if (_clubs.Visible)
        {
            _clubs.Hide();
            _browser.Show();
            UpdateStep();
        }
        else
        {
            base.Back();
        }
    }

    public override void _Input(InputEvent input)
    {
        if (_sortOverlay.Visible)
        {
            if (input.IsActionPressed("ui_cancel"))
            {
                GetViewport().SetInputAsHandled();
                Back();
            }

            return;
        }

        if (!_browser.Visible)
            return;

        if (input is not InputEventMouseButton { Pressed: true } mouse || mouse.ButtonIndex is not (MouseButton.WheelUp or MouseButton.WheelDown))
            return;

        if (MakeInputLocal(mouse) is InputEventMouseButton local && _browser.GetRect().HasPoint(local.Position))
        {
            _grid.ScrollVertical += mouse.ButtonIndex == MouseButton.WheelUp ? -RowPitch : RowPitch;
            GetViewport().SetInputAsHandled();
        }
    }

    internal enum SortColumn
    {
        Name,
        Personality,
        Date
    }

    internal enum CardGender
    {
        Boy = 0,
        Girl = 1
    }

    internal record struct FilterState(CardGender Gender, string Query, SortColumn Column, bool Ascending);

    private sealed record Entry(CharacterCardSummary Card, string Name, string Personality);

    private sealed record Row(Button Button, TextureRect Portrait, Label Name, Label Badge)
    {
        internal Entry? Item { get; set; }
        internal int Left { get; set; }
        internal int Top { get; set; } = -1;
    }
}