using System.Globalization;
using AAReborn.Gameplay.Campus;
using AAReborn.Rendering.Poser;
using Godot;
using AAReborn.Settings;

namespace AAReborn.Ui.Menus;

public partial class SettingsScreen
{
    private const string AdditionalBoardArt = "sp_16_03_00.bmp";
    private const string SoundBoardArt = "sp_16_01_00.bmp";
    private const int SaveSettingsTitleFontSize = 30;
    private const int SaveSettingsFontSize = 20;
    private const int SavePeriodsTop = 212;
    private const int SaveLabelLeft = 110;
    private const int EncounterAiLabelLeft = 664;
    private const int SaveColumnWidth = 502;
    private const int SaveHalfColumnWidth = SaveColumnWidth / 2;
    private const int SaveRowHeight = 56;
    private const int SaveOptionsHeadingHeight = 36;
    private const int SaveCheckboxRightInset = 42;
    private const int SaveDividerOffset = 40;
    private const int SaveNumberLeft = 156;
    private const int SaveTrailingNumberLeft = 426;
    private const int SaveResolutionPickerLeft = 123;
    private const int SaveResolutionPickerWidth = 180;
    private const int SaveFramerateLeft = 318;
    private const int SaveAntialiasingPickerLeft = 120;
    private const int SaveAntialiasingPickerWidth = 123;
    private const int SaveShadowPickerLeft = 169;
    private const int SaveReflectionPickerLeft = 184;
    private const int SaveQualityPickerWidth = SaveHalfColumnWidth - SaveShadowPickerLeft;
    private const int SaveQualityLabelFontSize = 18;
    private const int SavePanelBorder = 10;
    private const int SaveFocusWidth = 2;
    private const int SaveLabelOutline = 1;
    private const int SaveLabelShadowOffset = 1;
    private const int SaveLabelTopOffset = 2;
    private const int SavePickerFrameBorder = 4;
    private const int SavePickerHorizontalPadding = 8;
    private const int SavePickerVerticalPadding = 2;
    private const int SavePickerMenuItemGap = 6;
    private const float SaveDisabledAlpha = 0.55f;
    private static readonly Rect2 SaveHeadingBackground = new(566, 98, 462, 40);
    private static readonly Rect2 SaveHeadingCover = new(97, 98, 462, 40);
    private static readonly Rect2 SaveHeadingBounds = new(111, 100, 400, 40);
    private static readonly Rect2 SaveUpperPanelBounds = new(78, 180, 1124, 96);
    private static readonly Rect2 SaveUpperPanelStrip = new(614, 180, 40, 96);
    private static readonly Rect2 SaveLowerPanelBounds = new(78, 276, 1124, 324);
    private static readonly Rect2 SavePickerPanelArt = new(63, 265, 1155, 343);
    private static readonly Rect2 SaveDividerSource = new(107, 225, 502, 3);
    private static readonly Rect2 SaveCheckboxSource = new(403, 201, 18, 18);
    private static readonly Rect2 SaveCheckboxOutline = new(3, 10, 18, 18);
    private static readonly Vector2 SaveLabelSize = new(250, 32);
    private static readonly Color SaveLabelOutlineColor = new(0, 0, 0, 0.15f);
    private static readonly Color SaveLabelShadow = new(0, 0, 0, 0.78f);
    private static readonly Color SaveFieldOutlineColor = new(0, 0, 0, 0.55f);
    private static readonly Color SaveFocusColor = new("#c4efff");
    private static readonly Color SavePickerHover = new("#527b43");
    private static readonly Color SavePickerDisabledText = new("#ced8cc");
    private static readonly Vector2I[] CommonResolutions =
    [
        GameSettings.MinimumResolution, new(1366, 768), new(1600, 900), new(1920, 1080),
        new(1920, 1200), new(2560, 1080), new(2560, 1440), new(2560, 1600),
        new(3440, 1440), new(3840, 2160),
    ];

    private void BuildExtendedSave(Control page, bool desktopResolution)
    {
        AddSprite(page, SaveHeadingCover, SaveArtRegion(AdditionalBoardArt, SaveHeadingBackground));
        AddSavePanel(page);

        var focusStyle = new StyleBoxFlat { DrawCenter = false, BorderColor = SaveFocusColor };
        focusStyle.SetBorderWidthAll(SaveFocusWidth);
        var divider = SaveArtRegion(AdditionalBoardArt, SaveDividerSource);
        var checkboxFrame = SaveArtRegion(AdditionalBoardArt, SaveCheckboxSource);
        var pageTheme = BuildExtendedSaveTheme(SaveArtRegion(SoundBoardArt, SavePickerPanelArt), checkboxFrame, focusStyle);
        const string settingsFontFamily = "Gill Sans MT";
        var settingsFont = new SystemFont { FontNames = [settingsFontFamily] };
        if (settingsFont.GetFontName() == settingsFontFamily)
        {
            settingsFont.Fallbacks = [page.GetThemeFont("font")];
            pageTheme.DefaultFont = settingsFont;
        }
        page.Theme = pageTheme;
        AddSaveLabel(page, "ADDITIONAL FUNCTIONS 4", SaveHeadingBounds, SaveSettingsTitleFontSize).Material = new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://game/shaders/settings_heading.gdshader"),
        };

        var left = AddExtendedColumn(page, SaveLabelLeft);
        var right = AddExtendedColumn(page, EncounterAiLabelLeft);
        var resolutionRow = AddRow(left);
        var resolutionCell = AddSettingsCell(resolutionRow, 0, SaveFramerateLeft);
        BuildResolutionPicker(resolutionCell, desktopResolution ? AddRow(left) : null);
        var framerateCell = AddSettingsCell(resolutionRow, SaveFramerateLeft, SaveColumnWidth - SaveFramerateLeft);
        AddSaveNumber(framerateCell, GameSettings.FramerateKey, "Framerate", SaveTrailingNumberLeft - SaveFramerateLeft);

        var toggleRow = AddRow(left);
        var fullscreenCell = AddSettingsCell(toggleRow, 0);
        var fullscreen = AddOption(fullscreenCell, "additional", GameSettings.FullscreenKey, "Fullscreen");
        AddOption(AddSettingsCell(toggleRow, SaveHalfColumnWidth), "additional", GameSettings.VSyncKey, "VSync");
        if (!desktopResolution)
        {
            fullscreen.Disabled = true;
            fullscreen.FocusMode = FocusModeEnum.None;
            var disabledColor = new Color(1, 1, 1, SaveDisabledAlpha);
            resolutionCell.Modulate = disabledColor;
            fullscreenCell.Modulate = disabledColor;
        }

        var qualityRow = AddRow(left);
        BuildAntialiasingPicker(AddSettingsCell(qualityRow, 0));
        BuildShadowResolutionPicker(AddSettingsCell(qualityRow, SaveHalfColumnWidth));

        var autosaveHeading = AddRow(left, SaveOptionsHeadingHeight);
        AddSaveLabel(autosaveHeading, "Autosave", new Rect2(Vector2.Zero, SaveLabelSize), SaveSettingsFontSize);
        var firstAutosaveRow = AddRow(left);
        AddAutosave(AddSettingsCell(firstAutosaveRow, 0), CampusPeriod.Lunch, "Lunch");
        AddAutosave(AddSettingsCell(firstAutosaveRow, SaveHalfColumnWidth), CampusPeriod.BeforeClubs, "Before Clubs");
        var secondAutosaveRow = AddRow(left);
        AddAutosave(AddSettingsCell(secondAutosaveRow, 0), CampusPeriod.Evening, "Evening");
        AddAutosave(AddSettingsCell(secondAutosaveRow, SaveHalfColumnWidth), CampusPeriod.Home, "Home");

        var aiRow = AddRow(right);
        var master = AddOption(AddSettingsCell(aiRow, 0), EncounterAiOptions.Group, EncounterAiOptions.MasterKey, "H AI");
        var evilLovers = AddOption(AddSettingsCell(aiRow, SaveHalfColumnWidth), EncounterAiOptions.Group, EncounterAiOptions.EvilLoversKey, "Evil Lover");
        AddOption(AddSettingsCell(AddRow(right), 0), "additional", GameSettings.SubtitlesEnabledKey, "Subtitles");
        BuildReflectionResolutionPicker(AddRow(right));
        AddSaveNumber(AddRow(right), GameSettings.AssetCacheSizeKey, "Asset cache size (MiB)", SaveTrailingNumberLeft);
        Bind(EncounterAiOptions.Group, EncounterAiOptions.MasterKey, UpdateEvilLoversAvailability);

        Control AddRow(VBoxContainer column, int height = SaveRowHeight)
        {
            var row = new Control { CustomMinimumSize = new Vector2(SaveColumnWidth, height), MouseFilter = MouseFilterEnum.Ignore };
            column.AddChild(row);
            if (height == SaveRowHeight)
                AddSprite(row, new Rect2(new Vector2(0, SaveDividerOffset), SaveDividerSource.Size), divider);

            return row;
        }

        void AddAutosave(Control row, CampusPeriod period, string label)
        {
            AddOption(row, ExtendedSaveOptions.Group, ExtendedSaveOptions.AutosavePeriodSetting(period), label);
        }

        Button AddOption(Control cell, string group, string key, string label)
        {
            AddSaveLabel(cell, label, new Rect2(0, SaveLabelTopOffset, cell.Size.X, SaveLabelSize.Y), SaveSettingsFontSize);
            var button = AddCheckbox(cell, group, key, label, new Vector2(cell.Size.X - SaveCheckboxRightInset, 0));
            var box = AddSprite(button, SaveCheckboxOutline, checkboxFrame);
            button.MoveChild(box, 0);
            button.AddThemeStyleboxOverride("focus", focusStyle);

            return button;
        }

        void UpdateEvilLoversAvailability()
        {
            bool enabled = _settings.GetValue(EncounterAiOptions.Group, EncounterAiOptions.MasterKey).AsBool();
            if (!enabled && evilLovers.HasFocus())
                master.GrabFocus();

            evilLovers.Disabled = !enabled;
            evilLovers.FocusMode = enabled ? FocusModeEnum.All : FocusModeEnum.None;
            evilLovers.Modulate = enabled ? Colors.White : new Color(1, 1, 1, SaveDisabledAlpha);
        }
    }

    private static VBoxContainer AddExtendedColumn(Control page, int left)
    {
        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 0);
        Place(page, column, new Rect2(left, SavePeriodsTop, SaveColumnWidth, 0));

        return column;
    }

    private static Control AddSettingsCell(Control row, int left, int width = SaveHalfColumnWidth)
    {
        var cell = new Control { MouseFilter = MouseFilterEnum.Ignore };
        Place(row, cell, new Rect2(left, 0, width, SaveRowHeight));

        return cell;
    }

    private void BuildResolutionPicker(Control cell, Control? customRow)
    {
        const string resolutionLabel = "Resolution";
        AddSaveLabel(cell, resolutionLabel, new Rect2(0, SaveLabelTopOffset, SaveResolutionPickerLeft, SaveLabelSize.Y), SaveSettingsFontSize);
        var picker = AddDisplayPicker(cell, "resolution", resolutionLabel, new Rect2(SaveResolutionPickerLeft, 0, SaveResolutionPickerWidth, SettingsCheckboxSize.Y));
        if (customRow is null)
        {
            picker.AddItem("Automatic");
            picker.Select(0);
            picker.Disabled = true;
            picker.FocusMode = FocusModeEnum.None;

            return;
        }

        var screen = DisplayServer.ScreenGetSize().Max(GameSettings.MinimumResolution);
        List<Vector2I> resolutions = new(CommonResolutions.Length + 1);
        foreach (var size in CommonResolutions)
        {
            if (size.X <= screen.X && size.Y <= screen.Y)
                resolutions.Add(size);
        }
        if (!resolutions.Contains(screen))
            resolutions.Add(screen);
        foreach (var size in resolutions)
            picker.AddItem(FormattableString.Invariant($"{size.X} × {size.Y}"));

        int customIndex = picker.ItemCount;
        picker.AddItem("Custom");
        bool editingCustom = false;
        AddSaveNumber(AddSettingsCell(customRow, 0), GameSettings.ResolutionWidthKey, "Width", SaveNumberLeft);
        AddSaveNumber(AddSettingsCell(customRow, SaveHalfColumnWidth), GameSettings.ResolutionHeightKey, "Height", SaveNumberLeft);
        Bind("additional", GameSettings.ResolutionWidthKey, RefreshResolution);
        Bind("additional", GameSettings.ResolutionHeightKey, RefreshResolution);
        picker.ItemSelected += SelectResolution;

        void RefreshResolution()
        {
            int index = resolutions.IndexOf(_settings.Resolution);
            bool custom = editingCustom || index < 0;
            picker.Select(custom ? customIndex : index);
            customRow.Visible = custom;
        }

        void SelectResolution(long index)
        {
            editingCustom = index == customIndex;
            if (!editingCustom)
            {
                var size = resolutions[(int)index];
                _settings.SetValue("additional", GameSettings.ResolutionWidthKey, size.X);
                _settings.SetValue("additional", GameSettings.ResolutionHeightKey, size.Y);
            }
            RefreshResolution();
            PlayCue();
        }
    }

    private void BuildAntialiasingPicker(Control row)
    {
        const string label = "Antialiasing";
        AddSaveLabel(row, label, new Rect2(0, SaveLabelTopOffset, SaveAntialiasingPickerLeft, SaveLabelSize.Y), SaveSettingsFontSize);
        var picker = AddDisplayPicker(row, GameSettings.AntialiasingKey, label, new Rect2(SaveAntialiasingPickerLeft, 0, SaveAntialiasingPickerWidth, SettingsCheckboxSize.Y));
        ReadOnlySpan<AntialiasingMode> modes = [AntialiasingMode.Off, AntialiasingMode.Fxaa, AntialiasingMode.Smaa, AntialiasingMode.Msaa2X, AntialiasingMode.Msaa4X, AntialiasingMode.Msaa8X];
        foreach (var mode in modes)
        {
            if (!GameSettings.SupportsAntialiasing(mode))
                continue;

            string option = mode switch
            {
                AntialiasingMode.Off => "Off",
                AntialiasingMode.Fxaa => "FXAA",
                AntialiasingMode.Smaa => "SMAA",
                AntialiasingMode.Msaa2X => "2× MSAA",
                AntialiasingMode.Msaa4X => "4× MSAA",
                AntialiasingMode.Msaa8X => "8× MSAA",
                _ => throw new InvalidOperationException("Unknown antialiasing option."),
            };
            picker.AddItem(option, (int)mode);
        }
        Bind("additional", GameSettings.AntialiasingKey, RefreshAntialiasing);
        picker.ItemSelected += SelectAntialiasing;

        void RefreshAntialiasing()
        {
            picker.Select(picker.GetItemIndex((int)_settings.ActiveAntialiasing));
        }

        void SelectAntialiasing(long index)
        {
            _settings.SetValue("additional", GameSettings.AntialiasingKey, picker.GetItemId((int)index));
            PlayCue();
        }
    }

    private void BuildShadowResolutionPicker(Control cell)
    {
        const string label = "Shadow Resolution";
        var picker = AddQualityPicker(cell, GameSettings.ShadowResolutionKey, label, SaveShadowPickerLeft);
        foreach (var resolution in Enum.GetValues<ShadowResolution>())
        {
            string option = resolution == ShadowResolution.Off ? "Off" : GameSettings.ShadowPixels(resolution).ToString(CultureInfo.InvariantCulture);
            picker.AddItem(option, (int)resolution);
        }
        BindQualityPicker(picker, GameSettings.ShadowResolutionKey);
    }

    private void BuildReflectionResolutionPicker(Control row)
    {
        var picker = AddQualityPicker(row, GameSettings.ReflectionResolutionKey, "Reflection Resolution", SaveReflectionPickerLeft);
        picker.TooltipText = "Longest edge of Poser water and puddle reflections in pixels. Requires Forward+ or Mobile rendering.";
        foreach (var resolution in Enum.GetValues<ReflectionResolution>())
            picker.AddItem(GameSettings.ReflectionPixels(resolution).ToString(CultureInfo.InvariantCulture), (int)resolution);

        if (!PoserSurfaceVisual.SupportsSceneReflection)
        {
            picker.Disabled = true;
            picker.FocusMode = FocusModeEnum.None;
        }

        BindQualityPicker(picker, GameSettings.ReflectionResolutionKey);
    }

    private static OptionButton AddQualityPicker(Control cell, string key, string label, int pickerLeft)
    {
        AddSaveLabel(cell, label, new Rect2(0, SaveLabelTopOffset, pickerLeft, SaveLabelSize.Y), SaveQualityLabelFontSize);

        return AddDisplayPicker(cell, key, label, new Rect2(pickerLeft, 0, SaveQualityPickerWidth, SettingsCheckboxSize.Y));
    }

    private void BindQualityPicker(OptionButton picker, string key)
    {
        Bind("additional", key, Refresh);
        picker.ItemSelected += Select;

        void Refresh()
        {
            int id = _settings.GetValue("additional", key).AsInt32();
            picker.Select(picker.GetItemIndex(id));
        }

        void Select(long index)
        {
            _settings.SetValue("additional", key, picker.GetItemId((int)index));
            PlayCue();
        }
    }

    private static OptionButton AddDisplayPicker(Control row, string name, string label, Rect2 bounds)
    {
        var picker = new OptionButton { Name = name, AccessibilityName = label, FitToLongestItem = false };
        Place(row, picker, bounds);

        return picker;
    }

    private Theme BuildExtendedSaveTheme(Texture2D panelArt, Texture2D checkboxFrame, StyleBox focus)
    {
        const string label = "Label";
        const string field = "LineEdit";
        const string option = "OptionButton";
        const string menu = "PopupMenu";
        var fieldArt = SaveArtRegion(AdditionalBoardArt, new Rect2(PeriodNumberPosition, SettingsNumberSize));
        var theme = new Theme();
        theme.SetColor("font_color", label, Colors.White);
        theme.SetColor("font_outline_color", label, SaveLabelOutlineColor);
        theme.SetColor("font_shadow_color", label, SaveLabelShadow);
        theme.SetConstant("outline_size", label, SaveLabelOutline);
        theme.SetConstant("shadow_offset_x", label, SaveLabelShadowOffset);
        theme.SetConstant("shadow_offset_y", label, SaveLabelShadowOffset);
        theme.SetConstant("shadow_outline_size", label, 0);
        theme.SetColor("font_outline_color", field, SaveFieldOutlineColor);
        theme.SetConstant("outline_size", field, SaveLabelOutline);

        theme.SetStylebox("normal", option, FieldStyle(Colors.White));
        theme.SetStylebox("hover", option, FieldStyle(new Color(1.12f, 1.12f, 1.12f)));
        theme.SetStylebox("pressed", option, FieldStyle(new Color("#d6e7d2")));
        theme.SetStylebox("disabled", option, FieldStyle(new Color("#aab7a6")));
        theme.SetStylebox("focus", option, focus);
        theme.SetColor("font_color", option, Colors.White);
        theme.SetColor("font_hover_color", option, Colors.White);
        theme.SetColor("font_pressed_color", option, Colors.White);
        theme.SetColor("font_focus_color", option, Colors.White);
        theme.SetColor("font_disabled_color", option, SavePickerDisabledText);
        theme.SetConstant("arrow_margin", option, SavePickerHorizontalPadding);
        theme.SetConstant("modulate_arrow", option, 1);

        var panel = new StyleBoxTexture { Texture = panelArt };
        panel.SetTextureMarginAll(SavePanelBorder);
        theme.SetStylebox("panel", menu, panel);
        theme.SetStylebox("hover", menu, new StyleBoxFlat { BgColor = SavePickerHover });
        theme.SetColor("font_color", menu, Colors.White);
        theme.SetColor("font_hover_color", menu, Colors.White);
        theme.SetConstant("v_separation", menu, SavePickerMenuItemGap);
        theme.SetIcon("radio_checked", menu, _textures["sp_16_00_04.tga"]);
        theme.SetIcon("radio_unchecked", menu, checkboxFrame);
        foreach (string controlType in new[] { option, menu })
        {
            theme.SetFontSize("font_size", controlType, SaveSettingsFontSize);
            theme.SetColor("font_outline_color", controlType, SaveFieldOutlineColor);
            theme.SetConstant("outline_size", controlType, SaveLabelOutline);
        }

        return theme;

        StyleBoxTexture FieldStyle(Color tint)
        {
            var style = new StyleBoxTexture
            {
                Texture = fieldArt,
                ModulateColor = tint,
                ContentMarginLeft = SavePickerHorizontalPadding,
                ContentMarginRight = SavePickerHorizontalPadding,
                ContentMarginTop = SavePickerVerticalPadding,
                ContentMarginBottom = SavePickerVerticalPadding,
            };
            style.SetTextureMarginAll(SavePickerFrameBorder);

            return style;
        }
    }

    private void AddSaveNumber(Control row, string key, string label, int numberLeft)
    {
        AddSaveLabel(row, label, new Rect2(new Vector2(0, SaveLabelTopOffset), SaveLabelSize), SaveSettingsFontSize);
        var position = new Vector2(numberLeft, 0);
        AddSprite(row, new Rect2(position, SettingsNumberSize), SaveArtRegion(AdditionalBoardArt, new Rect2(PeriodNumberPosition, SettingsNumberSize)));
        AddNumber(row, key, label, position);
    }

    private void AddSavePanel(Control page)
    {
        // Keep each source at its original Y coordinate so the panel retains AA2's gradient.
        var upperPanel = new NinePatchRect
        {
            Texture = SaveArtRegion(AdditionalBoardArt, SaveUpperPanelStrip),
            AxisStretchHorizontal = NinePatchRect.AxisStretchMode.Tile,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        Place(page, upperPanel, SaveUpperPanelBounds);
        AddSprite(page, SaveLowerPanelBounds, SaveArtRegion(SoundBoardArt, SaveLowerPanelBounds));
    }

    private AtlasTexture SaveArtRegion(string file, Rect2 region)
    {
        var art = _textures[file];
        var scale = art.GetSize() / SettingsFrameBounds.Size;

        return new AtlasTexture
        {
            Atlas = art,
            Region = new Rect2(region.Position * scale, region.Size * scale),
            FilterClip = true,
        };
    }

    private static Label AddSaveLabel(Control page, string text, Rect2 bounds, int fontSize)
    {
        var label = new Label
        {
            Text = text,
            MouseFilter = MouseFilterEnum.Ignore,
            VerticalAlignment = VerticalAlignment.Center,
        };
        label.AddThemeFontSizeOverride("font_size", fontSize);
        Place(page, label, bounds);

        return label;
    }
}
