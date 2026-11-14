using Godot;

public partial class CreatorScreen
{
    private void EditName(
        string label,
        string value,
        Action<CreatorDocument, string> changed,
        Func<string> random)
    {
        Text(_properties, label);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        _properties.AddChild(row);
        var edit = new LineEdit
        {
            Text = value,
            MaxLength = 64,
            CustomMinimumSize = new(0, 34),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        row.AddChild(edit);
        edit.TextChanged += text =>
        {
            _history.Change(
                d => changed(d, text));
            RefreshHistory();
        };
        var button = new Button
        {
            Text = "Random",
            CustomMinimumSize = new(68, 34),
            AccessibilityName = "Random " + label.ToLowerInvariant()
        };
        row.AddChild(button);
        button.Pressed += () =>
        {
            try
            {
                string name = random();
                Change(
                    d => changed(d, name));
                edit.Text = name;
            }
            catch (Exception error) when (error is IOException or InvalidDataException) { ShowError(error.Message); }
        };
    }

    private void CatalogField(string key, int count)
    {
        var field = CreatorDocument.Fields.First(
            f => f.Key == key);
        CatalogChoices(
            field.Label,
            key,
            Enumerable.Range(0, count)
                .Select(
                    id => (id, $"{field.Label} {id + 1}"))
                .ToList(),
            (int)Document.Get(key),
            id => Change(
                d => d.Set(key, (uint)id)));
    }

    private void CatalogChoices(
        string label,
        string field,
        List<(int Id, string Name)> options,
        int selected,
        Action<int> changed)
    {
        Text(_properties, label);
        var scroll = new ScrollContainer
        {
            Name = field + "Catalog",
            CustomMinimumSize = new(0, field == "face" ? 240 : field == "outfit" ? 306 : 204),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto
        };
        _properties.AddChild(scroll);
        var grid = new GridContainer
        {
            Columns = 3,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        grid.AddThemeConstantOverride("h_separation", 6);
        grid.AddThemeConstantOverride("v_separation", 6);
        scroll.AddChild(grid);
        var buttons = new List<(Button Button, int Id)>();
        foreach (var (id, name) in options)
        {
            var button = new Button
            {
                Name = field + id,
                Text = "…",
                ExpandIcon = true,
                CustomMinimumSize = new(90, 96),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                AccessibilityName = name
            };
            button.AddThemeStyleboxOverride("normal", ThumbnailStyle(id == selected));
            grid.AddChild(button);
            var caption = Text(button, id.ToString("00"), 10);
            caption.MouseFilter = MouseFilterEnum.Ignore;
            caption.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomRight);
            caption.OffsetLeft = -28;
            caption.OffsetTop = -18;
            caption.OffsetRight = -4;
            caption.OffsetBottom = -2;
            caption.HorizontalAlignment = HorizontalAlignment.Right;
            buttons.Add((button, id));
            RegisterCatalogThumbnail(
                button,
                field,
                id,
                Document.Gender,
                scroll,
                _useCase);
            button.Pressed += () =>
            {
                PreserveCatalogSelection(
                    () => changed(id));
                foreach (var item in buttons)
                {
                    if (IsInstanceValid(item.Button))
                    {
                        item.Button.AddThemeStyleboxOverride("normal", ThumbnailStyle(item.Id == id));
                    }
                }
            };
        }
        var current = Text(
            _properties,
            options.FirstOrDefault(
                x => x.Id == selected).Name ?? $"Unavailable ({selected})",
            12);
        current.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        current.Modulate = Muted;
        foreach (var item in buttons)
        {
            item.Button.Pressed += () =>
            {
                if (IsInstanceValid(current))
                {
                    current.Text = options.First(
                        x => x.Id == item.Id).Name;
                }
            };
        }

        scroll.GetVScrollBar().ValueChanged += _ => ScheduleCatalogThumbnails();
        _thumbnailDelay = .15;
    }
}
