using AAReborn.AssetLoading;
using AAReborn.Gameplay;
using AAReborn.Storage.Saves;
using Godot;
using GodotArray = Godot.Collections.Array;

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
    private const int RowCount = 10;
    private const int PlaytimeMillisecondsPerSecond = 1000;
    private const int SecondsPerMinute = 60;
    private const int SecondsPerHour = 3600;
    private const float TrackTop = 192;
    private const float TrackHeight = 296;
    private static readonly Color SaveTextColor = new("#17233b");
    private static readonly int[] SaveDetailRows = [166, 214, 262];

    private static readonly Rect2 SaveSortNameBounds = new(408, 168, 256, 24);

    private static readonly Rect2 SaveSortDateBounds = new(664, 168, 184, 24);

    private static readonly Rect2 SaveScrollUpBounds = new(848, 168, 24, 24);

    private static readonly Rect2 SaveScrollDownBounds = new(848, 488, 24, 24);

    private static readonly Rect2 SaveScrollTrackBounds = new(848, TrackTop, 24, TrackHeight);

    private static readonly Rect2 SaveRowNameBounds = new(28, 0, 226, 32);

    private static readonly Rect2 SaveRowDateBounds = new(259, 0, 178, 32);

    private static readonly Rect2 SaveListWheelBounds = new(408, 168, 464, 344);

    private readonly Expression _compareNames = new();
    private readonly List<Label> _details = [];

    private readonly List<(TextureButton Button, TextureRect Selection, Label Name, Label Date)> _rows = [];
    private bool _ascending;
    private TextureRect _dateSort = null!;
    private TextureButton _delete = null!;
    private TextureButton _done = null!;
    private bool _draggingScroll;
    private int _firstRow;
    private List<ClassSaveSummary> _saveRecords = [];
    private double _scrollGrab;
    private TextureRect _scrollThumb = null!;
    private string _selected = "";
    private bool _sortByDate = true;
    private Texture2D? _sortDown;
    private Texture2D? _sortUp;

    private int MaxOffset
    {
        get
        {
            int remainingRows = _saveRecords.Count - RowCount;

            return Math.Max(0, remainingRows);
        }
    }

    public event Action<ClassSave>? LoadRequested;
    public event Action? DeleteRequested;
    public event Action<string>? OperationFailed;
    public event Action? ListAction;

    public override void _Ready()
    {
        base._Ready();

        if (MissingAssets)
            return;

        _done = GetNode<TextureButton>("Done");
        _delete = GetNode<TextureButton>("Delete");
        _dateSort = GetNode<TextureRect>("DateSort");
        _scrollThumb = GetNode<TextureRect>("ScrollThumb");
        _sortUp = Assets.Instance.Texture("sp_01_02_08.tga");
        _sortDown = _dateSort.Texture;
        string[] parameters = ["a", "b"];
        _compareNames.Parse("a.naturalnocasecmp_to(b)", parameters);

        Hotspot("SortName", "Sort by name", SaveSortNameBounds).Pressed += () => Sort(false);
        Hotspot("SortDate", "Sort by date", SaveSortDateBounds).Pressed += () => Sort(true);
        Hotspot("ScrollUp", "Scroll up", SaveScrollUpBounds).Pressed += () => Scroll(-1);
        Hotspot("ScrollDown", "Scroll down", SaveScrollDownBounds).Pressed += () => Scroll(1);
        TextureButton track = Hotspot("ScrollTrack", "Save list scroll track", SaveScrollTrackBounds);
        track.FocusMode = FocusModeEnum.None;
        track.GuiInput += TrackInput;

        Texture2D? rowArt = Assets.Instance.Texture("sp_01_02_06.bmp");
        Texture2D? selectionArt = Assets.Instance.Texture("sp_01_02_07.tga");

        for (var rowPosition = 0; rowPosition < RowCount; rowPosition++)
        {
            int rowIndex = rowPosition;
            var rowNodeName = $"SaveRow{rowPosition}";
            float rowY = TrackTop + rowPosition * SaveRowHeight;
            Rect2 rowBounds = new(SaveListLeft, rowY, SaveListWidth, SaveRowHeight);
            TextureButton rowButton = Hotspot(rowNodeName, "", rowBounds);
            rowButton.TextureNormal = rowArt;
            rowButton.Pressed += () => ActivateRow(rowIndex);
            var selection = new TextureRect { Name = "Selection", Texture = selectionArt, MouseFilter = MouseFilterEnum.Ignore };
            Label name = MakeLabel("Name", SaveRowNameBounds, SaveNameFontSize);
            Label date = MakeLabel("Date", SaveRowDateBounds, SaveDateFontSize);
            rowButton.AddChild(selection);
            rowButton.AddChild(name);
            rowButton.AddChild(date);
            _rows.Add((rowButton, selection, name, date));
        }

        foreach (int detailY in SaveDetailRows)
        {
            var bounds = new Rect2(SaveDetailX, detailY, SaveDetailWidth, SaveDetailHeight);
            Label detail = MakeLabel("Detail", bounds, SaveDetailFontSize);
            AddChild(detail);
            _details.Add(detail);
        }

        _done.Pressed += LoadSelected;
        _delete.Pressed += RequestDelete;
        ReloadCatalog();
    }

    private TextureButton Hotspot(string name, string label, Rect2 bounds)
    {
        var button = new TextureButton { Name = name, AccessibilityName = label, Position = bounds.Position, Size = bounds.Size, IgnoreTextureSize = true };
        AddChild(button);

        return button;
    }

    private static Label MakeLabel(string name, Rect2 bounds, int fontSize)
    {
        var label = new Label { Name = name, Position = bounds.Position, Size = bounds.Size, VerticalAlignment = VerticalAlignment.Center, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, MouseFilter = MouseFilterEnum.Ignore };
        label.AddThemeColorOverride("font_color", SaveTextColor);
        label.AddThemeFontSizeOverride("font_size", fontSize);

        return label;
    }

    private async void ReloadCatalog(bool restoreFocus = false)
    {
        _saveRecords.Clear();
        Refresh();
        List<ClassSaveSummary> records = await Task.Run(ClassSaveStore.Catalog);

        if (!IsInstanceValid(this) || !IsInsideTree())
            return;

        _saveRecords = records;
        OrderRecords();

        if (SelectedIndex() < 0)
            _selected = "";

        _firstRow = Math.Clamp(_firstRow, 0, MaxOffset);
        KeepSelectionVisible();
        Refresh();

        if (!restoreFocus)
            return;

        int selectedRecordIndex = SelectedIndex();

        if (selectedRecordIndex < 0)
            GetNode<TextureButton>("Cancel").GrabFocus();
        else
            _rows[selectedRecordIndex - _firstRow].Button.GrabFocus();
    }

    private void OrderRecords()
    {
        using GodotArray? names = _sortByDate ? null : new GodotArray { "", "" };

        _saveRecords.Sort((a, b) =>
        {
            int order;

            if (_sortByDate)
            {
                order = a.SavedAt.CompareTo(b.SavedAt);
            }
            else
            {
                names![0] = ClassNameText(a);
                names[1] = ClassNameText(b);
                order = _compareNames.Execute(names).AsInt32();
            }

            if (order == 0)
                order = string.CompareOrdinal(a.Id, b.Id);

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
        return _saveRecords.FindIndex(saveRecord => saveRecord.Id == _selected);
    }

    private void KeepSelectionVisible()
    {
        int selectedRecordIndex = SelectedIndex();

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
        long timeZoneOffset = Time.GetTimeZoneFromSystem()["bias"].AsInt64() * SecondsPerMinute;

        for (var rowIndex = 0; rowIndex < RowCount; rowIndex++)
        {
            (TextureButton Button, TextureRect Selection, Label Name, Label Date) rowControls = _rows[rowIndex];
            int recordIndex = _firstRow + rowIndex;
            rowControls.Button.Visible = recordIndex < _saveRecords.Count;

            if (!rowControls.Button.Visible)
                continue;

            ClassSaveSummary saveRecord = _saveRecords[recordIndex];
            rowControls.Name.Text = ClassNameText(saveRecord);
            Label date = rowControls.Date;
            long savedAt = saveRecord.SavedAt + timeZoneOffset;
            date.Text = Time.GetDatetimeStringFromUnixTime(savedAt, true).Left(SaveDateLabelLength);
            rowControls.Button.AccessibilityName = rowControls.Name.Text;
            rowControls.Selection.Visible = saveRecord.Id == _selected;
        }

        int selectedIndex = SelectedIndex();
        _done.Disabled = selectedIndex < 0;
        _delete.Disabled = selectedIndex < 0;
        RefreshButtonArt(_done);
        RefreshButtonArt(_delete);
        _dateSort.Position = _dateSort.Position with { X = _sortByDate ? DateSortArrowX : NameSortArrowX };
        _dateSort.Texture = _ascending ? _sortUp : _sortDown;
        RefreshDetails(selectedIndex);

        float rowFraction = (float)RowCount / Math.Max(1, _saveRecords.Count);
        float height = TrackHeight * Math.Min(1f, rowFraction);
        _scrollThumb.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
        _scrollThumb.Size = _scrollThumb.Size with { Y = height };
        _scrollThumb.Position = _scrollThumb.Position with { Y = TrackTop + (TrackHeight - height) * _firstRow / Math.Max(1, MaxOffset) };
    }

    protected override void RefreshButtonArt(TextureButton button)
    {
        base.RefreshButtonArt(button);

        if (_saveRecords.Count == 0 && (button.Name == "Done" || button.Name == "Delete"))
            button.GetNode<CanvasItem>("DisabledShade").Hide();
    }

    private void RefreshDetails(int recordIndex)
    {
        foreach (Label detail in _details)
            detail.Text = "";

        if (recordIndex < 0)
            return;

        ClassSaveSummary saveRecord = _saveRecords[recordIndex];
        long seconds = saveRecord.PlaytimeMs / PlaytimeMillisecondsPerSecond;
        Label girlDetail = _details[0];
        FormattableString girlText = $"{saveRecord.Girls:00}";
        girlDetail.Text = FormattableString.Invariant(girlText);
        Label boyDetail = _details[1];
        FormattableString boyText = $"{saveRecord.Boys:00}";
        boyDetail.Text = FormattableString.Invariant(boyText);
        Label timeDetail = _details[2];
        FormattableString timeText = $"{seconds / SecondsPerHour:00}:{seconds / SecondsPerMinute % SecondsPerMinute:00}:{seconds % SecondsPerMinute:00}";
        timeDetail.Text = FormattableString.Invariant(timeText);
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
            return;

        double travel = TrackHeight - (double)_scrollThumb.Size.Y;

        if (travel > 0)
        {
            double normalizedOffset = (mouse.Position.Y - _scrollGrab) / travel;
            double rowOffset = Math.Clamp(normalizedOffset, 0, 1) * MaxOffset;
            _firstRow = (int)Math.Round(rowOffset, MidpointRounding.AwayFromZero);
            Refresh();
        }
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (input is InputEventMouseButton { Pressed: true } mouse && mouse.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown && SaveListWheelBounds.HasPoint(mouse.Position))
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
            return;

        if (ClassSaveStore.Read(_selected) is { } saveRecord)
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
            DeleteRequested?.Invoke();
    }

    public void EraseSelected()
    {
        Error deleteError = GameSession.Instance.EraseSave(_selected);
        ReloadCatalog(true);

        if (deleteError != Error.Ok)
            OperationFailed?.Invoke("This class save could not be deleted.");
    }

    public override void RestoreActionFocus(bool hideFocus = false)
    {
        GetNode<TextureButton>("Delete").GrabFocus(hideFocus);
    }

    private static string ClassNameText(ClassSaveSummary classDetails) => FormattableString.Invariant($"{classDetails.University} Year {classDetails.Year} Class {classDetails.ClassNumber}");
}