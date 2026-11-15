using Godot;

public partial class CreatorScreen
{
    private const int CatalogNameSeparation = 6;
    private const int CatalogMaximumNameCharacters = 64;
    private const int CatalogInputHeight = 26;
    private const int CatalogRandomButtonWidth = 56;
    private const int CatalogGridColumns = 4;
    private const int CatalogGridSeparation = 4;
    private const int CatalogTileWidth = 58;
    private const int CatalogTileHeight = 62;
    private const int CatalogCaptionFontSize = 10;
    private const int CatalogSelectionFontSize = 11;
    private const int CatalogCaptionLeft = -28;
    private const int CatalogCaptionTop = -18;
    private const int CatalogCaptionRight = -4;
    private const int CatalogCaptionBottom = -2;
    private const int AppearanceCaptionLeft = -CatalogTileWidth + 4;
    private const int CatalogSelectionHeight = 36;
    private const int CatalogSelectionPadding = 4;
    private const int CatalogMiniatureWidth = 36;
    private static readonly Vector2 CatalogPopoverSize = new(296, 320);
    private static readonly Vector2 HairPopoverSize = new(296, 350);

    private void EditName(
        string label,
        string value,
        Action<CreatorDocument, string> changed,
        Func<string> random)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", CatalogNameSeparation);
        _properties.AddChild(row);
        var caption = Text(row, label, ChromeControlFontSize);
        caption.CustomMinimumSize = new(InlineFieldLabelWidth, 0);
        caption.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        var edit = new LineEdit
        {
            Text = value,
            AccessibilityName = label,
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
        var trigger = new Button
        {
            Name = field + "Selection",
            CustomMinimumSize = new(0, CatalogSelectionHeight),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ToggleMode = true,
            MouseDefaultCursorShape = CursorShape.PointingHand
        };
        _properties.AddChild(trigger);
        var row = new HBoxContainer
        {
            MouseFilter = MouseFilterEnum.Ignore
        };
        trigger.AddChild(row);
        row.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        row.OffsetLeft = CatalogSelectionPadding;
        row.OffsetTop = CatalogSelectionPadding;
        row.OffsetRight = -CatalogSelectionPadding;
        row.OffsetBottom = -CatalogSelectionPadding;
        row.AddThemeConstantOverride("separation", CatalogGridSeparation);
        var labels = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        labels.AddThemeConstantOverride("separation", 0);
        row.AddChild(labels);
        Text(labels, label, CatalogSelectionFontSize);
        var current = Text(labels, "", CatalogSelectionFontSize);
        current.Modulate = Muted;
        current.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        var miniature = new Button
        {
            CustomMinimumSize = new(CatalogMiniatureWidth, 0),
            ExpandIcon = true,
            Flat = true,
            FocusMode = FocusModeEnum.None,
            MouseFilter = MouseFilterEnum.Ignore
        };
        miniature.AddThemeConstantOverride("icon_max_width", CatalogMiniatureWidth);
        row.AddChild(miniature);
        var arrow = Text(row, "›", NavigationFontSize);
        arrow.VerticalAlignment = VerticalAlignment.Center;
        int currentId = selected;

        void RefreshSelection()
        {
            var choice = options.FirstOrDefault(
                option => option.Id == currentId);
            string name = choice.Name ?? $"Unavailable ({currentId})";
            current.Text = name;
            trigger.AccessibilityName = $"{label}: {name}";
            trigger.TooltipText = name;
            UpdateCatalogMiniature(
                miniature,
                field,
                choice,
                _propertyScroll,
                patternSlot);
        }

        void Select(int id)
        {
            currentId = id;
            changed(id);
            if (IsInstanceValid(trigger) && trigger.IsInsideTree() && !trigger.IsQueuedForDeletion())
            {
                RefreshSelection();
            }
        }

        RefreshSelection();
        trigger.Pressed += () => OpenCatalog(
            trigger,
            label,
            field,
            options,
            currentId,
            Select,
            patternSlot);
    }

    private void UpdateCatalogMiniature(
        Button button,
        string field,
        CreatorCatalog.Choice choice,
        ScrollContainer scroll,
        int patternSlot)
    {
        _catalogThumbnails.RemoveAll(
            item => item.Button == button);
        button.Icon = null;
        button.Text = "";
        if (choice.Name is null || !CatalogHasThumbnail(field, choice))
        {
            return;
        }

        button.Text = "…";
        RegisterCatalogThumbnail(
            button,
            field,
            choice.Id,
            Document.Gender,
            scroll,
            _useCase,
            choice.FileName,
            patternSlot);
    }

    private static bool CatalogHasThumbnail(string field, CreatorCatalog.Choice choice)
    {
        if (CreatorThumbnailCache.IsPattern(field) || CreatorCatalog.IsAppearanceField(field))
        {
            return choice.Id != 0;
        }
        if (field.StartsWith("hair", StringComparison.Ordinal))
        {
            int kind = int.Parse(field[HairFieldPrefixLength..]);
            var hair = CreatorCatalog.Hairs(kind).FirstOrDefault(
                item => item.Id == choice.Id);

            return hair is not null && hair.Model.Length > 0;
        }

        return true;
    }

    private void OpenCatalog(
        Button trigger,
        string label,
        string field,
        List<CreatorCatalog.Choice> options,
        int selected,
        Action<int> changed,
        int patternSlot)
    {
        bool hair = field.StartsWith("hair", StringComparison.Ordinal);
        var popupSize = hair ? HairPopoverSize : CatalogPopoverSize;
        var content = OpenCreatorPopover(trigger, popupSize);
        content.AccessibilityName = label;
        var overlay = _creatorPopover;
        LineEdit? search = null;
        if (hair)
        {
            search = new LineEdit
            {
                PlaceholderText = "Search hairstyle number",
                Text = _hairSearch,
                ClearButtonEnabled = true,
                CustomMinimumSize = new(0, HairSearchHeight),
                AccessibilityName = "Search hairstyle number"
            };
            content.AddChild(search);
        }

        var scroll = new ScrollContainer
        {
            Name = "OpenCatalogScroll",
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            FollowFocus = true
        };
        content.AddChild(scroll);
        var grid = new GridContainer
        {
            Columns = CatalogGridColumns,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        grid.AddThemeConstantOverride("h_separation", CatalogGridSeparation);
        grid.AddThemeConstantOverride("v_separation", CatalogGridSeparation);
        scroll.AddChild(grid);
        var current = Text(content, "", CatalogSelectionFontSize);
        current.Modulate = Muted;
        current.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;

        void Populate(bool focusSelection)
        {
            _thumbnailGeneration++;
            _thumbnailWorker?.ReplaceRequests([]);
            _catalogThumbnails.RemoveAll(
                item => scroll.IsAncestorOf(item.Button));
            foreach (var child in grid.GetChildren())
            {
                grid.RemoveChild(child);
                child.QueueFree();
            }

            var filtered = options.Where(
                option => !hair || option.Id.ToString("00").Contains(_hairSearch.Trim(), StringComparison.Ordinal));
            Button? selectedButton = null;
            foreach (var choice in filtered)
            {
                var button = CreateCatalogTile(field, choice, selected);
                grid.AddChild(button);
                UpdateCatalogMiniature(
                    button,
                    field,
                    choice,
                    scroll,
                    patternSlot);
                if (!CatalogHasThumbnail(field, choice))
                {
                    button.Text = choice.Name;
                }
                if (choice.Id == selected)
                {
                    selectedButton = button;
                }
                button.Pressed += () =>
                {
                    selected = choice.Id;
                    changed(choice.Id);
                    if (_creatorPopover != overlay)
                    {
                        return;
                    }

                    current.Text = choice.Name;
                    foreach (var tile in grid.GetChildren().OfType<Button>())
                    {
                        bool active = tile == button;
                        var tileStyle = ThumbnailStyle(active);
                        tile.AddThemeStyleboxOverride("normal", tileStyle);
                    }
                };
            }
            var selectedChoice = options.FirstOrDefault(
                option => option.Id == selected);
            current.Text = selectedChoice.Name ?? $"Unavailable ({selected})";
            if (grid.GetChildCount() == 0)
            {
                Text(grid, "No hairstyles", CatalogSelectionFontSize);
            }
            else
            {
                var focus = selectedButton ?? grid.GetChild<Button>(0);
                RevealCatalogSelection(scroll, focus, focusSelection);
            }
            ScheduleCatalogThumbnails();
        }

        if (search is not null)
        {
            void Search(string value)
            {
                _hairSearch = value.Trim();
                scroll.ScrollVertical = 0;
                Populate(false);
                search.GrabFocus();
            }

            search.TextSubmitted += Search;
            search.TextChanged += value =>
            {
                if (value.Length == 0)
                {
                    Search(value);
                }
            };
        }
        Populate(true);
    }

    private async void RevealCatalogSelection(ScrollContainer scroll, Button button, bool focusSelection)
    {
        var overlay = _creatorPopover;
        for (int frame = 0; frame < PropertyScrollRestoreFrames; frame++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (_creatorPopover != overlay || !IsInstanceValid(button) || !button.IsInsideTree())
            {
                return;
            }
        }
        scroll.EnsureControlVisible(button);
        if (focusSelection)
        {
            button.GrabFocus();
        }
    }

    private Button CreateCatalogTile(string field, CreatorCatalog.Choice choice, int selected)
    {
        var button = new Button
        {
            Name = $"CatalogChoice{choice.Id}",
            Text = "…",
            ExpandIcon = true,
            CustomMinimumSize = new(CatalogTileWidth, CatalogTileHeight),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AccessibilityName = choice.Name,
            TooltipText = choice.Name,
            MouseDefaultCursorShape = CursorShape.PointingHand
        };
        bool active = choice.Id == selected;
        var style = ThumbnailStyle(active);
        button.AddThemeStyleboxOverride("normal", style);
        bool appearance = CreatorCatalog.IsAppearanceField(field);
        string caption = appearance ? choice.Name : choice.Id.ToString("00");
        if (!CatalogHasThumbnail(field, choice))
        {
            caption = "";
        }
        var text = Text(button, caption, CatalogCaptionFontSize);
        text.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomRight);
        text.OffsetLeft = appearance ? AppearanceCaptionLeft : CatalogCaptionLeft;
        text.OffsetTop = CatalogCaptionTop;
        text.OffsetRight = CatalogCaptionRight;
        text.OffsetBottom = CatalogCaptionBottom;
        text.HorizontalAlignment = appearance ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        text.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;

        return button;
    }
}
