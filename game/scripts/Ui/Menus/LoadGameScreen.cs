using Godot;
using GodotArray = Godot.Collections.Array;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Class;
using AAReborn.Storage.Saves;

namespace AAReborn.Ui.Menus;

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
    private List<ClassSave> _saveRecords = [];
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
        for (var rowPosition = 0; rowPosition < RowCount; rowPosition++)
        {
            var rowIndex = rowPosition;
            string rowNodeName = $"SaveRow{rowPosition}";
            float rowY = TrackTop + rowPosition * SaveRowHeight;
            global::Godot.Rect2 rowBounds = new(
                SaveListLeft,
                rowY,
                SaveListWidth,
                SaveRowHeight);
            var rowButton = Hotspot(rowNodeName, "", rowBounds);
            rowButton.TextureNormal = rowArt;
            rowButton.Pressed += () => ActivateRow(rowIndex);
            var selection = new TextureRect
            {
                Name = "Selection",
                Texture = selectionArt,
                MouseFilter = MouseFilterEnum.Ignore
            };
            var name = MakeLabel("Name", SaveRowNameBounds, SaveNameFontSize);
            var date = MakeLabel("Date", SaveRowDateBounds, SaveDateFontSize);
            rowButton.AddChild(selection);
            rowButton.AddChild(name);
            rowButton.AddChild(date);
            _rows.Add((rowButton, selection, name, date));
        }

        foreach (var detailY in SaveDetailRows)
        {
            var bounds = new Rect2(
                SaveDetailX,
                detailY,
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
        var catalog = GameSession.Instance.Catalog();
        _saveRecords = catalog.Records.ToList();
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
        _saveRecords.Sort(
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
                string leftName = ClassNameText(a.SavedClass);
                names.Add(leftName);
                string rightName = ClassNameText(b.SavedClass);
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
        return _saveRecords.FindIndex(
            saveRecord => saveRecord.Id == _selected);
    }

    private void KeepSelectionVisible()
    {
        var selectedRecordIndex = SelectedIndex();
        if (selectedRecordIndex >= 0)
        {
            int earliestRow = selectedRecordIndex - RowCount + 1;
            int minimumRow = Math.Max(earliestRow, 0);
            _firstRow = Math.Clamp(_firstRow, minimumRow, selectedRecordIndex);
        }
    }

    private void ActivateRow(int rowIndex)
    {
        if (_firstRow + rowIndex < _saveRecords.Count)
        {
            _selected = _saveRecords[_firstRow + rowIndex].Id;
            Refresh();
        }
        ListAction?.Invoke();
    }

    private void Refresh()
    {
        var timeZoneOffset = Time.GetTimeZoneFromSystem()["bias"].AsInt64() * SecondsPerMinute;
        for (var rowIndex = 0; rowIndex < RowCount; rowIndex++)
        {
            var rowControls = _rows[rowIndex];
            var recordIndex = _firstRow + rowIndex;
            rowControls.Button.Visible = recordIndex < _saveRecords.Count;
            if (!rowControls.Button.Visible)
            {
                continue;
            }

            var saveRecord = _saveRecords[recordIndex];
            rowControls.Name.Text = ClassNameText(saveRecord.SavedClass);
            var date = rowControls.Date;
            long savedAt = saveRecord.SavedAt + timeZoneOffset;
            date.Text = Time.GetDatetimeStringFromUnixTime(savedAt, true).Left(SaveDateLabelLength);
            rowControls.Button.AccessibilityName = rowControls.Name.Text;
            rowControls.Selection.Visible = saveRecord.Id == _selected;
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

        float rowFraction = (float)RowCount / Math.Max(1, _saveRecords.Count);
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
        if (_saveRecords.Count == 0 && (button.Name == "Done" || button.Name == "Delete"))
        {
            button.GetNode<CanvasItem>("DisabledShade").Hide();
        }
    }

    private void RefreshDetails(int recordIndex)
    {
        foreach (var detail in _details)
        {
            detail.Text = "";
        }

        if (recordIndex < 0)
        {
            return;
        }

        var saveRecord = _saveRecords[recordIndex];
        var girls = saveRecord.SavedClass.Roster.Values.Count(
            member => member.Gender == 1);
        var boys = saveRecord.SavedClass.Roster.Count - girls;
        var seconds = saveRecord.PlaytimeMs / PlaytimeMillisecondsPerSecond;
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
            int remainingRows = _saveRecords.Count - RowCount;

            return Math.Max(0, remainingRows);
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
            var rowOffset = Math.Clamp(normalizedOffset, 0, 1) * MaxOffset;
            _firstRow = (int)Math.Round(rowOffset, MidpointRounding.AwayFromZero);
            Refresh();
        }
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (input is InputEventMouseButton { Pressed: true } mouse &&
            mouse.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown &&
            SaveListWheelBounds.HasPoint(mouse.Position))
        {
            int scrollDelta = mouse.ButtonIndex == MouseButton.WheelUp ? -1 : 1;
            Scroll(scrollDelta);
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

        if (GameSession.Instance.ReadSave(_selected) is { } saveRecord)
        {
            LoadRequested?.Invoke(saveRecord);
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
        var deleteError = GameSession.Instance.EraseSave(_selected);
        ReloadCatalog();
        var selectedRecordIndex = SelectedIndex();
        if (selectedRecordIndex < 0)
        {
            GetNode<TextureButton>("Cancel").GrabFocus();
        }
        else
        {
            _rows[selectedRecordIndex - _firstRow].Button.GrabFocus();
        }

        if (deleteError != Error.Ok)
        {
            OperationFailed?.Invoke("This class save could not be deleted.");
        }
    }

    public override void RestoreActionFocus(bool hideFocus = false)
    {
        GetNode<TextureButton>("Delete").GrabFocus(hideFocus);
    }

    private static string ClassNameText(ClassData classDetails)
    {
        return FormattableString.Invariant($"{classDetails.University} Year {classDetails.Year} Class {classDetails.ClassNumber}");
    }
}
