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
                global::CreatorDocument computedDocument = CreatorDocument.New(gender);
                LoadDocument(computedDocument, null);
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

        void Cancel()
        {
            dialog.QueueFree();
            if (_history.Document is null)
            {
                Closed?.Invoke();
            }
        }
        dialog.CloseRequested += Cancel;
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
        var list = new ItemList
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            FixedIconSize = LoadCharacterIconSize,
            SameColumnWidth = true
        };
        box.AddChild(list);
        var cards = RosterCard.Catalog();
        var visible = new List<CharacterCard>();

        void Populate(string query)
        {
            list.Clear();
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
                global::Godot.ItemList receiverList = list;
                string computedText = label;
                global::Godot.Texture2D? computedIcon = RosterCard.PortraitTexture(card.Member.Portrait);
                receiverList.AddItem(computedText, computedIcon);
            }
        }
        Populate("");
        search.TextChanged += Populate;
        list.ItemSelected += _ => dialog.GetOkButton().Disabled = false;

        void Load()
        {
            var selection = list.GetSelectedItems();
            if (selection.Length != 1)
            {
                return;
            }

            var card = visible[selection[0]];
            try
            {
                var read = CreatorCardFile.ReadCard(card.Path);
                string? editablePath = read.Original ? null : card.Path;
                LoadDocument(read.Document, editablePath);
                dialog.QueueFree();
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                ShowError(e.Message);
            }
        }
        dialog.Confirmed += Load;
        list.ItemActivated += _ => Load();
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

            string computedPath1 = Assets.DataDirectory;
            string computedPath3 = document.Gender == 0 ? "Male" : "Female";
            string directory = Path.Combine(computedPath1, "save", computedPath3);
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

            global::CreatorDocument computedDocument2 = document;
            string computedDirectory = directory;
            string? computedOverwrite = asNew || changedGenderFolder ? null : _savePath;
            string path = CreatorCardFile.Save(computedDocument2, computedDirectory, computedOverwrite);
            UpdateSaveProgress(SaveProgressMaximum, "Card saved");
            // Change the document only after a successful atomic write.
            _history.Change(
                d =>
                {
                    d.Id = document.Id;
                    d.Cover = document.Cover;
                    d.Portrait = document.Portrait;
                    global::CreatorDocument receiverD = d;
                    uint computedRainbowCard = document.Get("rainbowCard");
                    receiverD.Set("rainbowCard", computedRainbowCard);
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
        global::Godot.PanelContainer receiverPanel = panel;
        global::Godot.StringName computedName = "panel";
        global::Godot.StyleBox computedStylebox = Box(Surface);
        receiverPanel.AddThemeStyleboxOverride(computedName, computedStylebox);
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
        global::Godot.ProgressBar receiverSaveProgress = _saveProgress;
        global::Godot.StringName computedName2 = "background";
        var progressBackground = new Color("1e2128");
        global::Godot.StyleBox computedStylebox2 = Box(progressBackground);
        receiverSaveProgress.AddThemeStyleboxOverride(computedName2, computedStylebox2);
        global::Godot.ProgressBar receiverSaveProgress2 = _saveProgress;
        global::Godot.StringName computedName3 = "fill";
        global::Godot.StyleBox computedStylebox3 = Box(Accent, Accent);
        receiverSaveProgress2.AddThemeStyleboxOverride(computedName3, computedStylebox3);
        content.AddChild(_saveProgress);
    }

    private void UpdateSaveProgress(float percent, string stage)
    {
        if (_saveProgress is null || !IsInstanceValid(_saveProgress))
        {
            return;
        }

        _saveProgress.Value = percent;
        _saveStage!.Text = stage;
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
