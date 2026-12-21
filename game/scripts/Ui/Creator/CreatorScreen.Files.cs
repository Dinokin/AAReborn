using AAReborn.Characters.Creator;
using AAReborn.Characters.Creator.Rendering;
using AAReborn.Storage.Cards;
using Godot;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private const float SaveProgressMaximum = 100;
    internal const float ModalOverlayOpacity = .35f;
    internal const int ModalOverlayZIndex = 100;
    private const int SavePanelHalfWidth = 210;
    private const int SavePanelHalfHeight = 62;
    private const int SaveContentSeparation = 12;
    private const int SavePercentageOutlineSize = 3;
    private static readonly Vector2I PhotoPromptSize = new(320, 0);
    private static readonly Vector2I NewCharacterDialogSize = new(200, 48);
    private static readonly Vector2 SaveProgressMinimumSize = new(380, 22);
    private readonly List<(BaseButton Button, bool Disabled)> _saveButtonStates = [];
    private CardSheet? _cardSheet;
    private ColorRect? _saveOverlay;
    private ProgressBar? _saveProgress;
    private Label? _saveStage;
    private bool _saving;

    private void OpenNew()
    {
        CardSheet sheet = OpenCardSheet("New character", NewCharacterDialogSize, null);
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
                var newDocument = CreatorDocument.New(gender);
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
            CustomMinimumSize = new Vector2(0, CreatorControlHeight)
        };

        var female = new Button
        {
            Text = "Female",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            CustomMinimumSize = new Vector2(0, CreatorControlHeight)
        };

        choices.AddChild(male);
        choices.AddChild(female);
        male.Pressed += () => Create(0);
        female.Pressed += () => Create(1);
    }

    private void OpenCards()
    {
        CharacterCardBrowser.Open((title, size) => OpenCardSheet(title, size), card => LoadCard(card.Path), Browse);

        void Browse(CardSheet sheet)
        {
            FileDialog dialog = CharacterCardBrowser.CreateFileDialog(sheet.Content, "Open character card", ["*.png ; Character cards"], FileDialog.FileModeEnum.OpenFile);

            if (!OperatingSystem.IsAndroid())
                dialog.CurrentDir = CharacterCards.SaveDirectory;

            CharacterCardBrowser.ShowFileDialog(dialog, OpenFile);

            void OpenFile(string path)
            {
                try
                {
                    LoadCard(path);
                    sheet.Close();
                }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
                {
                    sheet.ShowError(error.Message);
                }
            }
        }

        void LoadCard(string path)
        {
            LoadDocument(CreatorCardFile.LoadForEditor(path), path);
        }
    }

    internal static Button DialogAction(CardSheet sheet, string label)
    {
        var button = new Button
        {
            Text = label,
            CustomMinimumSize = new Vector2(0, CreatorControlHeight)
        };

        button.ThemeTypeVariation = AccentButtonTheme;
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

    internal static StyleBoxFlat DialogPanel()
    {
        StyleBoxFlat panel = Chrome();
        panel.SetContentMarginAll(InspectorPadding);

        return panel;
    }

    private CardSheet OpenCardSheet(string title, Vector2I minimumSize, string? dismissText = "Cancel", bool photoPrompt = false)
    {
        Control? popover = _creatorPopover;
        _cardSheet = CharacterCardBrowser.OpenSheet(this, new CharacterCardBrowser.SheetOptions(title, minimumSize, dismissText, photoPrompt), ClosedSheet);

        if (popover is not null)
            popover.FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;

        return _cardSheet;

        void ClosedSheet()
        {
            if (popover is not null && IsInstanceValid(popover) && popover == _creatorPopover)
                popover.FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Enabled;

            _cardSheet = null;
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
            CreatorDocument document = Document.Clone();
            CreatorCardRenderer.Images sourceImages = await CreatorCardRenderer.PrepareForSave(this, document, new CreatorCardRenderer.RenderOptions(_useCase, _automaticPreviews), UpdateSaveProgress);

            if (!IsInstanceValid(this) || !IsInsideTree())
                return;

            string savedPath = CreatorCardFile.SaveFromEditor(document, _savePath, asNew);
            UpdateSaveProgress(SaveProgressMaximum, "Card saved");

            // Change the document only after a successful atomic write.
            _history.Change(d =>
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
                    _photoSteps[_photoStep] = _photoSteps[_photoStep] with
                    {
                        Cover = Document.Cover,
                        Portrait = Document.Portrait
                    };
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

    private void BeginSaveProgress()
    {
        GetViewport().GuiReleaseFocus();
        _voicePreview.Stop();
        _saveButtonStates.Clear();

        foreach (BaseButton button in FindChildren("*", "BaseButton", true, false).OfType<BaseButton>())
        {
            _saveButtonStates.Add((button, button.Disabled));
            button.Disabled = true;
        }

        _saveOverlay = new ColorRect
        {
            Name = "SaveProgressOverlay",
            Color = new Color(0, 0, 0, ModalOverlayOpacity),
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
        Text(content, "Saving character", TitleFontSize);
        _saveStage = Text(content, "Preparing character card…");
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
        StyleBox backgroundStyle = Box(SectionBody);
        backgroundProgress.AddThemeStyleboxOverride(backgroundStyleName, backgroundStyle);
        ProgressBar fillProgress = _saveProgress;
        StringName fillStyleName = "fill";
        StyleBox fillStyle = Box(Accent, Accent);
        fillProgress.AddThemeStyleboxOverride(fillStyleName, fillStyle);
        _saveProgress.AddThemeColorOverride("font_color", Ink);
        _saveProgress.AddThemeColorOverride("font_outline_color", InkOnAccent);
        _saveProgress.AddThemeConstantOverride("outline_size", SavePercentageOutlineSize);
        content.AddChild(_saveProgress);
    }

    private void UpdateSaveProgress(float percent, string stageText)
    {
        if (_saveProgress is null || !IsInstanceValid(_saveProgress))
            return;

        _saveProgress.Value = percent;
        _saveStage!.Text = stageText;
    }

    private void EndSaveProgress()
    {
        foreach ((BaseButton button, bool disabled) in _saveButtonStates)
        {
            if (IsInstanceValid(button))
                button.Disabled = disabled;
        }

        _saveButtonStates.Clear();

        if (_saveOverlay is not null && IsInstanceValid(_saveOverlay))
            _saveOverlay.QueueFree();

        _saveOverlay = null;
        _saveProgress = null;
        _saveStage = null;

        if (IsInsideTree())
            RefreshHistory();
    }
}