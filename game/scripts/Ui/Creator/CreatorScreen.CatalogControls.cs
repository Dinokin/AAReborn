using Godot;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Rendering.Shared;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const int CatalogNameSeparation = 6;
    private const int CatalogMaximumNameCharacters = 64;
    private const int CatalogInputHeight = 26;
    private const int CatalogRandomButtonWidth = 56;
    private const int CatalogGridColumns = 4;
    private const int HairPreviewColumns = 3;
    private const int HairPreviewCount = HairPreviewColumns * 2;
    private const int HairPreviewHeight = 68;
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

    private void CatalogIrisFields()
    {
        string left = Document.GetEyeTextureFile(ExternalTextureKind.LeftEye);
        string right = Document.GetEyeTextureFile(ExternalTextureKind.RightEye);
        var choices = Enumerable.Range(0, CharacterExternalTextures.StockIrisCount)
            .Select(slot => new CreatorCatalog.Choice(slot, $"Iris texture {slot + 1}")).ToList();
        var embedded = Document.EmbeddedIrisTextures().ToDictionary(asset => Path.GetFileName(asset.Path), StringComparer.OrdinalIgnoreCase);
        var files = CreatorCatalog.EyeTextures(highlight: false)
            .Concat(embedded.Keys)
            .Concat([left, right])
            .Where(file => !CharacterExternalTextures.MatchesStockIris(file, embedded.GetValueOrDefault(file)?.Bytes));
        AddTextureChoices(choices, files, embedded);
        AddIrisField("eyeTexture", "Left iris texture", ExternalTextureKind.LeftEye, left);
        AddIrisField(CreatorCatalog.RightIrisField, "Right iris texture", ExternalTextureKind.RightEye, right.Length > 0 ? right : left);

        void AddIrisField(string key, string label, ExternalTextureKind kind, string current)
        {
            int selected = current.Length == 0 ? (int)Document.Get("eyeTexture")
                : choices.FindIndex(choice => string.Equals(choice.FileName, current, StringComparison.OrdinalIgnoreCase));
            if (selected < 0)
                selected = CharacterExternalTextures.StockIrisIndex(current);

            void SelectIris(int choiceId)
            {
                string filename = choices[choiceId].FileName ?? CharacterExternalTextures.StockIrisFile(Document.Gender, choiceId);
                Change(document => document.SetIrisTexture(kind, filename));
            }

            CatalogChoices(label, key, choices, selected, SelectIris);
        }
    }

    private void CatalogField(string key, int nativeChoiceCount)
    {
        string label = CreatorDocument.FieldsByKey[key].Label;
        var choices = Enumerable.Range(0, nativeChoiceCount)
            .Select(slot => new CreatorCatalog.Choice(slot, $"{label} {slot + 1}")).ToList();
        int selected = (int)Document.Get(key);
        bool highlight = key == "eyeHighlight";
        if (highlight)
        {
            string current = Document.GetEyeTextureFile(ExternalTextureKind.Highlight);
            AddTextureChoices(choices, CreatorCatalog.EyeTextures(highlight: true).Append(current));
            if (current.Length > 0)
                selected = choices.FindIndex(choice => string.Equals(choice.FileName, current, StringComparison.OrdinalIgnoreCase));
        }

        void SelectChoice(int choiceId)
        {
            var choice = choices[choiceId];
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

    private static void AddTextureChoices(List<CreatorCatalog.Choice> choices, IEnumerable<string> files, IReadOnlyDictionary<string, CharacterEmbeddedAsset>? embedded = null)
    {
        foreach (string file in files.Where(file => file.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
        {
            choices.Add(new CreatorCatalog.Choice(choices.Count, file)
            {
                FileName = file,
                EmbeddedTexture = embedded?.GetValueOrDefault(file)
            });
        }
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
            if (_thumbnailButtons.Contains(miniature))
                _catalogThumbnails.RemoveAll(thumbnail => thumbnail.Button == miniature);

            miniature.Icon = null;
            miniature.Text = "";
            if (choice.Name is not null && CatalogHasThumbnail(catalogField, choice))
            {
                miniature.Text = "…";
                RegisterCatalogThumbnail(new(miniature, catalogField, choice, Document.Gender, _propertyScroll) { PatternSlot = patternSlot });
            }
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

    private void BuildHairCatalog(string key, List<CreatorCatalog.Choice> choices, int selected)
    {
        var heading = new HBoxContainer();
        _properties.AddChild(heading);
        var caption = Text(heading, "Hairstyle");
        caption.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var browse = new Button { Name = key + "Selection", Text = "Browse all  ›", ToggleMode = true, Flat = true };
        heading.AddChild(browse);
        var grid = new GridContainer { Columns = HairPreviewColumns };
        _properties.AddChild(grid);
        int first = -1;
        ShowSelection();
        browse.Pressed += Browse;

        void Browse()
        {
            OpenCatalog(browse, "Hairstyle", key, choices, selected, Select, 0);
        }

        void Select(int choiceId)
        {
            if (selected == choiceId)
                return;

            selected = choiceId;
            Change(document => document.Set(key, (uint)choiceId));
            ShowSelection();
        }

        void ShowSelection()
        {
            int index = choices.FindIndex(choice => choice.Id == selected);
            string name = index >= 0 ? choices[index].Name : $"Unavailable ({selected})";
            browse.AccessibilityName = $"Browse hairstyles: {name}";
            browse.TooltipText = name;
            caption.Text = index >= 0 ? "Hairstyle" : name;
            int start = Math.Max(0, index) / HairPreviewCount * HairPreviewCount;
            if (first == start)
            {
                for (int tile = 0; tile < grid.GetChildCount(); tile++)
                    grid.GetChild<Button>(tile).AddThemeStyleboxOverride("normal", ThumbnailStyle(first + tile == index));

                return;
            }

            foreach (Node child in grid.GetChildren())
            {
                grid.RemoveChild(child);
                child.QueueFree();
            }
            first = start;
            int end = Math.Min(first + HairPreviewCount, choices.Count);
            for (int slot = first; slot < end; slot++)
            {
                var choice = choices[slot];
                var tile = CreateCatalogTile(choice, selected, choice.HasHairModel);
                tile.CustomMinimumSize = new(CatalogTileWidth, HairPreviewHeight);
                tile.IconAlignment = HorizontalAlignment.Center;
                tile.ClipText = true;
                grid.AddChild(tile);
                if (choice.HasHairModel)
                    RegisterCatalogThumbnail(new(tile, key, choice, Document.Gender, _propertyScroll));
                tile.Pressed += () => Select(choice.Id);
            }
        }
    }

    private static bool CatalogHasThumbnail(string catalogField, CreatorCatalog.Choice choice)
    {
        if (CreatorCatalog.IsPattern(catalogField))
        {
            return choice.Id != 0;
        }
        if (CreatorCatalog.HairPart(catalogField).HasValue)
            return choice.HasHairModel;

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
                option => !hair || _hairSearch.Length == 0 || option.Id.ToString("00").Contains(_hairSearch, StringComparison.Ordinal));
            Button? selectedButton = null;
            foreach (var choice in filtered)
            {
                bool hasThumbnail = CatalogHasThumbnail(catalogField, choice);
                var button = CreateCatalogTile(choice, selected, hasThumbnail);
                grid.AddChild(button);
                if (hasThumbnail && choice.Name is not null)
                    RegisterCatalogThumbnail(new(button, catalogField, choice, Document.Gender, scroll) { PatternSlot = patternSlot });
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

    private Button CreateCatalogTile(CreatorCatalog.Choice choice, int selected, bool hasThumbnail)
    {
        var button = new Button
        {
            Name = $"CatalogChoice{choice.Id}",
            Text = hasThumbnail && choice.Name is not null ? "…" : choice.Name,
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
        string caption = hasThumbnail ? choice.Id.ToString("00") : "";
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
