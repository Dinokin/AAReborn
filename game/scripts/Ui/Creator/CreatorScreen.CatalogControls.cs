using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Cards;
using Godot;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const int CatalogNameSeparation = 6;
    private const int CatalogInputHeight = 26;
    private const int CatalogRandomButtonWidth = 56;
    private const int CatalogGridColumns = 4;
    private const int LargePreviewColumns = 3;
    private const int LargeTileHeight = 86;
    private const int LargeSelectionHeight = 48;
    private const int LargeMiniatureSize = LargeSelectionHeight - CatalogSelectionPadding * 2;
    private const int CatalogGridSeparation = 4;
    private const int CatalogTileWidth = 58;
    private const int CatalogTileHeight = 62;
    private const int LargeCaptionOutlineSize = 3;
    private const int CatalogCaptionLeft = -28;
    private const int CatalogCaptionTop = -18;
    private const int CatalogCaptionRight = -4;
    private const int CatalogCaptionBottom = -2;
    private const int CatalogSelectionHeight = 36;
    private const int CatalogSelectionPadding = 4;
    private const int CatalogMiniatureWidth = 36;
    private static readonly Vector2 CatalogPopoverSize = new(296, 320);
    private static readonly Vector2 SearchablePopoverSize = new(296, 350);

    private void EditName(string label, string initialName, Action<CreatorDocument, string> changed, Func<string>? random = null)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", CatalogNameSeparation);
        _properties.AddChild(row);
        Label caption = Text(row, label);
        caption.CustomMinimumSize = new Vector2(InlineFieldLabelWidth, 0);
        caption.SizeFlagsVertical = SizeFlags.ShrinkCenter;

        var edit = new LineEdit
        {
            Text = initialName,
            AccessibilityName = label,
            MaxLength = RosterCard.MaximumWrittenNameBytes,
            CustomMinimumSize = new Vector2(0, CatalogInputHeight),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        row.AddChild(edit);

        edit.TextChanged += text =>
        {
            _history.Change(d => changed(d, text));
            RefreshHistory();
        };

        if (random is null)
            return;

        var button = new Button
        {
            Text = "Random",
            CustomMinimumSize = new Vector2(CatalogRandomButtonWidth, CatalogInputHeight),
            AccessibilityName = "Random " + label.ToLowerInvariant()
        };

        row.AddChild(button);

        button.Pressed += () =>
        {
            try
            {
                string name = random();
                Change(d => changed(d, name));
                edit.Text = name;
            }
            catch (Exception error) when (error is IOException or InvalidDataException)
            {
                ShowError(error.Message);
            }
        };
    }

    private void HairHighlightField()
    {
        string selected = Document.HairHighlight;
        List<CreatorCatalog.Choice> choices = Document.HairHighlightChoices(selected);
        int selectedId = selected.Length == 0 ? 0 : choices.Find(choice => selected.Equals(choice.FileName, StringComparison.OrdinalIgnoreCase)).Id;
        CatalogChoices("Hair highlight", CreatorCatalog.HairHighlightField, choices, selectedId, Select);

        void Select(int id)
        {
            string name = choices[id].FileName ?? "";
            Change(document => document.SetHairHighlight(name));
        }
    }

    private void CatalogIrisFields()
    {
        string left = Document.GetEyeTextureFile(ExternalTextureKind.LeftEye);
        string right = Document.GetEyeTextureFile(ExternalTextureKind.RightEye);
        List<CreatorCatalog.Choice> choices = CreatorCatalog.PackedFaceChoices("eyeTexture", Document.Gender);
        var embedded = Document.EmbeddedIrisTextures().ToDictionary(asset => Path.GetFileName(asset.Path), StringComparer.OrdinalIgnoreCase);
        IEnumerable<string> files = CreatorCatalog.EyeTextures(false).Concat(embedded.Keys).Concat([left, right]).Where(static file => file.Length != 0).Distinct(StringComparer.Ordinal).Where(file => !CharacterExternalTextures.MatchesStockIris(Document.Gender, file, embedded.GetValueOrDefault(file)?.Bytes));
        AddTextureChoices(choices, files, embedded);
        AddIrisField("eyeTexture", "Left iris texture", ExternalTextureKind.LeftEye, left);
        AddIrisField(CreatorCatalog.RightIrisField, "Right iris texture", ExternalTextureKind.RightEye, right.Length > 0 ? right : left);

        void AddIrisField(string key, string label, ExternalTextureKind kind, string current)
        {
            int selected = current.Length == 0 ? (int)Document.Get("eyeTexture") : CharacterExternalTextures.StockIrisIndex(current);

            if (current.Length != 0 && choices.Find(choice => string.Equals(choice.FileName, current, StringComparison.OrdinalIgnoreCase)) is { FileName: not null } external)
                selected = external.Id;

            void SelectIris(int choiceId)
            {
                string filename = choices.Find(choice => choice.Id == choiceId).FileName ?? CharacterExternalTextures.StockIrisFile(Document.Gender, choiceId);
                Change(document => document.SetIrisTexture(kind, filename));
            }

            CatalogChoices(label, key, choices, selected, SelectIris);
        }
    }

    private void CatalogField(string key, int nativeChoiceCount)
    {
        string label = CreatorDocument.FieldsByKey[key].Label;
        var choices = Enumerable.Range(0, nativeChoiceCount).Select(slot => new CreatorCatalog.Choice(slot, $"{label} {slot + 1}")).ToList();
        var selected = (int)Document.Get(key);
        bool highlight = key == "eyeHighlight";

        if (highlight)
        {
            string current = Document.GetEyeTextureFile(ExternalTextureKind.Highlight);
            AddTextureChoices(choices, CreatorCatalog.EyeTextures(true).Append(current));

            if (current.Length > 0)
                selected = choices.FindIndex(choice => string.Equals(choice.FileName, current, StringComparison.OrdinalIgnoreCase));
        }

        void SelectChoice(int choiceId)
        {
            CreatorCatalog.Choice choice = choices[choiceId];

            void ApplyChoice(CreatorDocument document)
            {
                if (choice.FileName is null)
                    document.Set(key, (uint)choiceId);

                if (highlight)
                    document.SetEyeTextureFile(ExternalTextureKind.Highlight, choice.FileName ?? "");
            }

            Change(ApplyChoice);
        }

        CatalogChoices(label, key, choices, selected, SelectChoice);
    }

    private void FacePartField(string field)
    {
        List<CreatorCatalog.Choice> choices = field is "glasses" or "lipColor" ? CreatorCatalog.PackedFaceChoices(field, Document.Gender) : Document.FacePartChoices(field);
        CatalogChoices(CreatorDocument.FieldsByKey[field].Label, field, choices, (int)Document.Get(field), Select);

        void Select(int slot)
        {
            Change(document => document.Set(field, (uint)slot));
        }
    }

    private static void AddTextureChoices(List<CreatorCatalog.Choice> choices, IEnumerable<string> files, IReadOnlyDictionary<string, CharacterEmbeddedAsset>? embedded = null)
    {
        int id = choices.Count == 0 ? 0 : choices[^1].Id + 1;

        foreach (string file in files.Where(file => file.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
        {
            choices.Add(new CreatorCatalog.Choice(id++, file)
            {
                FileName = file,
                EmbeddedTexture = embedded?.GetValueOrDefault(file)
            });
        }
    }

    private void CatalogChoices(string label, string catalogField, List<CreatorCatalog.Choice> options, int selected, Action<int> changed, int patternSlot = 0)
    {
        bool searchable = HasNumberSearch(catalogField) || catalogField == CreatorCatalog.HairHighlightField;
        bool largePreview = searchable || catalogField == "eyeHighlight";

        var trigger = new Button
        {
            Name = catalogField + "Selection",
            MouseFilter = MouseFilterEnum.Pass,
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
        Text(labels, label);
        Label selectionLabel = Text(labels, "");
        selectionLabel.Modulate = Muted;
        selectionLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;

        var miniature = new Button
        {
            CustomMinimumSize = new Vector2(largePreview ? LargeMiniatureSize : CatalogMiniatureWidth, 0),
            ExpandIcon = true,
            Flat = true,
            FocusMode = FocusModeEnum.None,
            MouseFilter = MouseFilterEnum.Ignore
        };

        if (largePreview)
            miniature.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());

        miniature.AddThemeConstantOverride("icon_max_width", largePreview ? LargeMiniatureSize : CatalogMiniatureWidth);
        row.AddChild(miniature);
        Label arrow = Text(row, "›");
        arrow.VerticalAlignment = VerticalAlignment.Center;
        int selectedChoiceId = selected;

        void RefreshSelection()
        {
            CreatorCatalog.Choice choice = options.FirstOrDefault(option => option.Id == selectedChoiceId);
            string name = choice.Name ?? $"Unavailable ({selectedChoiceId})";
            selectionLabel.Text = name;
            trigger.AccessibilityName = $"{label}: {name}";

            if (!searchable)
                trigger.TooltipText = name;

            if (_thumbnailButtons.Contains(miniature))
                _catalogThumbnails.RemoveAll(thumbnail => thumbnail.Button == miniature);

            miniature.Icon = null;
            miniature.Text = "";

            if (choice.Name is not null && CatalogHasThumbnail(catalogField, choice))
            {
                miniature.Text = "…";

                RegisterCatalogThumbnail(new CatalogThumbnail(miniature, catalogField, choice, Document.Gender, _propertyScroll)
                {
                    PatternSlot = patternSlot
                });
            }
        }

        void Select(int choiceId)
        {
            selectedChoiceId = choiceId;
            changed(choiceId);

            if (IsInstanceValid(trigger) && trigger.IsInsideTree() && !trigger.IsQueuedForDeletion())
                RefreshSelection();
        }

        RefreshSelection();
        trigger.CustomMinimumSize = new Vector2(0, Mathf.Max(largePreview ? LargeSelectionHeight : CatalogSelectionHeight, labels.GetCombinedMinimumSize().Y + CatalogSelectionPadding * 2));
        trigger.Pressed += () => OpenCatalog(trigger, label, catalogField, options, selectedChoiceId, Select, patternSlot);
    }

    private static bool CatalogHasThumbnail(string catalogField, CreatorCatalog.Choice choice)
    {
        if (choice.IsEmpty)
            return false;

        if (CreatorCatalog.IsPattern(catalogField))
            return choice.Id != 0;

        if (CreatorCatalog.HairPart(catalogField).HasValue)
            return choice.HasHairModel;

        return true;
    }

    private static bool HasNumberSearch(string field) => CreatorCatalog.IsBodyTexture(field) || CreatorCatalog.HairPart(field).HasValue || field is "face" or "irisShape" or "eyeTexture" or CreatorCatalog.RightIrisField or "eyebrow" or "glasses" or "eyelid" or "upperLash" or "lowerLash" or "lipColor";

    private void OpenCatalog(Button trigger, string label, string catalogField, List<CreatorCatalog.Choice> options, int selected, Action<int> changed, int patternSlot)
    {
        bool searchable = HasNumberSearch(catalogField) || catalogField == CreatorCatalog.HairHighlightField;
        bool largePreview = searchable || catalogField is "eyeHighlight" or "outfit" or "skirtPattern" or "underwearPattern";
        Vector2 popupSize = searchable ? SearchablePopoverSize : CatalogPopoverSize;
        VBoxContainer content = OpenCreatorPopover(trigger, popupSize);
        content.AccessibilityName = label;
        Control? overlay = _creatorPopover;
        LineEdit? search = null;
        var query = "";

        if (searchable)
        {
            string prompt = catalogField switch
            {
                CreatorCatalog.HairHighlightField => "Search by name",
                "tanType" => "Search by name or number",
                _ => "Search by number"
            };

            search = new LineEdit
            {
                PlaceholderText = prompt,
                Text = query,
                ClearButtonEnabled = true,
                CustomMinimumSize = new Vector2(0, CatalogSearchHeight),
                AccessibilityName = prompt
            };

            content.AddChild(search);
        }

        var scroll = new ScrollContainer
        {
            ScrollDeadzone = EditorScrollDeadzone,
            Name = "OpenCatalogScroll",
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            FollowFocus = true
        };

        content.AddChild(scroll);

        var grid = new GridContainer
        {
            Columns = largePreview ? LargePreviewColumns : CatalogGridColumns,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        grid.AddThemeConstantOverride("h_separation", CatalogGridSeparation);
        grid.AddThemeConstantOverride("v_separation", CatalogGridSeparation);

        var rows = new MarginContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        scroll.AddChild(rows);
        rows.AddChild(grid);
        Label? selectionLabel = null;

        if (!searchable)
        {
            selectionLabel = Text(content, "");
            selectionLabel.Modulate = Muted;
            selectionLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        }

        Button? selectedButton = null;
        var tiles = new Dictionary<int, CatalogTile>();
        var matches = new List<int>(options.Count);
        string[] numbers = searchable && catalogField != CreatorCatalog.HairHighlightField ? new string[options.Count] : [];
        Label? empty = null;
        int columns = grid.Columns;
        int rowHeight = (largePreview ? LargeTileHeight : CatalogTileHeight) + CatalogGridSeparation;
        var layout = new CatalogGrid(grid, rowHeight);
        int pageRows = Mathf.CeilToInt(popupSize.Y / rowHeight) + 1;
        bool fullGrid = _popoverTriggerHadVisibleFocus || GetTree().IsAccessibilityEnabled();
        int previousRow = -1;
        var revision = 0;
        var revealing = false;

        void ShowRows(int row)
        {
            if (previousRow == row)
                return;

            previousRow = row;
            int rowCount = (matches.Count + columns - 1) / columns;
            int top = fullGrid ? 0 : Math.Clamp(row - pageRows, 0, Math.Max(0, rowCount - 3 * pageRows));
            int bottom = fullGrid ? rowCount : Math.Min(rowCount, top + 3 * pageRows);
            int first = top * columns;
            int end = Math.Min(matches.Count, bottom * columns);

            var removedThumbnails = false;

            // Keep overlapping rows and their focus, captions and thumbnail requests.
            foreach ((int index, CatalogTile tile) in tiles)
            {
                if (matches.BinarySearch(first, end - first, index, null) >= 0)
                    continue;

                if (tile.Button == selectedButton)
                    selectedButton = null;

                if (tile.Thumbnail is { } thumbnail)
                {
                    thumbnail.GridRow = -1;
                    removedThumbnails = true;
                }

                tiles.Remove(index);
                grid.RemoveChild(tile.Button);
                tile.Button.QueueFree();
            }

            if (removedThumbnails)
                _catalogThumbnails.RemoveAll(static thumbnail => thumbnail.GridRow < 0);

            layout.Rows = bottom - top;
            rows.AddThemeConstantOverride("margin_top", top * rowHeight);
            rows.AddThemeConstantOverride("margin_bottom", (rowCount - bottom) * rowHeight);

            for (int position = first; position < end; position++)
            {
                int index = matches[position];

                int child = position - first;

                if (!tiles.TryGetValue(index, out CatalogTile tile))
                    tile = AddTile(index, child);

                if (tile.Thumbnail is { } thumbnail)
                    thumbnail.GridRow = child / columns;
            }

            ScheduleCatalogThumbnails();
        }

        CatalogTile AddTile(int index, int child)
        {
            CreatorCatalog.Choice choice = options[index];
            bool hasThumbnail = CatalogHasThumbnail(catalogField, choice);
            Button button = CreateCatalogTile(choice, selected, hasThumbnail, largePreview);

            if (searchable)
                button.TooltipText = "";

            grid.AddChild(button);
            grid.MoveChild(button, child);
            CatalogThumbnail? thumbnail = null;

            if (hasThumbnail && choice.Name is not null)
            {
                thumbnail = new CatalogThumbnail(button, catalogField, choice, Document.Gender, scroll)
                {
                    Grid = layout,
                    PatternSlot = patternSlot,
                    PendingCaption = largePreview ? TileCaption.Large : TileCaption.Small
                };

                RegisterCatalogThumbnail(thumbnail);
            }

            if (choice.Id == selected)
                selectedButton = button;

            button.Pressed += Select;
            var tile = new CatalogTile(button, thumbnail);
            tiles.Add(index, tile);

            return tile;

            void Select()
            {
                selected = choice.Id;
                changed(choice.Id);

                if (_creatorPopover != overlay)
                    return;

                if (selectionLabel is not null)
                    selectionLabel.Text = choice.Name;

                if (selectedButton is not null)
                    selectedButton.ThemeTypeVariation = ThumbnailTheme;

                selectedButton = button;
                button.ThemeTypeVariation = SelectedThumbnailTheme;
            }
        }

        void Scroll(double offset)
        {
            if (!revealing && !fullGrid && overlay == _creatorPopover)
                ShowRows((int)offset / rowHeight);
        }

        scroll.GetVScrollBar().ValueChanged += Scroll;

        async void Populate(bool focusSelection)
        {
            int request = ++revision;
            revealing = true;
            _thumbnailGeneration++;
            _thumbnailWorker?.ReplaceRequests([]);

            bool Matches(CreatorCatalog.Choice option, int index)
            {
                if (query.Length == 0)
                    return true;

                if (catalogField == CreatorCatalog.HairHighlightField)
                    return option.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || option.FileName?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;

                return (numbers[index] ??= option.Id.ToString("00")).Contains(query, StringComparison.Ordinal) || (catalogField == "tanType" && option.Name.Contains(query, StringComparison.OrdinalIgnoreCase));
            }

            matches.Clear();
            var selection = 0;

            for (var index = 0; index < options.Count; index++)
            {
                CreatorCatalog.Choice choice = options[index];

                if (!Matches(choice, index))
                    continue;

                if (choice.Id == selected)
                    selection = matches.Count;

                matches.Add(index);
            }

            previousRow = -1;
            scroll.ScrollVertical = 0;
            ShowRows(selection / columns);

            if (matches.Count == 0)
                empty ??= Text(grid, "No matches");

            if (empty is not null)
                empty.Visible = matches.Count == 0;

            if (matches.Count == 0)
            {
                revealing = false;

                return;
            }

            for (var frame = 0; frame < PropertyScrollRestoreFrames; frame++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

                if (_creatorPopover != overlay || request != revision || !IsInstanceValid(scroll) || !scroll.IsInsideTree())
                    return;
            }

            Button reveal = tiles[matches[selection]].Button;
            scroll.EnsureControlVisible(reveal);

            if (focusSelection)
                reveal.GrabFocus();

            revealing = false;
            Scroll(scroll.ScrollVertical);
        }

        if (search is not null)
        {
            void Search(string searchText)
            {
                query = searchText.Trim();
                Populate(false);
                search.GrabFocus();
            }

            search.TextChanged += Search;
        }

        if (selectionLabel is not null)
            selectionLabel.Text = options.Find(option => option.Id == selected).Name ?? $"Unavailable ({selected})";

        Populate(_popoverTriggerHadVisibleFocus);
    }

    private static Button CreateCatalogTile(CreatorCatalog.Choice choice, int selected, bool hasThumbnail, bool largePreview)
    {
        var button = new Button
        {
            Name = $"CatalogChoice{choice.Id}",
            MouseFilter = MouseFilterEnum.Pass,
            ThemeTypeVariation = choice.Id == selected ? SelectedThumbnailTheme : ThumbnailTheme,
            Text = hasThumbnail ? "…" : choice.Name,
            ExpandIcon = true,
            CustomMinimumSize = new Vector2(CatalogTileWidth, largePreview ? LargeTileHeight : CatalogTileHeight),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AccessibilityName = choice.Name,
            TooltipText = choice.Name,
            MouseDefaultCursorShape = CursorShape.PointingHand
        };

        if (largePreview)
            button.IconAlignment = HorizontalAlignment.Center;

        return button;
    }

    private static void AddTileCaption(CatalogThumbnail thumbnail)
    {
        CreatorCatalog.Choice choice = thumbnail.Choice;
        string caption = choice.TanMasks is not null || thumbnail.CatalogField == CreatorCatalog.HairHighlightField ? choice.Name : choice.Id.ToString("00");
        bool named = caption == choice.Name;
        Label text = Text(thumbnail.Button, caption, ThumbnailCaptionFontSize);
        text.MouseFilter = MouseFilterEnum.Ignore;

        if (thumbnail.PendingCaption == TileCaption.Large)
        {
            text.AddThemeConstantOverride("outline_size", LargeCaptionOutlineSize);
            text.AddThemeColorOverride("font_outline_color", Surface);
        }

        text.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomRight);

        if (named)
            text.AnchorLeft = 0;

        text.OffsetLeft = named ? CatalogSelectionPadding : CatalogCaptionLeft;
        text.OffsetTop = CatalogCaptionTop;
        text.OffsetRight = CatalogCaptionRight;
        text.OffsetBottom = CatalogCaptionBottom;
        text.HorizontalAlignment = HorizontalAlignment.Right;
        text.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;

        thumbnail.PendingCaption = TileCaption.None;
    }

    private readonly record struct CatalogTile(Button Button, CatalogThumbnail? Thumbnail);

    private sealed record CatalogGrid(GridContainer Container, int RowHeight)
    {
        internal int Rows { get; set; }
    }

    private enum TileCaption
    {
        None,
        Small,
        Large
    }
}