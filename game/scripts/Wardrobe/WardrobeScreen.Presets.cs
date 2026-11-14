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
        global::Godot.Rect2 computedBounds = SavePresetPanelBounds;
        global::Godot.Texture2D? computedTexture = Texture("sp_01_00_00.tga");
        AddArt(computedBounds, computedTexture, panel);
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
                var record = CurrentRecord();
                byte gender = (byte)Member.Gender;
                ClothingPresetFile.Save(
                    file,
                    record,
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
        global::Godot.Rect2 computedBounds2 = LoadPresetPanelBounds;
        global::Godot.Texture2D? computedTexture2 = Texture("sp_01_02_00.tga");
        AddArt(computedBounds2, computedTexture2, panel);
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

        for (int index = 0; index < rows.Length; index++)
        {
            int rowIndex = index;
            string computedName = $"PresetRow{index}";
            float computedY4 = PresetListTop + index * PresetRowHeight;
            global::Godot.Rect2 computedBounds3 = new Rect2(
                PresetListLeft,
                computedY4,
                PresetListWidth,
                PresetRowHeight);
            var row = AddButton(
                computedName,
                computedBounds3,
                () =>
                {
                    selected = presets[(int)scroll.Value + rowIndex];
                    PresetCue?.Invoke(MenuSound.List);
                    Refresh();
                },
                panel);
            global::Godot.Rect2 computedBounds4 = PresetRowArtworkBounds;
            global::Godot.Texture2D? computedTexture3 = Texture("sp_01_02_06.bmp");
            AddArt(computedBounds4, computedTexture3, row);
            global::Godot.Rect2 computedBounds5 = PresetRowArtworkBounds;
            global::Godot.Texture2D? computedTexture4 = Texture("sp_01_02_07.tga");
            var star = AddArt(computedBounds5, computedTexture4, row);
            var icon = AddArt(PresetRowIconBounds, null, row);
            var name = PresetLabel(
                row,
                PresetRowNameBounds,
                PresetNameFontSize,
                PresetTextColor);
            var date = PresetLabel(
                row,
                PresetRowDateBounds,
                PresetDateFontSize,
                PresetTextColor);
            rows[index] = (row, star, icon, name, date);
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
                byte computedGender2 = (byte)Member.Gender;
                presets = ClothingPresetFile.Catalog(computedGender2);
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
            int index = selected is null ? -1 : presets.IndexOf(selected);
            if (index < 0)
            {
                scroll.Value = 0;
            }
            else
            {
                double currentValue = scroll.Value;
                int minimumIndex = index - PresetRows + 1;
                int minimum = Math.Max(minimumIndex, 0);
                scroll.Value = Math.Clamp(currentValue, minimum, index);
            }
            Refresh();
        }

        void Refresh()
        {
            for (int index = 0; index < rows.Length; index++)
            {
                var row = rows[index];
                int presetIndex = (int)scroll.Value + index;
                row.Button.Visible = presetIndex < presets.Count;
                if (!row.Button.Visible)
                {
                    continue;
                }

                var preset = presets[presetIndex];
                row.Button.AccessibilityName = preset.Name;
                row.Star.Visible = preset == selected;
                row.Name.Text = preset.Name;
                row.Date.Text = preset.ModifiedAt.ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture);
                var style = _styles.Find(
                    choice => choice.Style.Id == preset.Style);
                row.Icon.Texture = style.Icon ?? (_styles.Count > 0 ? _styles[0].Icon : null);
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

            byte[]? record;
            try
            {
                string computedFile5 = preset.FileName;
                byte computedGender3 = (byte)Member.Gender;
                record = ClothingPresetFile.Read(computedFile5, computedGender3);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                record = null;
            }
            if (record is null)
            {
                Reload();
                status.Text = "Could not read the costume.";

                return;
            }

            int style = WardrobeFile.StyleId(record, 0);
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
                var pattern = WardrobePatterns.Read(record, skirt);
                if (pattern.Id != 0 && !Assets.Instance.ClothingPatternIds(style, skirt).Contains(pattern.Id))
                {
                    var plain = pattern with
                    {
                        Id = 0
                    };
                    WardrobePatterns.Write(record, skirt, plain);
                }
            }
            var target = CurrentRecord();
            record.CopyTo(target);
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
            foreach (var (control, mode) in controls)
            {
                control.ProcessMode = mode;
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
        global::Godot.Rect2 computedBounds6 = ConfirmPresetBounds;
        global::Godot.Texture2D? computedTexture5 = Texture(art);
        AddArt(computedBounds6, computedTexture5, prompt);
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
        int size,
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
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        parent.AddChild(label);

        return label;
    }
}
