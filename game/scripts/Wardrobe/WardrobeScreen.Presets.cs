using System.Globalization;
using Godot;

public partial class WardrobeScreen
{
    private const int PresetRows = 10;
    private Action? _presetBack;

    internal event Action<int>? PresetCue;

    private void OpenPresetSave()
    {
        var panel = OpenPresetPanel("SaveCostume", out var close);
        AddArt(new Rect2(
            424,
            264,
            432,
            152), Texture("sp_01_00_00.tga"), panel);
        var name = new LineEdit
        {
            Name = "PresetName",
            AccessibilityName = "Costume name",
            Position = new Vector2(451, 318),
            Size = new Vector2(378, 34),
            MaxLength = 255,
            SelectAllOnFocus = false,
        };
        name.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        name.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        name.AddThemeColorOverride("font_color", new Color("#17233b"));
        name.AddThemeColorOverride("caret_color", new Color("#17233b"));
        panel.AddChild(name);
        var status = PresetLabel(
            panel,
            new Rect2(
                448,
                360,
                244,
                48),
            14,
            new Color("#19254a"));

        PresetButton(
            panel,
            "Cancel",
            712,
            360).Pressed += () => CancelPreset(close);
        PresetButton(
            panel,
            "Done",
            792,
            360).Pressed += Save;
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
                ClothingPresetFile.Save(
                    file,
                    CurrentRecord(),
                    (byte)Member.Gender,
                    overwrite);
                PresetCue?.Invoke(1);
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
        var panel = OpenPresetPanel("LoadCostume", out var close);
        AddArt(new Rect2(
            384,
            144,
            512,
            432), Texture("sp_01_02_00.tga"), panel);
        var rows = new (TextureButton Button, TextureRect Star, TextureRect Icon, Label Name, Label Date)[PresetRows];
        var presets = new List<ClothingPresetFile.Preset>();
        ClothingPresetFile.Preset? selected = null;
        bool sortByDate = true;
        bool ascending = false;
        var dateArrow = AddArt(new Rect2(
            816,
            168,
            24,
            24), null, panel);
        var delete = PresetButton(
            panel,
            "Delete",
            648,
            520);
        var cancel = PresetButton(
            panel,
            "Cancel",
            728,
            520);
        var done = PresetButton(
            panel,
            "Done",
            808,
            520);
        var status = PresetLabel(
            panel,
            new Rect2(
                392,
                520,
                250,
                48),
            14,
            new Color("#19254a"));
        var scroll = BuildPresetScroll(panel);
        panel.GuiInput += input =>
        {
            if (input is InputEventMouseButton { Pressed: true } mouse &&
                mouse.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown &&
                new Rect2(
                    392,
                    192,
                    472,
                    320).HasPoint(mouse.Position))
            {
                scroll.Value += mouse.ButtonIndex == MouseButton.WheelUp ? -1 : 1;
            }
        };
        AddButton(
            "SortName",
            new Rect2(
                424,
                168,
                256,
                24),
            () => Sort(false),
            panel);
        AddButton(
            "SortDate",
            new Rect2(
                680,
                168,
                184,
                24),
            () => Sort(true),
            panel);

        for (int index = 0; index < rows.Length; index++)
        {
            int rowIndex = index;
            var row = AddButton(
                $"PresetRow{index}",
                new Rect2(
                    392,
                    192 + index * 32,
                    472,
                    32),
                () =>
                {
                    selected = presets[(int)scroll.Value + rowIndex];
                    PresetCue?.Invoke(12);
                    Refresh();
                },
                panel);
            AddArt(new Rect2(
                32,
                0,
                440,
                32), Texture("sp_01_02_06.bmp"), row);
            var star = AddArt(new Rect2(
                32,
                0,
                440,
                32), Texture("sp_01_02_07.tga"), row);
            var icon = AddArt(new Rect2(
                0,
                0,
                32,
                32), null, row);
            var name = PresetLabel(
                row,
                new Rect2(
                    60,
                    0,
                    223,
                    32),
                18,
                new Color("#17233b"));
            var date = PresetLabel(
                row,
                new Rect2(
                    293,
                    0,
                    176,
                    32),
                16,
                new Color("#17233b"));
            rows[index] = (row, star, icon, name, date);
        }
        delete.Pressed += Delete;
        cancel.Pressed += () => CancelPreset(close);
        done.Pressed += Load;
        scroll.ValueChanged += _ => Refresh();
        Reload();
        cancel.GrabFocus();

        void Reload()
        {
            selected = null;
            try
            {
                presets = ClothingPresetFile.Catalog((byte)Member.Gender);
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
            PresetCue?.Invoke(12);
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
            scroll.Value = index < 0 ? 0 : Math.Clamp(scroll.Value, Math.Max(index - PresetRows + 1, 0), index);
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
                X = sortByDate ? 816 : 616
            };
            dateArrow.Texture = Texture(ascending ? "sp_01_02_08.tga" : "sp_01_02_09.tga");
            done.Disabled = delete.Disabled = selected is null;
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
                record = ClothingPresetFile.Read(preset.FileName, (byte)Member.Gender);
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
                    WardrobePatterns.Write(record, skirt, pattern with
                    {
                        Id = 0
                    });
                }
            }
            record.CopyTo(CurrentRecord());
            _page = styleIndex / StylesPerPage;
            _part = _patternPart = -1;
            close();
            RefreshOutfit();
            PresetCue?.Invoke(1);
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
                    PresetCue?.Invoke(1);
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
            Position = new Vector2(864, 192),
            Size = new Vector2(24, 296),
            Step = 1,
            CustomStep = 1,
            Page = PresetRows,
            FocusMode = FocusModeEnum.None,
        };
        scroll.AddThemeStyleboxOverride("scroll", new StyleBoxEmpty());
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
            new Rect2(
                864,
                168,
                24,
                24),
            () => scroll.Value--,
            panel)
            .TextureHover = Texture("sp_01_02_04.bmp");
        AddButton(
            "ScrollDown",
            new Rect2(
                864,
                488,
                24,
                24),
            () => scroll.Value++,
            panel)
            .TextureHover = Texture("sp_01_02_05.bmp");

        return scroll;
    }

    private Control OpenPresetPanel(string name, out Action close)
    {
        PresetCue?.Invoke(12);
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
        close = Close;
        _presetBack = () => CancelPreset(Close);

        return layer;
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
        AddArt(new Rect2(
            408,
            192,
            464,
            192), Texture(art), prompt);
        var yes = AddButton(
            "Yes",
            new Rect2(
                416,
                296,
                200,
                80),
            () => { Dismiss(); confirm(); },
            prompt);
        var no = AddButton(
            "No",
            new Rect2(
                672,
                296,
                200,
                80),
            () => CancelPreset(Dismiss),
            prompt);
        yes.TextureHover = yes.TextureFocused = Texture("sp_02_01_00.tga");
        no.TextureHover = no.TextureFocused = Texture("sp_02_01_01.tga");
        _presetBack = Dismiss;
        PresetCue?.Invoke(12);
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
                0.6f)
        };
        parent.AddChild(layer);
        layer.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        return layer;
    }

    private void CancelPreset(Action close)
    {
        PresetCue?.Invoke(2);
        close();
    }

    private TextureButton PresetButton(
        Control panel,
        string name,
        int x,
        int y)
    {
        var button = AddButton(
            name,
            new Rect2(
                x,
                y,
                48,
                48),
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
