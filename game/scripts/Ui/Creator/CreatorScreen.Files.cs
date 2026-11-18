using Godot;

public partial class CreatorScreen
{
    private const float SaveProgressMaximum = 100;
    private const float SaveOverlayOpacity = .35f;
    private const int SaveOverlayLayer = 100;
    private const int SavePanelHalfWidth = 210;
    private const int SavePanelHalfHeight = 62;
    private const int SaveContentSeparation = 12;
    private const int SaveTitleFontSize = 18;
    private const int SaveStageFontSize = 12;
    private static readonly Vector2I NewCharacterDialogSize = new(200, 48);
    private static readonly Vector2I LoadCharacterMinimumSize = new(660, 450);
    private static readonly Vector2I LoadCharacterDialogSize = new(680, 470);
    private static readonly Vector2 LoadCharacterContentSize = new(620, 390);
    private static readonly Vector2 LoadCharacterSearchSize = new(0, 34);
    private static readonly Vector2I LoadCharacterIconSize = new(48, 56);
    private static readonly Vector2 SaveProgressMinimumSize = new(380, 22);

    private void OpenNew()
    {
        var dialog = new Window
        {
            Title = "New character",
            Exclusive = true,
            Theme = Theme
        };
        AddChild(dialog);
        var choices = new HBoxContainer();
        dialog.AddChild(choices);
        choices.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        choices.OffsetLeft = PanelHorizontalMargin;
        choices.OffsetRight = -PanelHorizontalMargin;
        choices.OffsetTop = PanelVerticalMargin;
        choices.OffsetBottom = -PanelVerticalMargin;

        void Create(int gender)
        {
            try
            {
                global::CreatorDocument newDocument = CreatorDocument.New(gender);
                LoadDocument(newDocument, null);
                dialog.QueueFree();
            }
            catch (Exception e) when (e is IOException or InvalidDataException)
            {
                ShowError(e.Message);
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

        dialog.CloseRequested += dialog.QueueFree;
        dialog.PopupCentered(NewCharacterDialogSize);
    }

    private void OpenCards()
    {
        var dialog = new ConfirmationDialog
        {
            Title = "Load character",
            OkButtonText = "Load",
            CancelButtonText = "Cancel",
            MinSize = LoadCharacterMinimumSize
        };
        AddChild(dialog);
        var box = new VBoxContainer
        {
            CustomMinimumSize = LoadCharacterContentSize
        };
        dialog.AddChild(box);
        var search = new LineEdit
        {
            PlaceholderText = "Search name or filename",
            CustomMinimumSize = LoadCharacterSearchSize
        };
        box.AddChild(search);
        var cardList = new ItemList
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            FixedIconSize = LoadCharacterIconSize,
            SameColumnWidth = true
        };
        box.AddChild(cardList);
        var cards = CharacterCards.Catalog();
        var visible = new List<CharacterCard>();

        void Populate(string query)
        {
            cardList.Clear();
            visible.Clear();
            dialog.GetOkButton().Disabled = true;
            foreach (var card in cards)
            {
                string label = $"{card.Member.Family} {card.Member.Given} · {Path.GetFileName(card.Path)}".Trim();
                if (!label.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                visible.Add(card);
                global::Godot.ItemList visibleCardList = cardList;
                string cardLabel = label;
                global::Godot.Texture2D? portraitIcon = CharacterCards.PortraitTexture(card.Member.Portrait);
                visibleCardList.AddItem(cardLabel, portraitIcon);
            }
        }
        Populate("");
        search.TextChanged += Populate;
        cardList.ItemSelected += _ => dialog.GetOkButton().Disabled = false;

        void Load()
        {
            var selection = cardList.GetSelectedItems();
            if (selection.Length != 1)
            {
                return;
            }

            var card = visible[selection[0]];
            try
            {
                var document = CreatorCardFile.Read(card.Path);
                LoadDocument(document, card.Path);
                dialog.QueueFree();
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                ShowError(e.Message);
            }
        }
        dialog.Confirmed += Load;
        cardList.ItemActivated += _ => Load();
        dialog.Canceled += dialog.QueueFree;
        dialog.PopupCentered(LoadCharacterDialogSize);
    }

    private async void Save(bool asNew)
    {
        _history.EndGesture();
        if (string.IsNullOrWhiteSpace(Document.Family) && string.IsNullOrWhiteSpace(Document.Given))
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
            document.SelectAauStyle(0);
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
            if (asNew)
            {
                document.Id = Guid.NewGuid().ToString("N");
            }

            string dataDirectory = Assets.DataDirectory;
            string genderFolder = document.Gender == 0 ? "Male" : "Female";
            string directory = Path.Combine(dataDirectory, "save", genderFolder);
            bool changedGenderFolder = false;
            if (_savePath is not null)
            {
                string savedDirectory = Path.GetDirectoryName(_savePath)!;
                string fullSavedDirectory = Path.GetFullPath(savedDirectory);
                string fullDirectory = Path.GetFullPath(directory);
                changedGenderFolder = !string.Equals(fullSavedDirectory, fullDirectory, StringComparison.OrdinalIgnoreCase);
            }
            if (changedGenderFolder && !asNew)
            {
                document.Id = Guid.NewGuid().ToString("N");
            }

            global::CreatorDocument storedDocument = document;
            string cardDirectory = directory;
            string? overwritePath = asNew || changedGenderFolder ? null : _savePath;
            string path = CreatorCardFile.Save(storedDocument, cardDirectory, overwritePath);
            UpdateSaveProgress(SaveProgressMaximum, "Card saved");
            // Change the document only after a successful atomic write.
            _history.Change(
                d =>
                {
                    d.Id = document.Id;
                    d.Cover = document.Cover;
                    d.Portrait = document.Portrait;
                    global::CreatorDocument savedDocument = d;
                    uint rainbowFlag = document.Get("rainbowCard");
                    savedDocument.Set("rainbowCard", rainbowFlag);
                });
            _savePath = path;
            _history.MarkSaved();
            RefreshHistory();
            _status.Text = $"Saved {Path.GetFileName(path)}";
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
                SaveOverlayOpacity),
            MouseFilter = MouseFilterEnum.Stop,
            ZIndex = SaveOverlayLayer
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
