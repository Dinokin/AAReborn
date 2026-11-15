using Godot;

public partial class CreatorScreen
{
    private const int CatalogNameSeparation = 8;
    private const int CatalogMaximumNameCharacters = 64;
    private const int CatalogInputHeight = 34;
    private const int CatalogRandomButtonWidth = 68;
    private const int FaceCatalogHeight = 240;
    private const int OutfitCatalogHeight = 306;
    private const int DefaultCatalogHeight = 204;
    private const int CatalogGridColumns = 3;
    private const int CatalogGridSeparation = 6;
    private const int CatalogTileWidth = 90;
    private const int CatalogTileHeight = 96;
    private const int CatalogCaptionFontSize = 10;
    private const int CatalogSelectionFontSize = 12;
    private const int CatalogCaptionLeft = -28;
    private const int CatalogCaptionTop = -18;
    private const int CatalogCaptionRight = -4;
    private const int CatalogCaptionBottom = -2;
    private const int AppearanceCaptionLeft = -CatalogTileWidth + 4;

    private void EditName(
        string label,
        string value,
        Action<CreatorDocument, string> changed,
        Func<string> random)
    {
        Text(_properties, label);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", CatalogNameSeparation);
        _properties.AddChild(row);
        var edit = new LineEdit
        {
            Text = value,
            MaxLength = CatalogMaximumNameCharacters,
            CustomMinimumSize = new(0, CatalogInputHeight),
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
            CustomMinimumSize = new(CatalogRandomButtonWidth, CatalogInputHeight),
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
            catch (Exception error) when (error is IOException or InvalidDataException)
            {
                ShowError(error.Message);
            }
        };
    }

    private void CatalogField(string key, int count)
    {
        bool eyeTexture = key is "eyeTexture" or "eyeHighlight";
        var field = CreatorDocument.Fields.First(
            f => f.Key == key);
        string computedLabel = field.Label;
        string computedField = key;
        global::System.Collections.Generic.List<global::CreatorCatalog.Choice> computedOptions = Enumerable.Range(0, count)
                .Select(
                    id =>
                    {
                        int computedId5 = id;
                        string computedName22 = $"{field.Label} {id + 1}";

                        return new CreatorCatalog.Choice(computedId5, computedName22);
                    })
                .ToList();
        int computedSelected = (int)Document.Get(key);
        bool highlight = key == "eyeHighlight";
        if (eyeTexture)
        {
            string current = Document.GetEyeTextureFile(highlight);
            var files = CreatorCatalog.EyeTextures(highlight);
            if (current.Length > 0 && !files.Contains(current, StringComparer.OrdinalIgnoreCase))
            {
                files.Add(current);
            }

            foreach (string file in files)
            {
                int id = computedOptions.Count;
                var choice = new CreatorCatalog.Choice(id, file)
                {
                    FileName = file
                };
                computedOptions.Add(choice);
                if (file.Equals(current, StringComparison.OrdinalIgnoreCase))
                {
                    computedSelected = id;
                }
            }
        }

        CatalogChoices(
            computedLabel,
            computedField,
            computedOptions,
            computedSelected,
            id => Change(
                d =>
                {
                    var choice = computedOptions.First(
                        option => option.Id == id);
                    if (choice.FileName is { } filename)
                    {
                        d.SetEyeTextureFile(highlight, filename);
                    }
                    else
                    {
                        uint value = (uint)id;
                        d.Set(key, value);
                        if (eyeTexture)
                        {
                            d.SetEyeTextureFile(highlight, "");
                        }
                    }
                }));
    }

    private void CatalogChoices(
        string label,
        string field,
        List<CreatorCatalog.Choice> options,
        int selected,
        Action<int> changed,
        int patternSlot = 0)
    {
        Text(_properties, label);
        bool pattern = CreatorThumbnailCache.IsPattern(field);
        bool appearance = CreatorCatalog.IsAppearanceField(field);
        int catalogHeight = field switch
        {
            "face" => FaceCatalogHeight,
            "outfit" => OutfitCatalogHeight,
            _ => DefaultCatalogHeight,
        };
        var scroll = new ScrollContainer
        {
            Name = field + "Catalog",
            CustomMinimumSize = new(0, catalogHeight),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto
        };
        _properties.AddChild(scroll);
        var grid = new GridContainer
        {
            Columns = CatalogGridColumns,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        grid.AddThemeConstantOverride("h_separation", CatalogGridSeparation);
        grid.AddThemeConstantOverride("v_separation", CatalogGridSeparation);
        scroll.AddChild(grid);
        var buttons = new List<(Button Button, int Id)>();
        foreach (var option in options)
        {
            int id = option.Id;
            string name = option.Name;
            var button = new Button
            {
                Name = field + id,
                Text = appearance || pattern && id == 0 ? name : "…",
                ClipText = appearance,
                ExpandIcon = true,
                CustomMinimumSize = new(CatalogTileWidth, CatalogTileHeight),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                AccessibilityName = name,
                TooltipText = name
            };
            global::Godot.Button receiverButton = button;
            global::Godot.StringName computedName = "normal";
            bool computedSelected17 = id == selected;
            global::Godot.StyleBox computedStylebox = ThumbnailStyle(computedSelected17);
            receiverButton.AddThemeStyleboxOverride(computedName, computedStylebox);
            grid.AddChild(button);
            global::Godot.Node computedParent = button;
            string computedText = appearance ? id == 0 ? "" : name : id.ToString("00");
            var caption = Text(computedParent, computedText, CatalogCaptionFontSize);
            caption.MouseFilter = MouseFilterEnum.Ignore;
            caption.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomRight);
            caption.OffsetLeft = appearance ? AppearanceCaptionLeft : CatalogCaptionLeft;
            caption.OffsetTop = CatalogCaptionTop;
            caption.OffsetRight = CatalogCaptionRight;
            caption.OffsetBottom = CatalogCaptionBottom;
            caption.HorizontalAlignment = appearance ? HorizontalAlignment.Center : HorizontalAlignment.Right;
            caption.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            buttons.Add((button, id));
            if ((!pattern && !appearance) || id != 0)
            {
                RegisterCatalogThumbnail(
                    button,
                    field,
                    id,
                    Document.Gender,
                    scroll,
                    _useCase,
                    option.FileName,
                    patternSlot);
            }
            button.Pressed += () =>
            {
                PreserveCatalogSelection(
                    () => changed(id));
                foreach (var item in buttons)
                {
                    if (IsInstanceValid(item.Button))
                    {
                        global::Godot.Button receiverButton2 = item.Button;
                        global::Godot.StringName computedName2 = "normal";
                        bool computedSelected18 = item.Id == id;
                        global::Godot.StyleBox computedStylebox2 = ThumbnailStyle(computedSelected18);
                        receiverButton2.AddThemeStyleboxOverride(computedName2, computedStylebox2);
                    }
                }
            };
        }
        global::Godot.Node computedParent2 = _properties;
        string computedText2 = options.FirstOrDefault(
            x => x.Id == selected).Name ?? $"Unavailable ({selected})";
        var current = Text(
            computedParent2,
            computedText2,
            CatalogSelectionFontSize);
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
        _thumbnailDelay = ThumbnailLoadDelaySeconds;
    }
}
