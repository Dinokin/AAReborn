using Godot;

public partial class CreatorScreen
{
    private void OpenNew()
    {
        var dialog = new AcceptDialog
        {
            Title = "New character",
            DialogText = "Choose the character’s gender.",
            Exclusive = true
        };
        AddChild(dialog);
        dialog.GetOkButton().Text = "Cancel";
        var female = dialog.AddButton("Female", true, "female");
        var male = dialog.AddButton("Male", true, "male");
        dialog.CustomAction += action =>
        {
            try
            {
                LoadDocument(CreatorDocument.New(action == "male" ? 0 : 1), null);
                dialog.QueueFree();
            }
            catch (Exception e) when (e is IOException or InvalidDataException) { ShowError(e.Message); }
        };

        void Cancel()
        {
            dialog.QueueFree();
            if (_history.Document is null)
            {
                Closed?.Invoke();
            }
        }
        dialog.Confirmed += Cancel;
        dialog.Canceled += Cancel;
        dialog.PopupCentered(new(360, 150));
    }

    private void OpenCards()
    {
        var dialog = new ConfirmationDialog
        {
            Title = "Load character",
            OkButtonText = "Load",
            CancelButtonText = "Cancel",
            MinSize = new(660, 450)
        };
        AddChild(dialog);
        var box = new VBoxContainer
        {
            CustomMinimumSize = new(620, 390)
        };
        dialog.AddChild(box);
        var search = new LineEdit
        {
            PlaceholderText = "Search name or filename",
            CustomMinimumSize = new(0, 34)
        };
        box.AddChild(search);
        var list = new ItemList
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            FixedIconSize = new(48, 56),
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
                list.AddItem(label, RosterCard.PortraitTexture(card.Member.Portrait));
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
                var document = CreatorCardFile.Read(card.Path, out bool original);
                LoadDocument(document, original ? null : card.Path);
                dialog.QueueFree();
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { ShowError(e.Message); }
        }
        dialog.Confirmed += Load;
        list.ItemActivated += _ => Load();
        dialog.Canceled += dialog.QueueFree;
        dialog.PopupCentered(new(680, 470));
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

            string directory = Path.Combine(Assets.DataDirectory, "save", document.Gender == 0 ? "Male" : "Female");
            bool changedGenderFolder = _savePath is not null &&
                !string.Equals(Path.GetFullPath(Path.GetDirectoryName(_savePath)!), Path.GetFullPath(directory), StringComparison.OrdinalIgnoreCase);
            if (changedGenderFolder && !asNew)
            {
                document.Id = Guid.NewGuid().ToString("N");
            }

            string path = CreatorCardFile.Save(document, directory, asNew || changedGenderFolder ? null : _savePath);
            UpdateSaveProgress(100, "Card saved");
            // Change the document only after a successful atomic write.
            _history.Change(
                d =>
                {
                    d.Id = document.Id;
                    d.Cover = document.Cover;
                    d.Portrait = document.Portrait;
                    d.Set("rainbowCard", document.Get("rainbowCard"));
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
                .35f),
            MouseFilter = MouseFilterEnum.Stop,
            ZIndex = 100
        };
        AddChild(_saveOverlay);
        _saveOverlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", Box(Surface));
        _saveOverlay.AddChild(panel);
        panel.SetAnchorsAndOffsetsPreset(LayoutPreset.Center);
        panel.OffsetLeft = -210;
        panel.OffsetRight = 210;
        panel.OffsetTop = -62;
        panel.OffsetBottom = 62;
        var content = new VBoxContainer();
        content.AddThemeConstantOverride("separation", 12);
        panel.AddChild(content);
        Text(content, "Saving character", 18);
        _saveStage = Text(content, "Preparing character card…", 12);
        _saveStage.Modulate = Muted;
        _saveProgress = new ProgressBar
        {
            CustomMinimumSize = new(380, 22),
            MinValue = 0,
            MaxValue = 100,
            ShowPercentage = true,
            AccessibilityName = "Character save progress"
        };
        _saveProgress.AddThemeStyleboxOverride("background", Box(new Color("1e2128")));
        _saveProgress.AddThemeStyleboxOverride("fill", Box(Accent, Accent));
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
