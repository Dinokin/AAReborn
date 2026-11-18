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
    private const int CatalogSelectionHeight = 36;
    private const int CatalogSelectionPadding = 4;
    private const int CatalogMiniatureWidth = 36;
    private static readonly Vector2 CatalogPopoverSize = new(296, 320);
    private static readonly Vector2 HairPopoverSize = new(296, 350);

    private void EditName(
        string label,
        string initialName,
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
            Text = initialName,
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

    private void CatalogField(string key, int nativeChoiceCount)
    {
        bool eyeTexture = key is "eyeTexture" or "eyeHighlight";
        var field = CreatorDocument.Fields.First(
            f => f.Key == key);
        string fieldLabel = field.Label;
        string catalogField = key;
        global::System.Collections.Generic.List<global::CreatorCatalog.Choice> catalogChoices = Enumerable.Range(0, nativeChoiceCount)
                .Select(
                    nativeChoiceId =>
                    {
                        int choiceId = nativeChoiceId;
                        string choiceLabel = $"{field.Label} {nativeChoiceId + 1}";

                        return new CreatorCatalog.Choice(choiceId, choiceLabel);
                    })
                .ToList();
        int selectedChoiceId = (int)Document.Get(key);
        bool highlight = key == "eyeHighlight";
        if (eyeTexture)
        {
            string currentTextureFile = Document.GetEyeTextureFile(highlight);
            var files = CreatorCatalog.EyeTextures(highlight);
            if (currentTextureFile.Length > 0 && !files.Contains(currentTextureFile, StringComparer.OrdinalIgnoreCase))
            {
                files.Add(currentTextureFile);
            }

            foreach (string file in files)
            {
                int fileChoiceId = catalogChoices.Count;
                var choice = new CreatorCatalog.Choice(fileChoiceId, file)
                {
                    FileName = file
                };
                catalogChoices.Add(choice);
                if (file.Equals(currentTextureFile, StringComparison.OrdinalIgnoreCase))
                {
                    selectedChoiceId = fileChoiceId;
                }
            }
        }

        CatalogChoices(
            fieldLabel,
            catalogField,
            catalogChoices,
            selectedChoiceId,
            choiceId => Change(
                d =>
                {
                    var choice = catalogChoices.First(
                        option => option.Id == choiceId);
                    if (choice.FileName is { } filename)
                    {
                        d.SetEyeTextureFile(highlight, filename);
                    }
                    else
                    {
                        uint nativeChoiceValue = (uint)choiceId;
                        d.Set(key, nativeChoiceValue);
                        if (eyeTexture)
                        {
                            d.SetEyeTextureFile(highlight, "");
                        }
                    }
                }));
    }

    private void CatalogChoices(
        string label,
        string catalogField,
        List<CreatorCatalog.Choice> options,
        int selected,
        Action<int> changed,
        int patternSlot = 0)
    {
        var trigger = new Button
        {
            Name = catalogField + "Selection",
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
        var selectionLabel = Text(labels, "", CatalogSelectionFontSize);
        selectionLabel.Modulate = Muted;
        selectionLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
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
        int selectedChoiceId = selected;

        void RefreshSelection()
        {
            var choice = options.FirstOrDefault(
                option => option.Id == selectedChoiceId);
            string name = choice.Name ?? $"Unavailable ({selectedChoiceId})";
            selectionLabel.Text = name;
            trigger.AccessibilityName = $"{label}: {name}";
            trigger.TooltipText = name;
            UpdateCatalogMiniature(
                miniature,
                catalogField,
                choice,
                _propertyScroll,
                patternSlot);
        }

        void Select(int choiceId)
        {
            selectedChoiceId = choiceId;
            changed(choiceId);
            if (IsInstanceValid(trigger) && trigger.IsInsideTree() && !trigger.IsQueuedForDeletion())
            {
                RefreshSelection();
            }
        }

        RefreshSelection();
        trigger.Pressed += () => OpenCatalog(
            trigger,
            label,
            catalogField,
            options,
            selectedChoiceId,
            Select,
            patternSlot);
    }

    private void UpdateCatalogMiniature(
        Button button,
        string catalogField,
        CreatorCatalog.Choice choice,
        ScrollContainer scroll,
        int patternSlot)
    {
        _catalogThumbnails.RemoveAll(
            thumbnail => thumbnail.Button == button);
        button.Icon = null;
        button.Text = "";
        if (choice.Name is null || !CatalogHasThumbnail(catalogField, choice))
        {
            return;
        }

        button.Text = "…";
        RegisterCatalogThumbnail(
            button,
            catalogField,
            choice.Id,
            Document.Gender,
            scroll,
            _useCase,
            choice.FileName,
            patternSlot);
    }

    private static bool CatalogHasThumbnail(string catalogField, CreatorCatalog.Choice choice)
    {
        if (CreatorThumbnailCache.IsPattern(catalogField))
        {
            return choice.Id != 0;
        }
        if (catalogField.StartsWith("hair", StringComparison.Ordinal))
        {
            int hairKind = int.Parse(catalogField[HairFieldPrefixLength..]);
            var hair = CreatorCatalog.Hairs(hairKind).FirstOrDefault(
                hair => hair.Id == choice.Id);

            return hair is not null && hair.Model.Length > 0;
        }

        return true;
    }

    private void OpenCatalog(
        Button trigger,
        string label,
        string catalogField,
        List<CreatorCatalog.Choice> options,
        int selected,
        Action<int> changed,
        int patternSlot)
    {
        bool hair = catalogField.StartsWith("hair", StringComparison.Ordinal);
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
        var selectionLabel = Text(content, "", CatalogSelectionFontSize);
        selectionLabel.Modulate = Muted;
        selectionLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;

        void Populate(bool focusSelection)
        {
            _thumbnailGeneration++;
            _thumbnailWorker?.ReplaceRequests([]);
            _catalogThumbnails.RemoveAll(
                thumbnail => scroll.IsAncestorOf(thumbnail.Button));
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
                var button = CreateCatalogTile(catalogField, choice, selected);
                grid.AddChild(button);
                UpdateCatalogMiniature(
                    button,
                    catalogField,
                    choice,
                    scroll,
                    patternSlot);
                if (!CatalogHasThumbnail(catalogField, choice))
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

                    selectionLabel.Text = choice.Name;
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
            selectionLabel.Text = selectedChoice.Name ?? $"Unavailable ({selected})";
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
            void Search(string searchText)
            {
                _hairSearch = searchText.Trim();
                scroll.ScrollVertical = 0;
                Populate(false);
                search.GrabFocus();
            }

            search.TextSubmitted += Search;
            search.TextChanged += searchText =>
            {
                if (searchText.Length == 0)
                {
                    Search(searchText);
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

    private Button CreateCatalogTile(string catalogField, CreatorCatalog.Choice choice, int selected)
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
        string caption = choice.Id.ToString("00");
        if (!CatalogHasThumbnail(catalogField, choice))
        {
            caption = "";
        }
        var text = Text(button, caption, CatalogCaptionFontSize);
        text.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomRight);
        text.OffsetLeft = CatalogCaptionLeft;
        text.OffsetTop = CatalogCaptionTop;
        text.OffsetRight = CatalogCaptionRight;
        text.OffsetBottom = CatalogCaptionBottom;
        text.HorizontalAlignment = HorizontalAlignment.Right;
        text.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;

        return button;
    }
}
