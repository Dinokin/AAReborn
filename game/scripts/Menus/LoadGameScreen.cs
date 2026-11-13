using Godot;
using GodotArray = Godot.Collections.Array;

public partial class LoadGameScreen : ClassMenuScreen
{
    private const int RowCount = 10;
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
        _compareNames.Parse("a.naturalnocasecmp_to(b)", ["a", "b"]);

        Hotspot("SortName", "Sort by name", new(
            408,
            168,
            256,
            24)).Pressed += () => Sort(false);
        Hotspot("SortDate", "Sort by date", new(
            664,
            168,
            184,
            24)).Pressed += () => Sort(true);
        Hotspot("ScrollUp", "Scroll up", new(
            848,
            168,
            24,
            24)).Pressed += () => Scroll(-1);
        Hotspot("ScrollDown", "Scroll down", new(
            848,
            488,
            24,
            24)).Pressed += () => Scroll(1);
        var track = Hotspot("ScrollTrack", "Save list scroll track", new(
            848,
            TrackTop,
            24,
            TrackHeight));
        track.FocusMode = FocusModeEnum.None;
        track.GuiInput += TrackInput;

        var rowArt = Texture("sp_01_02_06.bmp");
        var selectionArt = Texture("sp_01_02_07.tga");
        for (var index = 0; index < RowCount; index++)
        {
            var rowIndex = index;
            var row = Hotspot($"SaveRow{index}", "", new(
                408,
                TrackTop + index * 32,
                440,
                32));
            row.TextureNormal = rowArt;
            row.Pressed += () => ActivateRow(rowIndex);
            var selection = new TextureRect
            {
                Name = "Selection",
                Texture = selectionArt,
                MouseFilter = MouseFilterEnum.Ignore
            };
            var name = MakeLabel("Name", new(
                28,
                0,
                226,
                32), 18);
            var date = MakeLabel("Date", new(
                259,
                0,
                178,
                32), 16);
            row.AddChild(selection);
            row.AddChild(name);
            row.AddChild(date);
            _rows.Add((row, selection, name, date));
        }

        foreach (var y in new[]
        {
            166,
            214,
            262
        })
        {
            var detail = MakeLabel("Detail", new(
                912,
                y,
                116,
                26), 18);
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
        label.AddThemeColorOverride("font_color", new Color("#17233b"));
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
            var order = _sortByDate
                ? a.SavedAt.CompareTo(b.SavedAt)
                : _compareNames.Execute(new GodotArray
                {
                    ClassSaves.ClassNameText(a.Data),
                    ClassSaves.ClassNameText(b.Data)
                }).AsInt32();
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
            _firstRow = Math.Clamp(_firstRow, Math.Max(index - RowCount + 1, 0), index);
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
        var timeZoneOffset = Time.GetTimeZoneFromSystem()["bias"].AsInt64() * 60;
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
            row.Date.Text = Time.GetDatetimeStringFromUnixTime(record.SavedAt + timeZoneOffset, true).Left(16);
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
            X = _sortByDate ? 800 : 622
        };
        _dateSort.Texture = _ascending ? _sortUp : _sortDown;
        RefreshDetails(selectedIndex);

        var height = TrackHeight * Math.Min(1f, (float)RowCount / Math.Max(1, _records.Count));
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
        var seconds = record.PlaytimeMs / 1000;
        _details[0].Text = FormattableString.Invariant($"{girls:00}");
        _details[1].Text = FormattableString.Invariant($"{boys:00}");
        _details[2].Text = FormattableString.Invariant($"{seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}");
    }

    private int MaxOffset
    {
        get
        {
            return Math.Max(0, _records.Count - RowCount);
        }
    }

    private void Scroll(int change)
    {
        _firstRow = Math.Clamp(_firstRow + change, 0, MaxOffset);
        Refresh();
    }

    private void TrackInput(InputEvent input)
    {
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } button)
        {
            _draggingScroll = button.Pressed && MaxOffset > 0;
            _scrollGrab = Math.Clamp(button.Position.Y - ((double)_scrollThumb.Position.Y - TrackTop), 0, _scrollThumb.Size.Y);
        }
        if (!_draggingScroll || input is not InputEventMouse mouse)
        {
            return;
        }

        var travel = TrackHeight - (double)_scrollThumb.Size.Y;
        if (travel > 0)
        {
            var offset = Math.Clamp((mouse.Position.Y - _scrollGrab) / travel, 0, 1) * MaxOffset;
            _firstRow = (int)Math.Round(offset, MidpointRounding.AwayFromZero);
            Refresh();
        }
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (input is InputEventMouseButton { Pressed: true } mouse &&
            mouse.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown &&
            new Rect2(
                408,
                168,
                464,
                344).HasPoint(mouse.Position))
        {
            Scroll(mouse.ButtonIndex == MouseButton.WheelUp ? -1 : 1);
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
