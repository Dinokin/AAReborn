using AAReborn.Characters.Rendering;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Creator.Rendering;
using AAReborn.Storage.Cards;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private enum CardGender
    {
        All = -1,
        Male = 0,
        Female = 1
    }

    private enum CardSort
    {
        Personality,
        Name,
        Filename,
        LastModified
    }

    private sealed record CardSheet(VBoxContainer Content, HBoxContainer Actions, Label Error, Action Close)
    {
        internal void ShowError(string message)
        {
            Error.Text = message;
            Error.Show();
        }
    }

    private const float SaveProgressMaximum = 100;
    private const float ModalOverlayOpacity = .35f;
    private const int ModalOverlayZIndex = 100;
    private const int SavePanelHalfWidth = 210;
    private const int SavePanelHalfHeight = 62;
    private const int SaveContentSeparation = 12;
    private const int PhotoPromptTitleFontSize = 15;
    private const int PhotoPromptPadding = 16;
    private static readonly Vector2I PhotoPromptSize = new(320, 0);
    private const int SaveTitleFontSize = 18;
    private const int SaveStageFontSize = 12;
    private const int GalleryColumnWidth = 92;
    private const int CardDetailsWidth = 152;
    private static readonly Vector2I GalleryPortraitSize = new(70, 84);
    private static readonly Vector2I NewCharacterDialogSize = new(200, 48);
    private static readonly Vector2I LoadCharacterDialogSize = new(610, 412);
    private sealed record BrowserCard(CharacterCard Card, string Name, string Filename, string Personality);
    private static readonly Vector2 SaveProgressMinimumSize = new(380, 22);
    private CardSheet? _cardSheet;

    private void OpenNew()
    {
        var sheet = OpenCardSheet("New character", NewCharacterDialogSize, dismissText: null);
        var choices = new HBoxContainer();
        choices.AddThemeConstantOverride("separation", PropertiesSeparation);
        sheet.Content.AddChild(choices);
        BuildGenderChoices(choices, sheet.Close, sheet.ShowError);
    }

    private void BuildGenderChoices(HBoxContainer choices, Action close, Action<string> showError)
    {
        void Create(int gender)
        {
            try
            {
                CreatorDocument newDocument = CreatorDocument.New(gender);
                LoadDocument(newDocument, null);
                close();
            }
            catch (Exception e) when (e is IOException or InvalidDataException)
            {
                showError(e.Message);
            }
        }

        var male = new Button
        {
            Text = "Male",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            CustomMinimumSize = new(0, CreatorControlHeight)
        };
        var female = new Button
        {
            Text = "Female",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            CustomMinimumSize = new(0, CreatorControlHeight)
        };
        choices.AddChild(male);
        choices.AddChild(female);
        male.Pressed += () => Create(0);
        female.Pressed += () => Create(1);
    }

    private void OpenCards()
    {
        var sheet = OpenCardSheet("Load character", LoadCharacterDialogSize);
        sheet.Actions.Alignment = BoxContainer.AlignmentMode.Center;
        sheet.Content.SizeFlagsVertical = SizeFlags.ExpandFill;
        var load = DialogAction(sheet, "Load character");
        load.Disabled = true;
        try
        {
            BuildCardBrowser(sheet, load);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            sheet.ShowError(error.Message);
        }
    }

    private static Button DialogAction(CardSheet sheet, string label)
    {
        var button = new Button { Text = label, CustomMinimumSize = new(0, CreatorControlHeight) };
        button.AddThemeStyleboxOverride("normal", Box(Accent, Accent));
        button.AddThemeColorOverride("font_color", Surface);
        sheet.Actions.AddChild(button);
        return button;
    }

    private static void Confirm(CardSheet sheet, string message, string label, Action action)
    {
        Text(sheet.Content, message).AutowrapMode = TextServer.AutowrapMode.WordSmart;
        DialogAction(sheet, label).Pressed += Accept;

        void Accept()
        {
            sheet.Close();
            action();
        }
    }

    private static StyleBoxFlat DialogPanel()
    {
        var panel = Chrome();
        panel.SetContentMarginAll(InspectorPadding);
        return panel;
    }

    private CardSheet OpenCardSheet(string title, Vector2I minimumSize, string? dismissText = "Cancel", bool photoPrompt = false)
    {
        var previousFocus = GetViewport().GuiGetFocusOwner();
        var previousFocusBehavior = FocusBehaviorRecursive;
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;
        var popover = _creatorPopover;
        if (popover is not null)
            popover.FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;
        GetViewport().GuiReleaseFocus();

        var overlay = new ColorRect
        {
            Name = "CreatorCardSheet",
            Color = new Color(Colors.Black, ModalOverlayOpacity),
            MouseFilter = MouseFilterEnum.Stop,
            FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Enabled,
            ZIndex = ModalOverlayZIndex
        };
        AddChild(overlay);
        overlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        overlay.AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var panel = new PanelContainer();
        var chrome = DialogPanel();
        if (photoPrompt)
            chrome.SetContentMarginAll(PhotoPromptPadding);
        panel.AddThemeStyleboxOverride("panel", chrome);
        center.AddChild(panel);
        void FitPanel()
        {
            panel.CustomMinimumSize = ((Vector2)minimumSize).Min((Size - Vector2.One * FloatingInset * 2).Max(Vector2.Zero));
        }

        FitPanel();
        Resized += FitPanel;
        var stack = new VBoxContainer();
        int separation = photoPrompt ? InspectorPadding : PropertiesSeparation;
        stack.AddThemeConstantOverride("separation", separation);
        panel.AddChild(stack);
        var header = new HBoxContainer();
        stack.AddChild(header);
        Text(header, title, photoPrompt ? PhotoPromptTitleFontSize : SaveTitleFontSize).SizeFlagsHorizontal = SizeFlags.ExpandFill;

        var content = new VBoxContainer();
        stack.AddChild(content);
        var error = Text(stack, "");
        error.Name = "CreatorCardSheetError";
        error.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        error.Hide();
        var actions = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        actions.AddThemeConstantOverride("separation", separation);
        stack.AddChild(actions);

        Button dismiss;
        if (dismissText is null)
        {
            actions.Hide();
            dismiss = new Button { Text = "×", Flat = true, AccessibilityName = "Close", TooltipText = "Close", CustomMinimumSize = new(CreatorControlHeight, CreatorControlHeight) };
            header.AddChild(dismiss);
        }
        else
        {
            dismiss = new Button { Text = dismissText, CustomMinimumSize = new(0, CreatorControlHeight) };
            actions.AddChild(dismiss);
        }
        dismiss.Pressed += Close;
        dismiss.GrabFocus(hideFocus: true);
        _cardSheet = new(content, actions, error, Close);

        return _cardSheet;

        void Close()
        {
            Resized -= FitPanel;
            overlay.Hide();
            RemoveChild(overlay);
            overlay.QueueFree();
            FocusBehaviorRecursive = previousFocusBehavior;
            if (popover is not null && IsInstanceValid(popover) && popover == _creatorPopover)
                popover.FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Enabled;
            _cardSheet = null;
            if (previousFocus is not null && IsInstanceValid(previousFocus) && previousFocus.IsVisibleInTree())
                previousFocus.GrabFocus();
        }
    }

    private void BuildCardBrowser(CardSheet sheet, Button load)
    {
        var personalities = Assets.Instance.Personalities;
        var catalog = CharacterCards.Catalog();
        var cards = new List<BrowserCard>(catalog.Count);
        foreach (var card in catalog)
        {
            string name = $"{card.Member.Family} {card.Member.Given}".Trim();
            cards.Add(new(card, name, Path.GetFileName(card.Path), personalities.DisplayName(card.Member.Personality)));
        }

        var columns = new GridContainer { Columns = 2, SizeFlagsVertical = SizeFlags.ExpandFill };
        columns.AddThemeConstantOverride("h_separation", InspectorPadding);
        columns.AddThemeConstantOverride("v_separation", PanelHorizontalMargin);
        sheet.Content.AddChild(columns);
        var search = new LineEdit
        {
            PlaceholderText = "Search by name or filename",
            AccessibilityName = "Search character cards",
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new(0, ToolbarButtonSize)
        };
        columns.AddChild(search);
        var filters = new HBoxContainer { AccessibilityName = "Card gender", CustomMinimumSize = new(CardDetailsWidth, 0) };
        filters.AddThemeConstantOverride("separation", 0);
        columns.AddChild(filters);
        var gallery = new ItemList
        {
            AccessibilityName = "Character cards",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            IconMode = ItemList.IconModeEnum.Top,
            MaxColumns = 0,
            FixedColumnWidth = GalleryColumnWidth,
            FixedIconSize = GalleryPortraitSize,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };
        gallery.AddThemeStyleboxOverride("panel", Box(new Color("182021")));
        gallery.AddThemeStyleboxOverride("selected", NavigationStyle(true));
        gallery.AddThemeStyleboxOverride("selected_focus", NavigationStyle(true));
        gallery.AddThemeColorOverride("font_color", Ink);
        columns.AddChild(gallery);
        var empty = Text(gallery, "No matching cards");
        empty.HorizontalAlignment = HorizontalAlignment.Center;
        empty.VerticalAlignment = VerticalAlignment.Center;
        empty.MouseFilter = MouseFilterEnum.Ignore;
        empty.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var details = new VBoxContainer();
        columns.AddChild(details);
        var cover = new TextureRect
        {
            Name = "CoverPreview",
            SizeFlagsVertical = SizeFlags.ExpandFill,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered
        };
        details.AddChild(cover);
        var characterName = Text(details, "", SaveTitleFontSize);
        var personality = Text(details, "");
        details.AddChild(new HSeparator());
        var filename = Text(details, "");
        var modified = Text(details, "");
        foreach (var label in new[] { characterName, personality, filename, modified })
        {
            label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            label.MouseFilter = MouseFilterEnum.Pass;
        }
        filename.Modulate = Muted;
        modified.Modulate = Muted;

        var actions = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        sheet.Actions.AddChild(actions);
        sheet.Actions.MoveChild(actions, 0);
        Text(actions, "Sort by");
        var sort = new OptionButton { AccessibilityName = "Sort cards by" };
        foreach (var order in Enum.GetValues<CardSort>())
            sort.AddItem(order == CardSort.LastModified ? "Last modified" : order.ToString(), (int)order);
        sort.Select(sort.GetItemIndex((int)CardSort.Filename));
        actions.AddChild(sort);
        var direction = new Button { Text = "↑", TooltipText = "Ascending · reverse order", AccessibilityName = "Reverse sort order" };
        actions.AddChild(direction);
        var count = Text(actions, "");
        count.Modulate = Muted;
        var portraits = new Dictionary<string, ImageTexture?>(StringComparer.Ordinal);
        var results = new List<BrowserCard>(cards.Count);
        BrowserCard? selected = null;
        CardSort orderBy = CardSort.Filename;
        bool descending = false;
        var group = new ButtonGroup();
        var idleStyle = NavigationStyle(false);
        var selectedStyle = NavigationStyle(true);
        var selectedGender = CardGender.All;
        foreach (var gender in new[] { CardGender.All, CardGender.Male, CardGender.Female })
        {
            var filter = new Button
            {
                Text = gender.ToString(),
                ToggleMode = true,
                ButtonGroup = group,
                ButtonPressed = gender == selectedGender,
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };
            filter.AddThemeStyleboxOverride("normal", idleStyle);
            filter.AddThemeStyleboxOverride("hover", idleStyle);
            filter.AddThemeStyleboxOverride("pressed", selectedStyle);
            filter.AddThemeStyleboxOverride("hover_pressed", selectedStyle);
            filter.AddThemeColorOverride("font_hover_color", Accent);
            filter.AddThemeColorOverride("font_hover_pressed_color", Accent);
            filters.AddChild(filter);
            filter.Pressed += () => SelectGender(gender);
        }

        SortCards();
        search.TextChanged += _ => Populate();
        sort.ItemSelected += ChangeSort;
        direction.Pressed += ReverseOrder;
        gallery.ItemSelected += SelectCard;
        gallery.ItemActivated += ActivateCard;
        load.Pressed += LoadSelected;
        search.TextSubmitted += _ => LoadSelected();
        search.GrabFocus();

        void SelectGender(CardGender gender)
        {
            if (selectedGender == gender)
                return;

            selectedGender = gender;
            Populate();
        }

        void ChangeSort(long index)
        {
            orderBy = (CardSort)sort.GetItemId((int)index);
            descending = orderBy == CardSort.LastModified;
            SortCards();
        }

        void ReverseOrder()
        {
            descending = !descending;
            SortCards();
        }

        void SortCards()
        {
            direction.Text = descending ? "↓" : "↑";
            direction.TooltipText = descending ? "Descending · reverse order" : "Ascending · reverse order";
            cards.Sort(CompareCards);
            Populate();
        }

        int CompareCards(BrowserCard first, BrowserCard second)
        {
            var comparer = StringComparer.CurrentCultureIgnoreCase;
            int comparison = orderBy switch
            {
                CardSort.Personality => comparer.Compare(first.Personality, second.Personality),
                CardSort.Name => comparer.Compare(first.Name, second.Name),
                CardSort.Filename => comparer.Compare(first.Filename, second.Filename),
                CardSort.LastModified => first.Card.Modified.CompareTo(second.Card.Modified),
                _ => throw new ArgumentOutOfRangeException(nameof(orderBy))
            };
            if (comparison == 0)
                comparison = StringComparer.Ordinal.Compare(first.Card.Path, second.Card.Path);

            return descending ? -Math.Sign(comparison) : comparison;
        }

        void Populate()
        {
            gallery.Clear();
            results.Clear();
            int selection = 0;
            string query = search.Text.Trim();
            foreach (var card in cards)
            {
                if (selectedGender != CardGender.All && (CardGender)card.Card.Member.Gender != selectedGender)
                    continue;
                if (!card.Name.Contains(query, StringComparison.OrdinalIgnoreCase) && !card.Filename.Contains(query, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!portraits.TryGetValue(card.Card.Path, out var portrait))
                {
                    portrait = CharacterCardImages.PortraitTexture(card.Card.Member.Portrait);
                    portraits.Add(card.Card.Path, portrait);
                }
                int index = gallery.AddItem(card.Name.Length == 0 ? card.Filename : card.Name, portrait);
                gallery.SetItemTooltip(index, card.Filename);
                results.Add(card);
                if (ReferenceEquals(selected, card))
                    selection = index;
            }

            count.Text = results.Count == 1 ? "1 card" : $"{results.Count} cards";
            empty.Visible = results.Count == 0;
            details.Visible = results.Count > 0;
            load.Disabled = results.Count == 0;
            if (results.Count == 0)
            {
                selected = null;
                cover.Texture = null;
                return;
            }

            gallery.Select(selection);
            gallery.EnsureCurrentIsVisible();
            SelectCard(selection);
        }

        void SelectCard(long index)
        {
            var card = results[(int)index];
            if (ReferenceEquals(selected, card))
                return;

            selected = card;
            cover.Texture = CharacterCardImages.CoverTexture(card.Card.Member) ?? portraits[card.Card.Path];
            characterName.Text = card.Name;
            characterName.TooltipText = card.Name;
            personality.Text = card.Personality;
            personality.TooltipText = card.Personality;
            filename.Text = card.Filename;
            filename.TooltipText = card.Filename;
            modified.Text = card.Card.Modified == 0 ? "" : DateTimeOffset.FromUnixTimeSeconds((long)card.Card.Modified).ToLocalTime().ToString("g");
            modified.TooltipText = $"Last modified {modified.Text}";
        }

        void ActivateCard(long index)
        {
            SelectCard(index);
            LoadSelected();
        }

        void LoadSelected()
        {
            if (selected is null)
                return;

            string path = selected.Card.Path;
            try
            {
                LoadDocument(CreatorCardFile.LoadForEditor(path), path);
                sheet.Close();
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                sheet.ShowError(error.Message);
            }
        }
    }
    private async void Save(bool asNew)
    {
        _history.EndGesture();
        if (!Document.HasSaveName)
        {
            ShowError("Enter a character name before saving.");

            return;
        }
        if (_saving || _cardSheet is not null)
            return;

        _saving = true;
        RecordPhotoStep();
        CommitPhotoImages();
        BeginSaveProgress();
        try
        {
            var document = Document.Clone();
            var sourceImages = await CreatorCardRenderer.PrepareForSave(
                this,
                document,
                new(_useCase, _automaticPreviews),
                progress: UpdateSaveProgress);
            if (!IsInstanceValid(this) || !IsInsideTree())
            {
                return;
            }

            string savedPath = CreatorCardFile.SaveFromEditor(document, _savePath, asNew);
            UpdateSaveProgress(SaveProgressMaximum, "Card saved");
            // Change the document only after a successful atomic write.
            _history.Change(
                d =>
                {
                    d.Id = document.Id;
                    d.Cover = sourceImages.Cover;
                    d.Portrait = sourceImages.Portrait;
                });
            _savePath = savedPath;
            _history.MarkSaved();
            if (_photoPanel is not null)
            {
                RememberPhotoImages();
                RefreshShotThumbnail();
                if (_photoSteps.Count > 0)
                    _photoSteps[_photoStep] = _photoSteps[_photoStep] with { Cover = Document.Cover, Portrait = Document.Portrait };
            }
            RefreshHistory();
            SetStatus($"Saved {Path.GetFileName(savedPath)}");
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            SetStatus("Card was not saved.");
            ShowError(e.Message);
        }
        finally
        {
            _saving = false;
            EndSaveProgress();
        }
    }
    private bool _saving;
    private ColorRect? _saveOverlay;
    private ProgressBar? _saveProgress;
    private Label? _saveStage;
    private readonly List<(BaseButton Button, bool Disabled)> _saveButtonStates = [];

    private void BeginSaveProgress()
    {
        GetViewport().GuiReleaseFocus();
        _voicePreview.Stop();
        _saveButtonStates.Clear();
        foreach (var button in FindChildren(
            "*",
            "BaseButton",
            true,
            false).OfType<BaseButton>())
        {
            _saveButtonStates.Add((button, button.Disabled));
            button.Disabled = true;
        }
        _saveOverlay = new ColorRect
        {
            Name = "SaveProgressOverlay",
            Color = new Color(
                0,
                0,
                0,
                ModalOverlayOpacity),
            MouseFilter = MouseFilterEnum.Stop,
            ZIndex = ModalOverlayZIndex
        };
        AddChild(_saveOverlay);
        _saveOverlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", DialogPanel());
        _saveOverlay.AddChild(panel);
        panel.SetAnchorsAndOffsetsPreset(LayoutPreset.Center);
        panel.OffsetLeft = -SavePanelHalfWidth;
        panel.OffsetRight = SavePanelHalfWidth;
        panel.OffsetTop = -SavePanelHalfHeight;
        panel.OffsetBottom = SavePanelHalfHeight;
        var content = new VBoxContainer();
        content.AddThemeConstantOverride("separation", SaveContentSeparation);
        panel.AddChild(content);
        Text(content, "Saving character", SaveTitleFontSize);
        _saveStage = Text(content, "Preparing character card…", SaveStageFontSize);
        _saveStage.Modulate = Muted;
        _saveProgress = new ProgressBar
        {
            CustomMinimumSize = SaveProgressMinimumSize,
            MinValue = 0,
            MaxValue = SaveProgressMaximum,
            ShowPercentage = true,
            AccessibilityName = "Character save progress"
        };
        ProgressBar backgroundProgress = _saveProgress;
        StringName backgroundStyleName = "background";
        var progressBackground = new Color("1e2128");
        StyleBox backgroundStyle = Box(progressBackground);
        backgroundProgress.AddThemeStyleboxOverride(backgroundStyleName, backgroundStyle);
        ProgressBar fillProgress = _saveProgress;
        StringName fillStyleName = "fill";
        StyleBox fillStyle = Box(Accent, Accent);
        fillProgress.AddThemeStyleboxOverride(fillStyleName, fillStyle);
        content.AddChild(_saveProgress);
    }

    private void UpdateSaveProgress(float percent, string stageText)
    {
        if (_saveProgress is null || !IsInstanceValid(_saveProgress))
        {
            return;
        }

        _saveProgress.Value = percent;
        _saveStage!.Text = stageText;
    }

    private void EndSaveProgress()
    {
        foreach (var (button, disabled) in _saveButtonStates)
        {
            if (IsInstanceValid(button))
            {
                button.Disabled = disabled;
            }
        }

        _saveButtonStates.Clear();
        if (_saveOverlay is not null && IsInstanceValid(_saveOverlay))
        {
            _saveOverlay.QueueFree();
        }

        _saveOverlay = null;
        _saveProgress = null;
        _saveStage = null;
        if (IsInsideTree())
        {
            RefreshHistory();
        }
    }
}
