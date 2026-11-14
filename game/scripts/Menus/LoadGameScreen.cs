using Godot;
using GodotArray = Godot.Collections.Array;

public partial class LoadGameScreen : ClassMenuScreen
{
    private const int SaveRowHeight = 32;
    private const int SaveListLeft = 408;
    private const int SaveListWidth = 440;
    private const int SaveNameFontSize = 18;
    private const int SaveDateFontSize = 16;
    private const int SaveDetailX = 912;
    private const int SaveDetailWidth = 116;
    private const int SaveDetailHeight = 26;
    private const int SaveDetailFontSize = 18;
    private const int SaveDateLabelLength = 16;
    private const int DateSortArrowX = 800;
    private const int NameSortArrowX = 622;
    private static readonly Color SaveTextColor = new("#17233b");
    private static readonly int[] SaveDetailRows = [166, 214, 262];
    private static readonly Rect2 SaveSortNameBounds = new(
        408,
        168,
        256,
        24);
    private static readonly Rect2 SaveSortDateBounds = new(
        664,
        168,
        184,
        24);
    private static readonly Rect2 SaveScrollUpBounds = new(
        848,
        168,
        24,
        24);
    private static readonly Rect2 SaveScrollDownBounds = new(
        848,
        488,
        24,
        24);
    private static readonly Rect2 SaveScrollTrackBounds = new(
        848,
        TrackTop,
        24,
        TrackHeight);
    private static readonly Rect2 SaveRowNameBounds = new(
        28,
        0,
        226,
        32);
    private static readonly Rect2 SaveRowDateBounds = new(
        259,
        0,
        178,
        32);
    private static readonly Rect2 SaveListWheelBounds = new(
        408,
        168,
        464,
        344);
    private const int RowCount = 10;
    private const int PlaytimeMillisecondsPerSecond = 1000;
    private const int SecondsPerMinute = 60;
    private const int SecondsPerHour = 3600;
    private const float TrackTop = 192;
    private const float TrackHeight = 296;

    private readonly List<(TextureButton Button, TextureRect Selection, Label Name, Label Date)> _rows = [];
    private readonly List<Label> _details = [];
    private readonly Expression _compareNames = new();
    private List<ClassSave> _records = [];
    private string _selected = "";
    private int _firstRow;
    private bool _sortByDate = true;
    private bool _ascending;
    private Texture2D? _sortUp;
    private Texture2D? _sortDown;
    private bool _draggingScroll;
    private double _scrollGrab;
    private TextureButton _done = null!;
    private TextureButton _delete = null!;
    private TextureRect _dateSort = null!;
    private TextureRect _scrollThumb = null!;

    public event Action<ClassSave>? LoadRequested;
    public event Action? DeleteRequested;
    public event Action<string>? OperationFailed;
    public event Action? ListAction;

    public override void _Ready()
    {
        base._Ready();
        if (MissingAssets)
        {
            return;
        }

        _done = GetNode<TextureButton>("Done");
        _delete = GetNode<TextureButton>("Delete");
        _dateSort = GetNode<TextureRect>("DateSort");
        _scrollThumb = GetNode<TextureRect>("ScrollThumb");
        _sortUp = Texture("sp_01_02_08.tga");
        _sortDown = _dateSort.Texture;
        string[] parameters = ["a", "b"];
        _compareNames.Parse("a.naturalnocasecmp_to(b)", parameters);

        Hotspot("SortName", "Sort by name", SaveSortNameBounds).Pressed += () => Sort(false);
        Hotspot("SortDate", "Sort by date", SaveSortDateBounds).Pressed += () => Sort(true);
        Hotspot("ScrollUp", "Scroll up", SaveScrollUpBounds).Pressed += () => Scroll(-1);
        Hotspot("ScrollDown", "Scroll down", SaveScrollDownBounds).Pressed += () => Scroll(1);
        var track = Hotspot("ScrollTrack", "Save list scroll track", SaveScrollTrackBounds);
        track.FocusMode = FocusModeEnum.None;
        track.GuiInput += TrackInput;

        var rowArt = Texture("sp_01_02_06.bmp");
        var selectionArt = Texture("sp_01_02_07.tga");
        for (var index = 0; index < RowCount; index++)
        {
            var rowIndex = index;
            string computedName = $"SaveRow{index}";
            float computedY4 = TrackTop + index * SaveRowHeight;
            global::Godot.Rect2 computedBounds = new(
                SaveListLeft,
                computedY4,
                SaveListWidth,
                SaveRowHeight);
            var row = Hotspot(computedName, "", computedBounds);
            row.TextureNormal = rowArt;
            row.Pressed += () => ActivateRow(rowIndex);
            var selection = new TextureRect
            {
                Name = "Selection",
                Texture = selectionArt,
                MouseFilter = MouseFilterEnum.Ignore
            };
            var name = MakeLabel("Name", SaveRowNameBounds, SaveNameFontSize);
            var date = MakeLabel("Date", SaveRowDateBounds, SaveDateFontSize);
            row.AddChild(selection);
            row.AddChild(name);
            row.AddChild(date);
            _rows.Add((row, selection, name, date));
        }

        foreach (var y in SaveDetailRows)
        {
            var bounds = new Rect2(
                SaveDetailX,
                y,
                SaveDetailWidth,
                SaveDetailHeight);
            var detail = MakeLabel("Detail", bounds, SaveDetailFontSize);
            AddChild(detail);
            _details.Add(detail);
        }

        _done.Pressed += LoadSelected;
        _delete.Pressed += RequestDelete;
        ReloadCatalog();
    }

    private TextureButton Hotspot(string name, string label, Rect2 bounds)
    {
        var button = new TextureButton
        {
            Name = name,
            AccessibilityName = label,
            Position = bounds.Position,
            Size = bounds.Size,
            IgnoreTextureSize = true
        };
        AddChild(button);

        return button;
    }

    private static Label MakeLabel(string name, Rect2 bounds, int fontSize)
    {
        var label = new Label
        {
            Name = name,
            Position = bounds.Position,
            Size = bounds.Size,
            VerticalAlignment = VerticalAlignment.Center,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            MouseFilter = MouseFilterEnum.Ignore
        };
        label.AddThemeColorOverride("font_color", SaveTextColor);
        label.AddThemeFontSizeOverride("font_size", fontSize);

        return label;
    }

    private void ReloadCatalog()
    {
        var catalog = ClassSaves.Instance.Catalog();
        _records = catalog.Records.ToList();
        OrderRecords();
        if (SelectedIndex() < 0)
        {
            _selected = "";
        }

        _firstRow = Math.Clamp(_firstRow, 0, MaxOffset);
        KeepSelectionVisible();
        GetNode<Label>("Unreadable").Visible = catalog.Unreadable > 0;
        Refresh();
    }

    private void OrderRecords()
    {
        _records.Sort(
            (a, b) =>
        {
            int order;
            if (_sortByDate)
            {
                order = a.SavedAt.CompareTo(b.SavedAt);
            }
            else
            {
                var compareNames = _compareNames;
                var names = new GodotArray();
                string leftName = ClassSaves.ClassNameText(a.Data);
                names.Add(leftName);
                string rightName = ClassSaves.ClassNameText(b.Data);
                names.Add(rightName);
                order = compareNames.Execute(names).AsInt32();
            }
            if (order == 0)
            {
                order = string.CompareOrdinal(a.Id, b.Id);
            }

            return _ascending ? order : -order;
        });
    }

    private void Sort(bool byDate)
    {
        ListAction?.Invoke();
        _ascending = _sortByDate == byDate ? !_ascending : !byDate;
        _sortByDate = byDate;
        OrderRecords();
        KeepSelectionVisible();
        Refresh();
    }

    private int SelectedIndex()
    {
        return _records.FindIndex(
            record => record.Id == _selected);
    }

    private void KeepSelectionVisible()
    {
        var index = SelectedIndex();
        if (index >= 0)
        {
            int earliestRow = index - RowCount + 1;
            int minimumRow = Math.Max(earliestRow, 0);
            _firstRow = Math.Clamp(_firstRow, minimumRow, index);
        }
    }

    private void ActivateRow(int row)
    {
        if (_firstRow + row < _records.Count)
        {
            _selected = _records[_firstRow + row].Id;
            Refresh();
        }
        ListAction?.Invoke();
    }

    private void Refresh()
    {
        var timeZoneOffset = Time.GetTimeZoneFromSystem()["bias"].AsInt64() * SecondsPerMinute;
        for (var index = 0; index < RowCount; index++)
        {
            var row = _rows[index];
            var recordIndex = _firstRow + index;
            row.Button.Visible = recordIndex < _records.Count;
            if (!row.Button.Visible)
            {
                continue;
            }

            var record = _records[recordIndex];
            row.Name.Text = ClassSaves.ClassNameText(record.Data);
            var date = row.Date;
            long savedAt = record.SavedAt + timeZoneOffset;
            date.Text = Time.GetDatetimeStringFromUnixTime(savedAt, true).Left(SaveDateLabelLength);
            row.Button.AccessibilityName = row.Name.Text;
            row.Selection.Visible = record.Id == _selected;
        }

        var selectedIndex = SelectedIndex();
        _done.Disabled = selectedIndex < 0;
        _delete.Disabled = selectedIndex < 0;
        RefreshButtonArt(_done);
        RefreshButtonArt(_delete);
        _dateSort.Position = _dateSort.Position with
        {
            X = _sortByDate ? DateSortArrowX : NameSortArrowX
        };
        _dateSort.Texture = _ascending ? _sortUp : _sortDown;
        RefreshDetails(selectedIndex);

        float rowFraction = (float)RowCount / Math.Max(1, _records.Count);
        var height = TrackHeight * Math.Min(1f, rowFraction);
        _scrollThumb.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
        _scrollThumb.Size = _scrollThumb.Size with
        {
            Y = height
        };
        _scrollThumb.Position = _scrollThumb.Position with
        {
            Y = TrackTop + (TrackHeight - height) * _firstRow / Math.Max(1, MaxOffset)
        };
    }

    protected override void RefreshButtonArt(TextureButton button)
    {
        base.RefreshButtonArt(button);
        if (_records.Count == 0 && (button.Name == "Done" || button.Name == "Delete"))
        {
            button.GetNode<CanvasItem>("DisabledShade").Hide();
        }
    }

    private void RefreshDetails(int index)
    {
        foreach (var detail in _details)
        {
            detail.Text = "";
        }

        if (index < 0)
        {
            return;
        }

        var record = _records[index];
        var girls = record.Data.Roster.Values.Count(
            member => member.Gender == 1);
        var boys = record.Data.Roster.Count - girls;
        var seconds = record.PlaytimeMs / PlaytimeMillisecondsPerSecond;
        var girlDetail = _details[0];
        FormattableString girlText = $"{girls:00}";
        girlDetail.Text = FormattableString.Invariant(girlText);
        var boyDetail = _details[1];
        FormattableString boyText = $"{boys:00}";
        boyDetail.Text = FormattableString.Invariant(boyText);
        var timeDetail = _details[2];
        FormattableString timeText = $"{seconds / SecondsPerHour:00}:{seconds / SecondsPerMinute % SecondsPerMinute:00}:{seconds % SecondsPerMinute:00}";
        timeDetail.Text = FormattableString.Invariant(timeText);
    }

    private int MaxOffset
    {
        get
        {
            int computedVal2 = _records.Count - RowCount;

            return Math.Max(0, computedVal2);
        }
    }

    private void Scroll(int change)
    {
        int requestedRow = _firstRow + change;
        _firstRow = Math.Clamp(requestedRow, 0, MaxOffset);
        Refresh();
    }

    private void TrackInput(InputEvent input)
    {
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } button)
        {
            _draggingScroll = button.Pressed && MaxOffset > 0;
            double grabOffset = button.Position.Y - ((double)_scrollThumb.Position.Y - TrackTop);
            _scrollGrab = Math.Clamp(grabOffset, 0, _scrollThumb.Size.Y);
        }
        if (!_draggingScroll || input is not InputEventMouse mouse)
        {
            return;
        }

        var travel = TrackHeight - (double)_scrollThumb.Size.Y;
        if (travel > 0)
        {
            double normalizedOffset = (mouse.Position.Y - _scrollGrab) / travel;
            var offset = Math.Clamp(normalizedOffset, 0, 1) * MaxOffset;
            _firstRow = (int)Math.Round(offset, MidpointRounding.AwayFromZero);
            Refresh();
        }
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (input is InputEventMouseButton { Pressed: true } mouse &&
            mouse.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown &&
            SaveListWheelBounds.HasPoint(mouse.Position))
        {
            int computedChange = mouse.ButtonIndex == MouseButton.WheelUp ? -1 : 1;
            Scroll(computedChange);
            GetViewport().SetInputAsHandled();

            return;
        }
        base._UnhandledInput(input);
    }

    private void LoadSelected()
    {
        if (_selected.Length == 0)
        {
            return;
        }

        if (ClassSaves.Instance.ReadSave(_selected) is { } record)
        {
            LoadRequested?.Invoke(record);
        }
        else
        {
            ReloadCatalog();
            OperationFailed?.Invoke("This class save could not be read.");
        }
    }

    private void RequestDelete()
    {
        if (_selected.Length > 0)
        {
            DeleteRequested?.Invoke();
        }
    }

    public void EraseSelected()
    {
        var result = ClassSaves.Instance.EraseSave(_selected);
        ReloadCatalog();
        var index = SelectedIndex();
        if (index < 0)
        {
            GetNode<TextureButton>("Cancel").GrabFocus();
        }
        else
        {
            _rows[index - _firstRow].Button.GrabFocus();
        }

        if (result != Error.Ok)
        {
            OperationFailed?.Invoke("This class save could not be deleted.");
        }
    }

    public override void RestoreActionFocus()
    {
        GetNode<TextureButton>("Delete").GrabFocus();
    }
}
