using AAReborn.AssetLoading;
using AAReborn.Gameplay;
using AAReborn.Storage.Saves;
using Godot;
using GodotArray = Godot.Collections.Array;

namespace AAReborn.Ui.Menus;

public partial class LoadGameScreen : ClassSetupScreen
{
    private const int RowCount = 7;
    private const int RowHeight = 42;
    private const int DateLabelLength = 16;
    private const int MillisecondsPerSecond = 1000;
    private const int SecondsPerMinute = 60;
    private const int SecondsPerHour = 3600;
    private static readonly Rect2 ListBounds = new(225, 196, 526, 352);
    private readonly Expression _compareNames = new();
    private readonly List<Entry> _records = [];

    private readonly Row[] _rows = new Row[RowCount];

    private readonly VScrollBar _scroll = new()
    {
        Name = "Scroll",
        Step = 1,
        Page = RowCount
    };

    private bool _ascending;
    private Label _boys = null!;
    private Label _className = null!;
    private Button _delete = null!;
    private Label _girls = null!;
    private Label _playtime = null!;
    private Label _saved = null!;
    private Entry? _selected;
    private bool _sortByDate = true;
    private Button _sortDate = null!;
    private Button _sortName = null!;
    private Label _status = null!;

    public event Action<ClassSave>? LoadRequested;
    public event Action? DeleteRequested;
    public event Action<string>? OperationFailed;
    public event Action? ListAction;

    public override void _Ready()
    {
        string title = TextFor("title.load_game", "Load Game");
        BuildFrame(title, title, new Vector2(912, 594));
        _compareNames.Parse("a.naturalnocasecmp_to(b)", ["a", "b"]);
        Panel list = Card(this, "", ListBounds);
        UiLayout.Anchor(list, LayoutPreset.Center);
        list.Name = "List";
        _sortName = SortButton(list, "SortName", new Rect2(7, 7, 296, 40));
        _sortDate = SortButton(list, "SortDate", new Rect2(309, 7, 210, 40));
        _sortName.Pressed += () => Sort(false);
        _sortDate.Pressed += () => Sort(true);
        _status = Caption(list, "", new Rect2(10, 181, 506, 44));
        _status.HorizontalAlignment = HorizontalAlignment.Center;
        StyleBoxFlat stripe = Box(new Color("e2effa"), 4);
        StyleBoxFlat plain = Box(new Color("f2f8fc"), 4);

        for (var index = 0; index < RowCount; index++)
        {
            int slot = index;

            var button = new Button
            {
                Name = $"SaveRow{index}",
                ToggleMode = true
            };

            button.AddThemeStyleboxOverride("normal", index % 2 == 0 ? plain : stripe);
            Place(list, button, new Rect2(4, 54 + index * RowHeight, 503, RowHeight - 1));
            Label name = Caption(button, "", new Rect2(16, 0, 294, RowHeight), 16);
            Label date = Caption(button, "", new Rect2(317, 0, 182, RowHeight), 15);
            date.RemoveThemeFontOverride("font");
            _rows[index] = new Row(button, name, date);
            button.Pressed += () => SelectRow(slot);
        }

        _scroll.AddThemeStyleboxOverride("scroll", Box(new Color("ccdef2"), 6));
        _scroll.AddThemeStyleboxOverride("grabber", Box(Primary.Lightened(.25f), 6));
        _scroll.AddThemeStyleboxOverride("grabber_highlight", Box(Primary, 6));
        _scroll.AddThemeStyleboxOverride("grabber_pressed", Box(UiAppearance.Highlight, 6));
        Place(list, _scroll, new Rect2(508, 54, 14, RowHeight * RowCount));
        _scroll.ValueChanged += _ => RefreshRows();

        Panel details = Card(this, TextFor("load.details", "Class details"), new Rect2(769, 196, 286, 352));
        UiLayout.Anchor(details, LayoutPreset.Center);
        details.Name = "Details";
        _className = Caption(details, "", new Rect2(18, 60, 250, 72));
        _className.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _className.MaxLinesVisible = 3;
        _saved = Caption(details, "", new Rect2(18, 132, 250, 25), 15);
        _saved.AddThemeColorOverride("font_color", Muted);
        _girls = Detail(details, TextFor("load.girls", "Girls"), Selection, 166);
        _boys = Detail(details, TextFor("load.boys", "Boys"), Primary, 224);
        _playtime = Detail(details, TextFor("load.playtime", "Playtime"), Gold, 282);

        _delete = new Button
        {
            Name = "Delete",
            Text = TextFor("load.delete", "Delete").ToUpperInvariant(),
            ClipText = true
        };

        Place(this, _delete, new Rect2(ListBounds.Position.X, 569, 176, 50));
        UiLayout.Anchor(_delete, LayoutPreset.Center);
        var danger = new Color("aa2244");
        _delete.AddThemeStyleboxOverride("normal", Box(new Color("fff3f5"), 25, danger));
        _delete.AddThemeStyleboxOverride("hover", Box(danger, 25, Colors.White));
        _delete.AddThemeStyleboxOverride("focus", Box(Colors.Transparent, 25, Gold));
        _delete.AddThemeStyleboxOverride("pressed", Box(danger.Darkened(.24f), 25, Colors.White));
        _delete.AddThemeStyleboxOverride("disabled", Box(new Color("ccd9ea"), 25, Edge));
        _delete.AddThemeColorOverride("font_color", danger);
        _delete.AddThemeColorOverride("font_focus_color", danger);
        _delete.AddThemeColorOverride("font_hover_color", Colors.White);
        _delete.AddThemeColorOverride("font_pressed_color", Colors.White);
        _delete.Pressed += () => DeleteRequested?.Invoke();
        Done.Pressed += LoadSelected;
        ReloadCatalog();
    }

    private Button SortButton(Control list, string name, Rect2 bounds)
    {
        var button = new Button
        {
            Name = name,
            Alignment = HorizontalAlignment.Left,
            ClipText = true
        };

        StyleBoxFlat normal = Box(new Color("ffffff19"), 7, new Color("ffffff55"));
        normal.ContentMarginLeft = 13;
        StyleBoxFlat hover = Box(Primary, 7, Colors.White);
        hover.ContentMarginLeft = 13;
        button.AddThemeStyleboxOverride("normal", normal);
        button.AddThemeStyleboxOverride("hover", hover);
        button.AddThemeStyleboxOverride("pressed", hover);
        WhiteText(button);
        button.AddThemeColorOverride("font_pressed_color", Gold);
        Place(list, button, bounds);

        return button;
    }

    private Label Detail(Control panel, string title, Color bullet, int top)
    {
        Place(panel, new ColorRect
        {
            Color = Edge
        }, new Rect2(18, top, 250, 1));

        Caption(panel, "●", new Rect2(18, top, 21, 58), 14).AddThemeColorOverride("font_color", bullet);
        Caption(panel, title, new Rect2(39, top, 112, 58), 16).RemoveThemeFontOverride("font");
        Label detail = Caption(panel, "", new Rect2(151, top, 117, 58), 18);
        detail.HorizontalAlignment = HorizontalAlignment.Right;

        return detail;
    }

    private async void ReloadCatalog(bool restoreFocus = false)
    {
        string? previous = _selected?.Save.Id;
        _records.Clear();
        _selected = null;
        RefreshDetails();
        RefreshRows();
        _status.Text = TextFor("load.loading", "Loading…");
        List<ClassSaveSummary> records = await Task.Run(ClassSaveStore.Catalog);

        if (!IsInstanceValid(this) || !IsInsideTree())
            return;

        string year = TextFor("new.year", "Year");
        string group = TextFor("load.class", "Class");
        long offset = Time.GetTimeZoneFromSystem()["bias"].AsInt64() * SecondsPerMinute;
        _records.EnsureCapacity(records.Count);

        foreach (ClassSaveSummary save in records)
        {
            var name = $"{save.University} {year} {save.Year} {group} {save.ClassNumber}";
            string date = Time.GetDatetimeStringFromUnixTime(save.SavedAt + offset, true).Left(DateLabelLength);
            var entry = new Entry(save, name, date);
            _records.Add(entry);

            if (save.Id == previous)
                _selected = entry;
        }

        _status.Text = TextFor("load.empty", "No readable class saves");
        _scroll.MaxValue = Math.Max(RowCount, _records.Count);
        OrderRecords();
        RefreshDetails();

        if (restoreFocus)
        {
            if (_selected is null)
                Cancel.GrabFocus();
            else
                _rows[_records.IndexOf(_selected) - (int)_scroll.Value].Button.GrabFocus();
        }
    }

    private void OrderRecords()
    {
        using GodotArray? names = _sortByDate
            ? null
            : new GodotArray
            {
                "",
                ""
            };

        _records.Sort(Compare);
        string arrow = _ascending ? "  ▲" : "  ▼";
        _sortName.AddThemeColorOverride("font_color", _sortByDate ? Colors.White : Gold);
        _sortDate.AddThemeColorOverride("font_color", _sortByDate ? Gold : Colors.White);
        _sortName.Text = TextFor("load.name", "Class name") + (_sortByDate ? "  ↕" : arrow);
        _sortDate.Text = TextFor("load.saved", "Last saved") + (_sortByDate ? arrow : "  ↕");

        if (_selected is not null)
        {
            int index = _records.IndexOf(_selected);
            _scroll.SetValueNoSignal(Math.Clamp((int)_scroll.Value, Math.Max(0, index - RowCount + 1), index));
        }

        RefreshRows();

        int Compare(Entry first, Entry second)
        {
            int order;

            if (_sortByDate)
            {
                order = first.Save.SavedAt.CompareTo(second.Save.SavedAt);
            }
            else
            {
                names![0] = first.Title;
                names[1] = second.Title;
                order = _compareNames.Execute(names).AsInt32();
            }

            if (order == 0)
                order = string.CompareOrdinal(first.Save.Id, second.Save.Id);

            return _ascending ? order : -order;
        }
    }

    private void Sort(bool byDate)
    {
        ListAction?.Invoke();
        _ascending = _sortByDate == byDate ? !_ascending : !byDate;
        _sortByDate = byDate;
        OrderRecords();
    }

    private void SelectRow(int slot)
    {
        _selected = _records[(int)_scroll.Value + slot];
        RefreshRows();
        RefreshDetails();
        ListAction?.Invoke();
    }

    private void RefreshRows()
    {
        _status.Visible = _records.Count == 0;
        _scroll.Visible = _records.Count > RowCount;
        var first = (int)_scroll.Value;

        for (var index = 0; index < RowCount; index++)
        {
            Row row = _rows[index];
            row.Button.Visible = first + index < _records.Count;

            if (!row.Button.Visible)
                continue;

            Entry entry = _records[first + index];
            row.Button.ButtonPressed = ReferenceEquals(entry, _selected);
            row.Title.Text = entry.Title;
            row.Date.Text = entry.Date;
            row.Button.AccessibilityName = entry.Title;
        }
    }

    private void RefreshDetails()
    {
        EnableDone(_selected is not null);
        _delete.Disabled = _selected is null;
        _delete.FocusMode = Done.FocusMode;
        _className.Text = _selected?.Title ?? TextFor("load.select", "Select a class");
        _saved.Text = _selected?.Date ?? "";
        _girls.Text = _selected?.Save.Girls.ToString() ?? "—";
        _boys.Text = _selected?.Save.Boys.ToString() ?? "—";
        long seconds = (_selected?.Save.PlaytimeMs ?? 0) / MillisecondsPerSecond;
        _playtime.Text = _selected is null ? "—" : $"{seconds / SecondsPerHour:00}:{seconds / SecondsPerMinute % SecondsPerMinute:00}:{seconds % SecondsPerMinute:00}";
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (input is InputEventMouseButton { Pressed: true } mouse && mouse.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown && ListBounds.HasPoint(mouse.Position - (Size - UiLayout.Frame) / 2))
        {
            _scroll.Value += mouse.ButtonIndex == MouseButton.WheelUp ? -1 : 1;
            GetViewport().SetInputAsHandled();

            return;
        }

        base._UnhandledInput(input);
    }

    private void LoadSelected()
    {
        if (_selected is null)
            return;

        if (ClassSaveStore.Read(_selected.Save.Id) is { } save)
        {
            LoadRequested?.Invoke(save);
        }
        else
        {
            ReloadCatalog();
            OperationFailed?.Invoke(TextFor("load.read_error", "This class save could not be read."));
        }
    }

    public void EraseSelected()
    {
        if (_selected is null)
            return;

        Error deleteError = GameSession.Instance.EraseSave(_selected.Save.Id);
        ReloadCatalog(true);

        if (deleteError != Error.Ok)
            OperationFailed?.Invoke(TextFor("load.delete_error", "This class save could not be deleted."));
    }

    public override void RestoreActionFocus(bool hideFocus = false)
    {
        _delete.GrabFocus(hideFocus);
    }

    private readonly record struct Row(Button Button, Label Title, Label Date);
    private sealed record Entry(ClassSaveSummary Save, string Title, string Date);
}