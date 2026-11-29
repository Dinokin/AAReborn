using AAReborn.Characters.Rendering;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Creator.Rendering;
using AAReborn.Content.Original;
using AAReborn.Storage.Cards;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private enum CardGender
    {
        Male = 0,
        Female = 1
    }

    private enum CardColumn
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
    private const int SaveTitleFontSize = 18;
    private const int SaveStageFontSize = 12;
    private const int CardTabFrameZIndex = 1;
    private const int CardTableFrameHorizontalPadding = 4;
    private const int CardCoverPreviewGap = 8;
    private const int CardCoverPreviewZIndex = 2;
    private const int CardPersonalityColumnWidth = 76;
    private const int CardNameColumnMinimumWidth = 136;
    private const int CardFilenameColumnWidth = 108;
    private const int CardModifiedColumnWidth = 114;
    private static readonly CardColumn[] CardColumns = Enum.GetValues<CardColumn>();
    private static readonly Vector2I CardThumbnailSize = new(48, 58);
    private static readonly Vector2I NewCharacterDialogSize = new(200, 48);
    private static readonly Vector2I LoadCharacterMinimumSize = new(480, 450);
    private static readonly Vector2I LoadCharacterDialogSize = new(492, 470);
    private static readonly Vector2 LoadCharacterContentSize = new(448, 390);
    private static readonly Vector2 LoadCharacterSearchSize = new(0, 34);
    private static readonly Vector2 SaveProgressMinimumSize = new(380, 22);
    private CardSheet? _cardSheet;

    private void OpenNew()
    {
        var choices = new HBoxContainer();
        if (OS.HasFeature("android"))
        {
            var sheet = OpenCardSheet("New character", NewCharacterDialogSize);
            sheet.Content.AddChild(choices);
            BuildGenderChoices(choices, sheet.Close, sheet.ShowError);

            return;
        }

        var dialog = new Window
        {
            Title = "New character",
            Visible = false,
            Transient = true,
            Theme = Theme
        };
        AddChild(dialog);
        dialog.AddChild(choices);
        choices.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        choices.OffsetLeft = PanelHorizontalMargin;
        choices.OffsetRight = -PanelHorizontalMargin;
        choices.OffsetTop = PanelVerticalMargin;
        choices.OffsetBottom = -PanelVerticalMargin;
        BuildGenderChoices(choices, dialog.QueueFree, message => ShowError(message, dialog));
        dialog.CloseRequested += dialog.QueueFree;
        ModalDialogInput.PopupCentered(dialog, NewCharacterDialogSize);
    }

    private void BuildGenderChoices(HBoxContainer choices, Action close, Action<string> showError)
    {
        void Create(int gender)
        {
            try
            {
                global::AAReborn.Characters.Creator.CreatorDocument newDocument = CreatorDocument.New(gender);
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
        var box = new VBoxContainer
        {
            CustomMinimumSize = LoadCharacterContentSize
        };
        if (OS.HasFeature("android"))
        {
            OpenAndroidCards(box);

            return;
        }

        var dialog = new ConfirmationDialog
        {
            Title = "Load character",
            OkButtonText = "Load",
            CancelButtonText = "Cancel",
            MinSize = LoadCharacterMinimumSize
        };
        AddChild(dialog);
        dialog.AddChild(box);
        dialog.Confirmed += BuildCardBrowser(box, dialog.GetOkButton(), dialog.QueueFree, message => ShowError(message, dialog));
        dialog.Canceled += dialog.QueueFree;
        ModalDialogInput.PopupCentered(dialog, LoadCharacterDialogSize);
    }

    private void OpenAndroidCards(VBoxContainer box)
    {
        var sheet = OpenCardSheet("Load character", LoadCharacterDialogSize);
        sheet.Content.AddChild(box);
        var loadButton = new Button
        {
            Text = "Load",
            Disabled = true,
            CustomMinimumSize = new(0, CreatorControlHeight)
        };
        sheet.Actions.AddChild(loadButton);
        sheet.Actions.MoveChild(loadButton, 0);
        try
        {
            loadButton.Pressed += BuildCardBrowser(box, loadButton, sheet.Close, sheet.ShowError);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            sheet.ShowError(error.Message);
        }
    }

    private CardSheet OpenCardSheet(string title, Vector2I minimumSize)
    {
        var previousFocusBehavior = FocusBehaviorRecursive;
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;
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
        var panel = new PanelContainer { CustomMinimumSize = minimumSize };
        panel.AddThemeStyleboxOverride("panel", Box(Surface));
        center.AddChild(panel);
        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", PropertiesSeparation);
        panel.AddChild(stack);
        Text(stack, title, SaveTitleFontSize);

        var content = new VBoxContainer();
        stack.AddChild(content);
        var error = Text(stack, "");
        error.Name = "CreatorCardSheetError";
        error.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        error.Hide();
        var actions = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        stack.AddChild(actions);

        var cancelButton = new Button { Text = "Cancel", CustomMinimumSize = new(0, CreatorControlHeight) };
        actions.AddChild(cancelButton);
        cancelButton.Pressed += Close;
        _cardSheet = new(content, actions, error, Close);

        return _cardSheet;

        void Close()
        {
            overlay.Hide();
            overlay.QueueFree();
            FocusBehaviorRecursive = previousFocusBehavior;
            _cardSheet = null;
        }
    }

    private Action BuildCardBrowser(VBoxContainer box, Button loadButton, Action close, Action<string> showError)
    {
        var search = new LineEdit
        {
            PlaceholderText = "Search all cards by name or filename",
            CustomMinimumSize = LoadCharacterSearchSize
        };
        box.AddChild(search);

        var cardBrowser = new VBoxContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        cardBrowser.AddThemeConstantOverride("separation", -PanelBorderWidth);
        box.AddChild(cardBrowser);

        var tableStyle = Box(Surface);
        tableStyle.ContentMarginLeft = CardTableFrameHorizontalPadding;
        tableStyle.ContentMarginRight = CardTableFrameHorizontalPadding;
        var tabFrameStyle = (StyleBoxFlat)tableStyle.Duplicate();
        tabFrameStyle.CornerRadiusBottomLeft = 0;
        tabFrameStyle.CornerRadiusBottomRight = 0;
        tabFrameStyle.BorderWidthBottom = 0;
        tabFrameStyle.ContentMarginBottom = 0;
        var tabFrame = new PanelContainer
        {
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter,
            ZIndex = CardTabFrameZIndex
        };
        tabFrame.AddThemeStyleboxOverride("panel", tabFrameStyle);
        cardBrowser.AddChild(tabFrame);

        var tabs = new TabBar
        {
            FocusMode = FocusModeEnum.All,
            AccessibilityName = "Card gender",
            TabAlignment = TabBar.AlignmentMode.Center,
            ClipTabs = false
        };
        var selectedTab = Box(Colors.Transparent, Accent);
        selectedTab.SetCornerRadiusAll(0);
        selectedTab.SetBorderWidthAll(0);
        selectedTab.BorderWidthBottom = PanelBorderWidth;
        var idleTab = (StyleBoxFlat)selectedTab.Duplicate();
        idleTab.BorderWidthBottom = 0;
        tabs.AddThemeStyleboxOverride("tab_selected", selectedTab);
        tabs.AddThemeStyleboxOverride("tab_unselected", idleTab);
        tabs.AddThemeStyleboxOverride("tab_hovered", idleTab);
        tabs.AddTab(nameof(CardGender.Male));
        tabs.AddTab(nameof(CardGender.Female));
        tabFrame.AddChild(tabs);

        var cardList = CreateCardTable();
        cardList.AddThemeStyleboxOverride("panel", tableStyle);
        cardBrowser.AddChild(cardList);
        var coverPreview = new TextureRect
        {
            Name = "CoverPreview",
            Visible = false,
            TopLevel = true,
            ZIndex = CardCoverPreviewZIndex,
            MouseFilter = MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            TextureFilter = TextureFilterEnum.Linear
        };
        cardList.AddChild(coverPreview);
        var cards = CharacterCards.Catalog();
        var cardsByPath = cards.ToDictionary(card => card.Path, StringComparer.Ordinal);
        var personalities = Assets.Instance.Personalities;
        CardColumn? sortColumn = null;
        bool sortDescending = false;
        string? previewCardPath = null;

        void HideCoverPreview()
        {
            coverPreview.Hide();
            cardList.AutoTooltip = true;
        }

        void PreviewCoverOnHover(InputEvent input)
        {
            if (input is not InputEventMouseMotion motion)
                return;
            if (OS.HasFeature("android") && motion.Device == InputEvent.DeviceIdEmulation)
            {
                HideCoverPreview();

                return;
            }

            if (cardList.GetColumnAtPosition(motion.Position) != (int)CardColumn.Name ||
                cardList.GetItemAtPosition(motion.Position) is not { } row ||
                row.GetIcon((int)CardColumn.Name) is not { } portrait)
            {
                HideCoverPreview();
                return;
            }

            var thumbnail = CardThumbnailRect(cardList, row, portrait.GetSize());
            if (!thumbnail.HasPoint(motion.Position))
            {
                HideCoverPreview();
                return;
            }

            string cardPath = row.GetMetadata((int)CardColumn.Filename).AsString();
            if (cardPath != previewCardPath)
            {
                previewCardPath = cardPath;
                coverPreview.Texture = CharacterCardImages.CoverTexture(cardsByPath[cardPath].Member);
            }

            if (coverPreview.Texture is not { } cover)
            {
                HideCoverPreview();
                return;
            }

            var imageSize = cover.GetSize();
            var visibleArea = cardList.GetViewportRect();
            var previewSize = FitCardCover(imageSize, visibleArea.Size.Min(imageSize));
            var previewPosition = cardList.GlobalPosition + new Vector2(thumbnail.End.X + CardCoverPreviewGap, thumbnail.Position.Y);
            coverPreview.Size = previewSize;
            coverPreview.Position = previewPosition.Clamp(visibleArea.Position, visibleArea.End - previewSize);
            cardList.AutoTooltip = false;
            coverPreview.Show();
        }

        void OrderRows(TreeItem root)
        {
            if (sortColumn is not { } column)
                return;

            static long ModifiedTime(TreeItem row)
            {
                return row.GetMetadata((int)CardColumn.LastModified).AsInt64();
            }

            var rows = root.GetChildren();
            int columnIndex = (int)column;
            var orderedRows = column == CardColumn.LastModified
                ? rows.OrderBy(ModifiedTime)
                : rows.OrderBy(row => row.GetText(columnIndex), StringComparer.CurrentCultureIgnoreCase);
            var sortedRows = orderedRows.ThenBy(row => row.GetText((int)CardColumn.Filename), StringComparer.OrdinalIgnoreCase);

            // Moving existing rows preserves selection and avoids decoding the portraits again.
            foreach (var row in sortDescending ? sortedRows : sortedRows.Reverse())
            {
                var firstRow = root.GetFirstChild();
                if (row != firstRow)
                    row.MoveBefore(firstRow);
            }
        }

        void SortByHeader(long columnIndex, long mouseButtonIndex)
        {
            if ((MouseButton)mouseButtonIndex != MouseButton.Left)
                return;

            HideCoverPreview();
            var column = (CardColumn)columnIndex;
            sortDescending = sortColumn == column ? !sortDescending : column == CardColumn.LastModified;
            if (sortColumn is { } previousColumn)
                cardList.SetColumnTitle((int)previousColumn, CardColumnTitle(previousColumn));

            sortColumn = column;
            cardList.SetColumnTitle((int)column, CardColumnTitle(column) + (sortDescending ? " ↓" : " ↑"));
            OrderRows(cardList.GetRoot());
        }

        void Populate()
        {
            HideCoverPreview();
            cardList.Clear();
            var root = cardList.CreateItem();
            loadButton.Disabled = true;
            var gender = (CardGender)tabs.CurrentTab;
            string query = search.Text;
            foreach (var card in cards)
            {
                if (query.Length == 0 && (CardGender)card.Member.Gender != gender)
                    continue;

                string name = $"{card.Member.Family} {card.Member.Given}";
                string filename = Path.GetFileName(card.Path);
                if (!$"{name} · {filename}".Trim().Contains(query, StringComparison.OrdinalIgnoreCase))
                    continue;

                long modifiedAt = (long)card.Modified;
                var row = cardList.CreateItem(root);
                row.SetMetadata((int)CardColumn.Filename, card.Path);
                row.SetMetadata((int)CardColumn.LastModified, modifiedAt);
                row.SetText((int)CardColumn.Personality, personalities.DisplayName(card.Member.Personality));
                row.SetText((int)CardColumn.Name, name.Trim());
                if (CharacterCardImages.PortraitTexture(card.Member.Portrait) is { } portrait)
                {
                    portrait.SetSizeOverride(CardThumbnailSize);
                    row.SetIcon((int)CardColumn.Name, portrait);
                }
                row.SetText((int)CardColumn.Filename, filename);
                row.SetText((int)CardColumn.LastModified, modifiedAt == 0 ? "—" : DateTimeOffset.FromUnixTimeSeconds(modifiedAt).ToLocalTime().ToString("g"));

                foreach (var column in CardColumns)
                    row.SetTextOverrunBehavior((int)column, TextServer.OverrunBehavior.TrimEllipsis);
            }

            OrderRows(root);
        }

        void RefreshForTab(long _)
        {
            if (search.Text.Length == 0)
                Populate();
        }

        Populate();
        search.TextChanged += _ => Populate();
        tabs.TabChanged += RefreshForTab;
        cardList.ItemSelected += () => loadButton.Disabled = false;
        cardList.ColumnTitleClicked += SortByHeader;
        cardList.GuiInput += PreviewCoverOnHover;
        cardList.MouseExited += HideCoverPreview;
        foreach (var scrollBar in cardList.GetChildren(includeInternal: true).OfType<ScrollBar>())
            scrollBar.ValueChanged += _ => HideCoverPreview();

        void Load()
        {
            if (cardList.GetSelected() is not { } selection)
                return;

            string path = selection.GetMetadata((int)CardColumn.Filename).AsString();
            try
            {
                var document = CreatorCardFile.LoadForEditor(path);
                LoadDocument(document, path);
                close();
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                showError(e.Message);
            }
        }
        cardList.ItemActivated += Load;

        return Load;
    }

    private static Vector2 FitCardCover(Vector2 imageSize, Vector2 bounds)
    {
        return imageSize * MathF.Min(bounds.X / imageSize.X, bounds.Y / imageSize.Y);
    }

    private static Rect2 CardThumbnailRect(Tree cardList, TreeItem row, Vector2 iconSize)
    {
        var cell = cardList.GetItemAreaRect(row, (int)CardColumn.Name);
        int spacing = cardList.GetThemeConstant("h_separation");
        int top = cardList.GetThemeConstant("inner_item_margin_top");
        int bottom = cardList.GetThemeConstant("inner_item_margin_bottom");
        float x = cardList.IsLayoutRtl()
            ? cell.End.X - spacing - cardList.GetThemeConstant("inner_item_margin_right") - iconSize.X
            : cell.Position.X + spacing + cardList.GetThemeConstant("inner_item_margin_left");
        float y = cell.Position.Y + top + MathF.Floor((cell.Size.Y - top - bottom - iconSize.Y) * .5f);

        return new(new Vector2(x, y), iconSize);
    }

    private static Tree CreateCardTable()
    {
        var table = new Tree
        {
            Columns = CardColumns.Length,
            ColumnTitlesVisible = true,
            HideRoot = true,
            SelectMode = Tree.SelectModeEnum.Row,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            AccessibilityName = "Character cards",
            AutoTooltip = true
        };
        table.SetColumnCustomMinimumWidth((int)CardColumn.Personality, CardPersonalityColumnWidth);
        table.SetColumnCustomMinimumWidth((int)CardColumn.Name, CardNameColumnMinimumWidth);
        table.SetColumnCustomMinimumWidth((int)CardColumn.Filename, CardFilenameColumnWidth);
        table.SetColumnCustomMinimumWidth((int)CardColumn.LastModified, CardModifiedColumnWidth);
        foreach (var column in CardColumns)
        {
            table.SetColumnTitle((int)column, CardColumnTitle(column));
            table.SetColumnTitleAlignment((int)column, HorizontalAlignment.Left);
            table.SetColumnClipContent((int)column, true);
            table.SetColumnExpand((int)column, column == CardColumn.Name);
        }

        return table;
    }

    private static string CardColumnTitle(CardColumn column)
    {
        return column switch
        {
            CardColumn.Personality => "Personality",
            CardColumn.Name => "Name",
            CardColumn.Filename => "Filename",
            CardColumn.LastModified => "Last Modified",
            _ => throw new ArgumentOutOfRangeException(nameof(column))
        };
    }

    private async void Save(bool asNew)
    {
        _history.EndGesture();
        if (!Document.HasSaveName)
        {
            ShowError("Enter a character name before saving.");

            return;
        }
        if (_saving)
        {
            return;
        }

        _saving = true;
        BeginSaveProgress();
        try
        {
            var document = Document.Clone();
            var images = await CreatorCardRenderer.Render(
                this,
                document,
                useCase: _useCase,
                progress: UpdateSaveProgress);
            if (!IsInstanceValid(this) || !IsInsideTree())
            {
                return;
            }

            document.Cover = images.Cover;
            document.Portrait = images.Portrait;
            var saved = CreatorCardFile.SaveFromEditor(document, _savePath, asNew);
            UpdateSaveProgress(SaveProgressMaximum, "Card saved");
            // Change the document only after a successful atomic write.
            _history.Change(
                d =>
                {
                    d.Id = saved.Id;
                    d.Cover = document.Cover;
                    d.Portrait = document.Portrait;
                });
            _savePath = saved.Path;
            _history.MarkSaved();
            RefreshHistory();
            _status.Text = $"Saved {Path.GetFileName(saved.Path)}";
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            _status.Text = "Card was not saved.";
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
        global::Godot.PanelContainer savePanel = panel;
        global::Godot.StringName panelStyleName = "panel";
        global::Godot.StyleBox panelStyle = Box(Surface);
        savePanel.AddThemeStyleboxOverride(panelStyleName, panelStyle);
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
        global::Godot.ProgressBar backgroundProgress = _saveProgress;
        global::Godot.StringName backgroundStyleName = "background";
        var progressBackground = new Color("1e2128");
        global::Godot.StyleBox backgroundStyle = Box(progressBackground);
        backgroundProgress.AddThemeStyleboxOverride(backgroundStyleName, backgroundStyle);
        global::Godot.ProgressBar fillProgress = _saveProgress;
        global::Godot.StringName fillStyleName = "fill";
        global::Godot.StyleBox fillStyle = Box(Accent, Accent);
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
