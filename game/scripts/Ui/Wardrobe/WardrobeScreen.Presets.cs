using System.Globalization;
using AAReborn.Characters.Appearance;
using AAReborn.Content.Original;
using AAReborn.Formats.AA2U;
using AAReborn.Storage.Presets;
using Godot;

namespace AAReborn.Ui.Wardrobe;

public partial class WardrobeScreen
{
    private const int CompactWidth = 368;
    private const int ChoiceHeight = 40;
    private const int RowGap = 4;
    private const int MaxRows = 6;
    private ColorRect? _modal;
    private Control? _previousFocus;

    private Action? _revert;

    private void BeginModal(bool inEditor, Color shade)
    {
        if (_modal is not null)
            Dismiss();

        _previousFocus = GetViewport().GuiGetFocusOwner();
        _previousFocus?.ReleaseFocus();
        Node? activeStage = inEditor ? _preview.GetParent() : null;

        foreach (Node node in GetChildren())
        {
            if (node != activeStage)
                node.ProcessMode = ProcessModeEnum.Disabled;
        }

        _modal = new ColorRect
        {
            Name = "Modal",
            Color = shade
        };

        _modal.GuiInput += CloseOutside;
        AddChild(_modal);
        _modal.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        PresetCue?.Invoke(MenuSound.List);
    }

    private Panel Dialog(string title, int height, bool inEditor = false, int width = 500)
    {
        BeginModal(inEditor, inEditor ? Colors.Transparent : new Color("041433ab"));
        Rect2 bounds = inEditor ? new Rect2(PanelLeft, PanelTop, PanelWidth, PanelHeight) : new Rect2((1280 - width) / 2, (720 - height) / 2, width, height);
        Panel panel = Card(_modal!, title, bounds);
        UiLayout.Anchor(panel, inEditor ? LayoutPreset.CenterRight : LayoutPreset.Center);
        panel.Name = "Dialog";
        panel.MouseFilter = MouseFilterEnum.Stop;
        Button cancel = Command(panel, "Cancel", TextFor("common.cancel", "Cancel"), width <= CompactWidth ? new Rect2(16, height - 54, 106, ChoiceHeight) : new Rect2(24, height - 64, 168, 46));
        cancel.Pressed += Dismiss;
        cancel.GrabFocus(true);

        if (inEditor)
        {
            _editor.Hide();
            Command(panel, "Done", TextFor("common.done", "Done"), new Rect2(PanelWidth - 192, height - 64, 168, 46)).Pressed += Accept;
        }

        return panel;

        void Accept()
        {
            _revert = null;
            Dismiss();
        }
    }

    private void CloseOutside(InputEvent input)
    {
        if (input is not (InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } or InputEventScreenTouch { Pressed: true, LongPress: false }))
            return;

        _modal!.AcceptEvent();
        Dismiss();
    }

    private void Dismiss()
    {
        _revert?.Invoke();
        _revert = null;
        _editor.Show();
        bool patterns = _modal!.HasNode("Dialog/PatternGrid");
        RemoveChild(_modal);
        _modal.QueueFree();
        _modal = null;

        foreach (Node node in GetChildren())
            node.ProcessMode = ProcessModeEnum.Inherit;

        _previousFocus?.GrabFocus(true);
        _previousFocus = null;

        if (patterns)
        {
            int offset = _scroll.ScrollVertical;
            RefreshPage();
            _scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, offset);
        }
    }

    public override void _Input(InputEvent input)
    {
        if (_modal is null || !input.IsActionPressed("ui_cancel"))
            return;

        GetViewport().SetInputAsHandled();
        Dismiss();
    }

    private static int ListHeight(int count) => Math.Min(count, MaxRows) * (ChoiceHeight + RowGap) - RowGap;

    private VBoxContainer ChoiceList(string title, int count)
    {
        int height = ListHeight(count);
        Panel panel = Dialog(title, height + 132, width: CompactWidth);

        return AddList(panel, new Rect2(16, 66, CompactWidth - 32, height));
    }

    private static VBoxContainer AddList(Panel panel, Rect2 bounds)
    {
        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true
        };

        Place(panel, scroll, bounds);

        var list = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        list.AddThemeConstantOverride("separation", RowGap);
        scroll.AddChild(list);

        return list;
    }

    private static Button ListButton(VBoxContainer list, string title, bool selected)
    {
        var button = new Button
        {
            MouseFilter = MouseFilterEnum.Pass,
            Text = title,
            ToggleMode = true,
            ButtonPressed = selected,
            ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            CustomMinimumSize = new Vector2(0, ChoiceHeight)
        };

        list.AddChild(button);

        if (selected)
            button.GrabFocus(true);

        return button;
    }

    private VBoxContainer Dropdown(Button trigger, int count)
    {
        BeginModal(false, Colors.Transparent);

        var panel = new Panel
        {
            Name = "Dropdown",
            MouseFilter = MouseFilterEnum.Stop
        };

        StyleBoxFlat paper = Box(new Color("f4f9ff"), 11, Edge);
        paper.ShadowColor = new Color("081f48aa");
        paper.ShadowSize = 10;
        panel.AddThemeStyleboxOverride("panel", paper);

        const int padding = 6;
        int height = ListHeight(count);
        int panelHeight = height + padding * 2;
        Vector2 origin = trigger.GlobalPosition - _modal!.GlobalPosition;
        float top = origin.Y + trigger.Size.Y + RowGap;

        if (top + panelHeight > _modal.Size.Y)
            top = origin.Y - RowGap - panelHeight;

        Place(_modal, panel, new Rect2(origin.X, top, trigger.Size.X, panelHeight));

        return AddList(panel, new Rect2(padding, padding, panel.Size.X - padding * 2, height));
    }

    private void ChooseStyle()
    {
        VBoxContainer list = Dropdown(_style, _looks.Count);

        for (var index = 0; index < _looks.Count; index++)
        {
            int selected = index;
            ListButton(list, _looks[index].Name, index == _look).Pressed += Select;

            void Select()
            {
                Dismiss();

                if (_look != selected)
                    SelectLook(selected);
            }
        }
    }

    private void NameDialog(string title, int limit, Action<string, Label> submit)
    {
        Panel panel = Dialog(title, 192, width: CompactWidth);
        LineEdit field = Field(panel, title, new Rect2(16, 64, CompactWidth - 32, 42), limit);
        field.Name = "Name";
        Label error = Caption(panel, "", new Rect2(16, 106, CompactWidth - 32, 30));
        error.AddThemeColorOverride("font_color", Colors.DarkRed);
        Command(panel, "Done", title, new Rect2(200, 138, 152, ChoiceHeight)).Pressed += Accept;
        field.TextSubmitted += _ => Accept();
        field.GrabFocus();
        field.Edit();

        void Accept()
        {
            submit(field.Text.Trim(), error);
        }
    }

    private void CopyOutfit()
    {
        VBoxContainer list = ChoiceList(W("copyTo", "Copy outfit to"), _slots.Length - 1);

        foreach (WardrobeSlot destination in Enum.GetValues<WardrobeSlot>())
        {
            if (destination == _useCase)
                continue;

            ListButton(list, $"{SlotName(_useCase)}  →  {SlotName(destination)}", false).Pressed += Copy;

            void Copy()
            {
                Outfits[(int)destination] = CurrentOutfit;
                Dismiss();
                SelectSlot(destination);
            }
        }
    }

    private void Confirm(string title, string message, Action action)
    {
        Panel panel = Dialog(title, 244);
        Label label = Caption(panel, message, new Rect2(24, 64, 452, 105), 19);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.HorizontalAlignment = HorizontalAlignment.Center;
        Command(panel, "Done", TextFor("common.confirm", "Confirm"), new Rect2(294, 180, 182, 46)).Pressed += Accept;

        void Accept()
        {
            Dismiss();
            action();
        }
    }

    private void ConfirmAll()
    {
        Confirm(W("all", "Apply to all"), W("allPrompt", "Replace all four default outfits for everyone of the same gender?"), ApplyAll);
    }

    private void ApplyAll()
    {
        Apply(true);
    }

    private void ApplySingle()
    {
        Apply(false);
    }

    private void Apply(bool all)
    {
        try
        {
            Applied?.Invoke(AauCardMetadata.ApplyWardrobes(Member, _looks), all);
        }
        catch (InvalidDataException)
        {
            Message(W("unsupported", "This card’s styles could not be saved."));
        }
    }

    private void Message(string message)
    {
        Panel panel = Dialog(TextFor("roster.wardrobe", "Wardrobe"), 178, width: CompactWidth);
        Caption(panel, message, new Rect2(16, 56, CompactWidth - 32, 66)).AutowrapMode = TextServer.AutowrapMode.WordSmart;
        panel.GetNode<Button>("Cancel").Text = TextFor("common.close", "Close");
    }

    private void OpenPresetSave()
    {
        NameDialog(W("save", "Save preset"), 249, Save);

        void Save(string name, Label error)
        {
            if (name.Length == 0)
                name = DateTime.Now.ToString("yyyy_MM_dd_HH_mm_ss", CultureInfo.InvariantCulture);

            if (ClothingPresetFile.FileName(name) is not { } file)
            {
                error.Text = W("invalid", "Enter a valid preset name.");

                return;
            }

            try
            {
                if (ClothingPresetFile.Exists(file))
                {
                    Confirm(W("overwrite", "Overwrite preset?"), name, () => Write(true));
                }
                else
                {
                    Dismiss();
                    Write(false);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Message(W("checkFailed", "Could not check saved presets."));
            }

            void Write(bool overwrite)
            {
                try
                {
                    ClothingPresetFile.Save(file, CurrentOutfit, (byte)_gender, overwrite);
                    PresetCue?.Invoke(MenuSound.Confirm);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    Message(W("saveFailed", "Could not save the preset."));
                }
            }
        }
    }

    private void OpenPresetLoad()
    {
        List<ClothingPresetFile.Preset> presets;

        try
        {
            presets = ClothingPresetFile.Catalog((byte)_gender);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Message(W("listFailed", "Could not list saved presets."));

            return;
        }

        ShowPresets(presets);
    }

    internal static WardrobeOutfit? ReadCompatiblePreset(string file, int gender, List<OriginalWardrobeCatalog.Style> styles)
    {
        WardrobeOutfit? outfit = ClothingPresetFile.Read(file, (byte)gender);

        if (outfit is null || !styles.Exists(style => style.Id == outfit.Style))
            return null;

        return WardrobePatterns.MatchAvailablePatterns(outfit.ApplyPresetCompatibility(gender));
    }

    private void ShowPresets(List<ClothingPresetFile.Preset> presets)
    {
        if (presets.Count == 0)
        {
            Message(W("empty", "No saved presets for this character."));

            return;
        }

        VBoxContainer list = ChoiceList(W("load", "Load preset"), presets.Count);
        Panel panel = _modal!.GetNode<Panel>("Dialog");
        Button sort = Command(panel, "Sort", W("date", "Date"), new Rect2(131, panel.Size.Y - 54, 106, ChoiceHeight));
        Button delete = Command(panel, "Delete", W("delete", "Delete"), new Rect2(246, panel.Size.Y - 54, 106, ChoiceHeight));
        sort.ToggleMode = true;
        delete.ToggleMode = true;
        var rows = new Dictionary<string, Button>(presets.Count, StringComparer.Ordinal);
        sort.Pressed += Populate;
        Populate();

        void Populate()
        {
            sort.Text = sort.ButtonPressed ? W("name", "Name") : W("date", "Date");

            if (sort.ButtonPressed)
                presets.Sort(static (left, right) => StringComparer.OrdinalIgnoreCase.Compare(left.Name, right.Name));
            else
                presets.Sort(static (left, right) => right.ModifiedAt.CompareTo(left.ModifiedAt));

            for (var index = 0; index < presets.Count; index++)
            {
                ClothingPresetFile.Preset preset = presets[index];

                if (rows.TryGetValue(preset.FileName, out Button? row))
                {
                    list.MoveChild(row, index);

                    continue;
                }

                row = ListButton(list, $"{preset.Name}    {preset.ModifiedAt:d}", false);
                rows.Add(preset.FileName, row);
                row.Pressed += Select;

                void Select()
                {
                    if (delete.ButtonPressed)
                        Confirm(W("deletePrompt", "Delete preset?"), preset.Name, Delete);
                    else
                        Load();

                    void Delete()
                    {
                        try
                        {
                            ClothingPresetFile.Delete(preset.FileName);
                            presets.Remove(preset);
                            ShowPresets(presets);
                        }
                        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                        {
                            Message(W("deleteFailed", "Could not delete the preset."));
                        }
                    }

                    void Load()
                    {
                        try
                        {
                            WardrobeOutfit? outfit = ReadCompatiblePreset(preset.FileName, _gender, _catalog);

                            if (outfit is null)
                            {
                                Message(W("unavailable", "This outfit is unavailable."));

                                return;
                            }

                            CurrentOutfit = outfit;
                            Dismiss();
                            RefreshOutfit();
                            PresetCue?.Invoke(MenuSound.Confirm);
                        }
                        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                        {
                            Message(W("loadFailed", "Could not load the preset."));
                        }
                    }
                }
            }
        }
    }
}