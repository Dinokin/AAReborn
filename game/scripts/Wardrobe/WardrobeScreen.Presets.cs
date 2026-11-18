using System.Globalization;
using Godot;

public partial class WardrobeScreen
{
    private const int PresetStatusFontSize = 14;
    private const int PresetNameFontSize = 18;
    private const int PresetDateFontSize = 16;
    private const int SavePresetCancelX = 712;
    private const int SavePresetDoneX = 792;
    private const int SavePresetActionsY = 360;
    private const int LoadPresetDeleteX = 648;
    private const int LoadPresetCancelX = 728;
    private const int LoadPresetDoneX = 808;
    private const int LoadPresetActionsY = 520;
    private const int PresetListTop = 192;
    private const int PresetRowHeight = 32;
    private const int PresetListLeft = 392;
    private const int PresetListWidth = 472;
    private const int PresetDateArrowX = 816;
    private const int PresetNameArrowX = 616;
    private const float PresetBackdropOpacity = .6f;
    private static readonly Vector2 PresetNamePosition = new(451, 318);
    private static readonly Vector2 PresetNameSize = new(378, 34);
    private static readonly Vector2 PresetScrollbarPosition = new(864, 192);
    private static readonly Vector2 PresetScrollbarSize = new(24, 296);
    private static readonly Color PresetTextColor = new("#17233b");
    private static readonly Color PresetStatusColor = new("#19254a");
    private static readonly Rect2 SavePresetPanelBounds = new(
        424,
        264,
        432,
        152);
    private static readonly Rect2 SavePresetStatusBounds = new(
        448,
        360,
        244,
        48);
    private static readonly Rect2 LoadPresetPanelBounds = new(
        384,
        144,
        512,
        432);
    private static readonly Rect2 PresetDateArrowBounds = new(
        816,
        168,
        24,
        24);
    private static readonly Rect2 LoadPresetStatusBounds = new(
        392,
        520,
        250,
        48);
    private static readonly Rect2 PresetWheelBounds = new(
        392,
        192,
        472,
        320);
    private static readonly Rect2 PresetSortNameBounds = new(
        424,
        168,
        256,
        24);
    private static readonly Rect2 PresetSortDateBounds = new(
        680,
        168,
        184,
        24);
    private static readonly Rect2 PresetRowArtworkBounds = new(
        32,
        0,
        440,
        32);
    private static readonly Rect2 PresetRowIconBounds = new(
        0,
        0,
        32,
        32);
    private static readonly Rect2 PresetRowNameBounds = new(
        60,
        0,
        223,
        32);
    private static readonly Rect2 PresetRowDateBounds = new(
        293,
        0,
        176,
        32);
    private static readonly Rect2 PresetScrollUpBounds = new(
        864,
        168,
        24,
        24);
    private static readonly Rect2 PresetScrollDownBounds = new(
        864,
        488,
        24,
        24);
    private static readonly Rect2 ConfirmPresetBounds = new(
        408,
        192,
        464,
        192);
    private static readonly Rect2 ConfirmPresetYesBounds = new(
        416,
        296,
        200,
        80);
    private static readonly Rect2 ConfirmPresetNoBounds = new(
        672,
        296,
        200,
        80);
    private const int PresetRows = 10;
    private const int MaximumPresetNameLength = 255;
    private Action? _presetBack;

    internal event Action<MenuSound>? PresetCue;

    private void OpenPresetSave()
    {
        var opened = OpenPresetPanel("SaveCostume");
        var panel = opened.Layer;
        var close = opened.Close;
        global::Godot.Rect2 savePanelBounds = SavePresetPanelBounds;
        global::Godot.Texture2D? savePanelTexture = Texture("sp_01_00_00.tga");
        AddArt(savePanelBounds, savePanelTexture, panel);
        var name = new LineEdit
        {
            Name = "PresetName",
            AccessibilityName = "Costume name",
            Position = PresetNamePosition,
            Size = PresetNameSize,
            MaxLength = MaximumPresetNameLength,
            SelectAllOnFocus = false,
        };
        var normalStyle = new StyleBoxEmpty();
        name.AddThemeStyleboxOverride("normal", normalStyle);
        var focusStyle = new StyleBoxEmpty();
        name.AddThemeStyleboxOverride("focus", focusStyle);
        name.AddThemeColorOverride("font_color", PresetTextColor);
        name.AddThemeColorOverride("caret_color", PresetTextColor);
        panel.AddChild(name);
        var status = PresetLabel(
            panel,
            SavePresetStatusBounds,
            PresetStatusFontSize,
            PresetStatusColor);

        PresetButton(
            panel,
            "Cancel",
            SavePresetCancelX,
            SavePresetActionsY).Pressed += () => CancelPreset(
                close);
        PresetButton(
            panel,
            "Done",
            SavePresetDoneX,
            SavePresetActionsY).Pressed += Save;
        name.TextSubmitted += _ => Save();
        name.Edit();

        void Save()
        {
            string title = string.IsNullOrWhiteSpace(name.Text)
                ? DateTime.Now.ToString("yyyy_MM_dd_HH_mm_ss", CultureInfo.InvariantCulture)
                : name.Text;
            if (ClothingPresetFile.FileName(title) is not { } file)
            {
                status.Text = "Enter a valid costume name.";
                name.Edit();

                return;
            }

            try
            {
                if (ClothingPresetFile.Exists(file))
                {
                    ConfirmPreset(
                        panel,
                        "sp_02_00_02.tga",
                        name,
                        () => Write(file, overwrite: true));
                }
                else
                {
                    Write(file, overwrite: false);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                status.Text = "Could not check saved costumes.";
            }
        }

        void Write(string file, bool overwrite)
        {
            try
            {
                var wardrobeRecord = CurrentRecord();
                byte gender = (byte)Member.Gender;
                ClothingPresetFile.Save(
                    file,
                    wardrobeRecord,
                    gender,
                    overwrite);
                PresetCue?.Invoke(MenuSound.Confirm);
                close();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                status.Text = "Could not save the costume.";
                name.Edit();
            }
        }
    }

    private void OpenPresetLoad()
    {
        var opened = OpenPresetPanel("LoadCostume");
        var panel = opened.Layer;
        var close = opened.Close;
        global::Godot.Rect2 loadPanelBounds = LoadPresetPanelBounds;
        global::Godot.Texture2D? loadPanelTexture = Texture("sp_01_02_00.tga");
        AddArt(loadPanelBounds, loadPanelTexture, panel);
        var rows = new (TextureButton Button, TextureRect Star, TextureRect Icon, Label Name, Label Date)[PresetRows];
        var presets = new List<ClothingPresetFile.Preset>();
        ClothingPresetFile.Preset? selected = null;
        bool sortByDate = true;
        bool ascending = false;
        var dateArrow = AddArt(PresetDateArrowBounds, null, panel);
        var delete = PresetButton(
            panel,
            "Delete",
            LoadPresetDeleteX,
            LoadPresetActionsY);
        var cancel = PresetButton(
            panel,
            "Cancel",
            LoadPresetCancelX,
            LoadPresetActionsY);
        var done = PresetButton(
            panel,
            "Done",
            LoadPresetDoneX,
            LoadPresetActionsY);
        var status = PresetLabel(
            panel,
            LoadPresetStatusBounds,
            PresetStatusFontSize,
            PresetStatusColor);
        var scroll = BuildPresetScroll(panel);
        panel.GuiInput += input =>
        {
            if (input is InputEventMouseButton { Pressed: true } mouse &&
                mouse.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown &&
                PresetWheelBounds.HasPoint(mouse.Position))
            {
                scroll.Value += mouse.ButtonIndex == MouseButton.WheelUp ? -1 : 1;
            }
        };
        AddButton(
            "SortName",
            PresetSortNameBounds,
            () => Sort(false),
            panel);
        AddButton(
            "SortDate",
            PresetSortDateBounds,
            () => Sort(true),
            panel);

        for (int rowPosition = 0; rowPosition < rows.Length; rowPosition++)
        {
            int rowIndex = rowPosition;
            string rowNodeName = $"PresetRow{rowPosition}";
            float rowY = PresetListTop + rowPosition * PresetRowHeight;
            global::Godot.Rect2 rowBounds = new Rect2(
                PresetListLeft,
                rowY,
                PresetListWidth,
                PresetRowHeight);
            var rowButton = AddButton(
                rowNodeName,
                rowBounds,
                () =>
                {
                    selected = presets[(int)scroll.Value + rowIndex];
                    PresetCue?.Invoke(MenuSound.List);
                    Refresh();
                },
                panel);
            global::Godot.Rect2 rowArtBounds = PresetRowArtworkBounds;
            global::Godot.Texture2D? rowTexture = Texture("sp_01_02_06.bmp");
            AddArt(rowArtBounds, rowTexture, rowButton);
            global::Godot.Rect2 selectionBounds = PresetRowArtworkBounds;
            global::Godot.Texture2D? selectionTexture = Texture("sp_01_02_07.tga");
            var star = AddArt(selectionBounds, selectionTexture, rowButton);
            var icon = AddArt(PresetRowIconBounds, null, rowButton);
            var name = PresetLabel(
                rowButton,
                PresetRowNameBounds,
                PresetNameFontSize,
                PresetTextColor);
            var date = PresetLabel(
                rowButton,
                PresetRowDateBounds,
                PresetDateFontSize,
                PresetTextColor);
            rows[rowPosition] = (rowButton, star, icon, name, date);
        }
        delete.Pressed += Delete;
        cancel.Pressed += () => CancelPreset(
            close);
        done.Pressed += Load;
        scroll.ValueChanged += _ => Refresh();
        Reload();
        cancel.GrabFocus();

        void Reload()
        {
            selected = null;
            try
            {
                byte memberGender = (byte)Member.Gender;
                presets = ClothingPresetFile.Catalog(memberGender);
                status.Text = presets.Count == 0 ? "No compatible costumes found." : "";
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                presets.Clear();
                status.Text = "Could not list saved costumes.";
            }
            Order();
        }

        void Sort(bool byDate)
        {
            PresetCue?.Invoke(MenuSound.List);
            ascending = sortByDate == byDate ? !ascending : !byDate;
            sortByDate = byDate;
            Order();
        }

        void Order()
        {
            presets.Sort(
                (left, right) =>
            {
                int comparison = sortByDate ? left.ModifiedAt.CompareTo(right.ModifiedAt)
                    : StringComparer.CurrentCultureIgnoreCase.Compare(left.Name, right.Name);
                if (comparison == 0)
                {
                    comparison = string.CompareOrdinal(left.FileName, right.FileName);
                }

                return ascending ? comparison : -comparison;
            });
            scroll.MaxValue = Math.Max(PresetRows, presets.Count);
            int selectedPresetIndex = selected is null ? -1 : presets.IndexOf(selected);
            if (selectedPresetIndex < 0)
            {
                scroll.Value = 0;
            }
            else
            {
                double currentValue = scroll.Value;
                int minimumIndex = selectedPresetIndex - PresetRows + 1;
                int minimumScrollOffset = Math.Max(minimumIndex, 0);
                scroll.Value = Math.Clamp(currentValue, minimumScrollOffset, selectedPresetIndex);
            }
            Refresh();
        }

        void Refresh()
        {
            for (int rowIndex = 0; rowIndex < rows.Length; rowIndex++)
            {
                var rowControls = rows[rowIndex];
                int presetIndex = (int)scroll.Value + rowIndex;
                rowControls.Button.Visible = presetIndex < presets.Count;
                if (!rowControls.Button.Visible)
                {
                    continue;
                }

                var preset = presets[presetIndex];
                rowControls.Button.AccessibilityName = preset.Name;
                rowControls.Star.Visible = preset == selected;
                rowControls.Name.Text = preset.Name;
                rowControls.Date.Text = preset.ModifiedAt.ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture);
                var style = _styles.Find(
                    choice => choice.Style.Id == preset.Style);
                rowControls.Icon.Texture = style.Icon ?? (_styles.Count > 0 ? _styles[0].Icon : null);
            }
            dateArrow.Position = dateArrow.Position with
            {
                X = sortByDate ? PresetDateArrowX : PresetNameArrowX
            };
            string arrowArt = ascending ? "sp_01_02_08.tga" : "sp_01_02_09.tga";
            dateArrow.Texture = Texture(arrowArt);
            bool disabled = selected is null;
            delete.Disabled = disabled;
            done.Disabled = disabled;
            RefreshButtonArt(done);
            RefreshButtonArt(delete);
        }

        void Load()
        {
            if (selected is not { } preset)
            {
                return;
            }

            byte[]? presetRecord;
            try
            {
                string presetFileName = preset.FileName;
                byte memberGender = (byte)Member.Gender;
                presetRecord = ClothingPresetFile.Read(presetFileName, memberGender);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                presetRecord = null;
            }
            if (presetRecord is null)
            {
                Reload();
                status.Text = "Could not read the costume.";

                return;
            }

            int style = WardrobeFile.StyleId(presetRecord, 0);
            int styleIndex = _styles.FindIndex(
                choice => choice.Style.Id == style);
            if (styleIndex < 0)
            {
                status.Text = "This clothing style is unavailable.";

                return;
            }
            foreach (bool skirt in new[]
            {
                true,
                false
            })
            {
                var pattern = WardrobePatterns.Read(presetRecord, skirt);
                if (pattern.Id != 0 && !Assets.Instance.ClothingPatternIds(style, skirt).Contains(pattern.Id))
                {
                    var plain = pattern with
                    {
                        Id = 0
                    };
                    WardrobePatterns.Write(presetRecord, skirt, plain);
                }
            }
            var wardrobeRecord = CurrentRecord();
            presetRecord.CopyTo(wardrobeRecord);
            _page = styleIndex / StylesPerPage;
            _part = _patternPart = WardrobePart.None;
            close();
            RefreshOutfit();
            PresetCue?.Invoke(MenuSound.Confirm);
        }

        void Delete()
        {
            if (selected is not { } preset)
            {
                return;
            }

            ConfirmPreset(
                panel,
                "sp_02_00_03.tga",
                delete,
                () =>
            {
                try
                {
                    ClothingPresetFile.Delete(preset.FileName);
                    PresetCue?.Invoke(MenuSound.Confirm);
                    Reload();
                    cancel.GrabFocus();
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    status.Text = "Could not delete the costume.";
                }
            });
        }
    }

    private VScrollBar BuildPresetScroll(Control panel)
    {
        var scroll = new VScrollBar
        {
            Name = "ScrollBar",
            Position = PresetScrollbarPosition,
            Size = PresetScrollbarSize,
            Step = 1,
            CustomStep = 1,
            Page = PresetRows,
            FocusMode = FocusModeEnum.None,
        };
        var scrollStyle = new StyleBoxEmpty();
        scroll.AddThemeStyleboxOverride("scroll", scrollStyle);
        var grabber = new StyleBoxTexture
        {
            Texture = Texture("sp_01_02_03.tga")
        };
        foreach (string style in new[]
        {
            "grabber",
            "grabber_highlight",
            "grabber_pressed"
        })
        {
            scroll.AddThemeStyleboxOverride(style, grabber);
        }

        panel.AddChild(scroll);
        AddButton(
            "ScrollUp",
            PresetScrollUpBounds,
            () => scroll.Value--,
            panel)
            .TextureHover = Texture("sp_01_02_04.bmp");
        AddButton(
            "ScrollDown",
            PresetScrollDownBounds,
            () => scroll.Value++,
            panel)
            .TextureHover = Texture("sp_01_02_05.bmp");

        return scroll;
    }

    private readonly record struct PresetPanel(Control Layer, Action Close);

    private PresetPanel OpenPresetPanel(string name)
    {
        PresetCue?.Invoke(MenuSound.List);
        var focus = GetViewport().GuiGetFocusOwner();
        var controls = GetChildren()
            .OfType<Control>()
            .Select(
                control => (control, control.ProcessMode))
            .ToArray();
        foreach (var (control, _) in controls)
        {
            control.ProcessMode = ProcessModeEnum.Disabled;
        }

        var layer = AddPresetBackdrop(this, name);

        void Close()
        {
            layer.Hide();
            layer.QueueFree();
            _presetBack = null;
            foreach (var (control, previousProcessMode) in controls)
            {
                control.ProcessMode = previousProcessMode;
            }

            focus?.GrabFocus();
        }
        _presetBack = () => CancelPreset(
            Close);

        return new(
            layer,
            Close);
    }

    private void ConfirmPreset(
        Control panel,
        string art,
        Control focus,
        Action confirm)
    {
        var panelBack = _presetBack;
        var prompt = AddPresetBackdrop(this, "ConfirmCostume");
        panel.ProcessMode = ProcessModeEnum.Disabled;
        global::Godot.Rect2 confirmationBounds = ConfirmPresetBounds;
        global::Godot.Texture2D? confirmationTexture = Texture(art);
        AddArt(confirmationBounds, confirmationTexture, prompt);
        var yes = AddButton(
            "Yes",
            ConfirmPresetYesBounds,
            () =>
            {
                Dismiss();
                confirm();
            },
            prompt);
        var no = AddButton(
            "No",
            ConfirmPresetNoBounds,
            () => CancelPreset(
                Dismiss),
            prompt);
        var yesHighlight = Texture("sp_02_01_00.tga");
        yes.TextureFocused = yesHighlight;
        yes.TextureHover = yesHighlight;
        var noHighlight = Texture("sp_02_01_01.tga");
        no.TextureFocused = noHighlight;
        no.TextureHover = noHighlight;
        _presetBack = Dismiss;
        PresetCue?.Invoke(MenuSound.List);
        no.GrabFocus();

        void Dismiss()
        {
            prompt.Hide();
            prompt.QueueFree();
            panel.ProcessMode = ProcessModeEnum.Inherit;
            _presetBack = panelBack;
            if (focus is LineEdit name)
            {
                name.Edit();
            }
            else
            {
                focus.GrabFocus();
            }
        }
    }

    private static ColorRect AddPresetBackdrop(Control parent, string name)
    {
        var layer = new ColorRect
        {
            Name = name,
            Color = new Color(
                0,
                0,
                0.098f,
                PresetBackdropOpacity)
        };
        parent.AddChild(layer);
        layer.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        return layer;
    }

    private void CancelPreset(Action close)
    {
        PresetCue?.Invoke(MenuSound.Cancel);
        close();
    }

    private TextureButton PresetButton(
        Control panel,
        string name,
        int x,
        int y)
    {
        var bounds = new Rect2(
            x,
            y,
            FooterWardrobeButtonSize,
            FooterWardrobeButtonSize);
        var button = AddButton(
            name,
            bounds,
            null,
            panel);
        StyleButton(button);

        return button;
    }

    private static Label PresetLabel(
        Control parent,
        Rect2 rect,
        int fontSize,
        Color color)
    {
        var label = new Label
        {
            Position = rect.Position,
            Size = rect.Size,
            VerticalAlignment = VerticalAlignment.Center,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        label.AddThemeFontSizeOverride("font_size", fontSize);
        label.AddThemeColorOverride("font_color", color);
        parent.AddChild(label);

        return label;
    }
}
