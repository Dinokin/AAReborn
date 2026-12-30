using System.Globalization;
using AAReborn.AssetLoading;
using AAReborn.Characters.Personalities;
using AAReborn.Gameplay.Campus;
using AAReborn.Settings;
using AAReborn.Storage.Cache;
using Godot;

namespace AAReborn.Ui.Menus;

public partial class SettingsScreen
{
    private static readonly Vector2I[] CommonResolutions =
    [
        GameSettings.MinimumResolution,
        new(1366, 768),
        new(1600, 900),
        new(1920, 1080),
        new(1920, 1200),
        new(2560, 1080),
        new(2560, 1440),
        new(2560, 1600),
        new(3440, 1440),
        new(3840, 2160)
    ];

    private Button? _capture;
    private Key _consumeRelease;
    private Key _editing;

    internal Task CacheCleanup { get; set; } = Task.CompletedTask;
    internal event Action? ClearCachesRequested;

    private void Graphics()
    {
        if (GameSettings.HasDesktopResolution)
        {
            Heading("display", "Display");
            Resolution();
            Switch(GameSettings.FullscreenKey, "Fullscreen");
            Switch("cursor_unlocked", "Unlock cursor from window");
        }

        Heading("performance", "Performance");
        Framerate();

        if (GameSettings.HasDesktopResolution)
            Switch(GameSettings.VSyncKey, "Vertical sync (VSync)");

        Heading("rendering", "Rendering");
        OptionButton picker = Picker(GameSettings.AntialiasingKey, "Anti-aliasing");

        ReadOnlySpan<AntialiasingMode> modes =
        [
            AntialiasingMode.Off,
            AntialiasingMode.Fxaa,
            AntialiasingMode.Smaa,
            AntialiasingMode.Msaa2X,
            AntialiasingMode.Msaa4X,
            AntialiasingMode.Msaa8X
        ];

        foreach (AntialiasingMode mode in modes)
        {
            string option = mode switch
            {
                AntialiasingMode.Off => "Off",
                AntialiasingMode.Fxaa => "FXAA",
                AntialiasingMode.Smaa => "SMAA",
                AntialiasingMode.Msaa2X => "2× MSAA",
                AntialiasingMode.Msaa4X => "4× MSAA",
                AntialiasingMode.Msaa8X => "8× MSAA",
                _ => throw new InvalidOperationException("Unknown antialiasing option.")
            };

            picker.AddItem(TextFor("aa." + mode, option), (int)mode);
        }

        BindPicker(picker, GameSettings.AntialiasingKey);
        OptionButton gsr = Picker(GameSettings.SnapdragonGsrKey, "Snapdragon GSR 1");
        gsr.AddItem(TextFor("off", "Off"), (int)GsrQuality.Off);
        gsr.AddItem(TextFor("gsr.ultra_quality", "Ultra Quality"), (int)GsrQuality.UltraQuality);
        gsr.AddItem(TextFor("gsr.quality", "Quality"), (int)GsrQuality.Quality);
        gsr.AddItem(TextFor("gsr.balanced", "Balanced"), (int)GsrQuality.Balanced);
        gsr.AddItem(TextFor("gsr.performance", "Performance"), (int)GsrQuality.Performance);
        BindPicker(gsr, GameSettings.SnapdragonGsrKey);

        OptionButton shadows = Picker(GameSettings.ShadowResolutionKey, "Shadow resolution");

        foreach (ShadowResolution resolution in Enum.GetValues<ShadowResolution>())
        {
            string label = resolution == ShadowResolution.Off ? TextFor("off", "Off") : GameSettings.ShadowPixels(resolution).ToString(CultureInfo.InvariantCulture);
            shadows.AddItem(label, (int)resolution);
        }

        BindPicker(shadows, GameSettings.ShadowResolutionKey);
        Switch("show_outlines", "Character outlines", SystemGroup);
        Switch(GameSettings.BuiltInBackgroundsKey, "Use built-in backgrounds");
        Button models = Switch(GameSettings.CampusModelsKey, "High-poly models");
        Button correction = Switch(GameSettings.CampusCorrectionKey, "Animation corrections");
        Button physics = Switch(GameSettings.CampusPhysicsKey, "Character physics");
        BindDependentSwitch(Additional, GameSettings.CampusModelsKey, models, correction);
        BindDependentSwitch(Additional, GameSettings.CampusModelsKey, models, physics);
        Heading("memory", "Memory");
        Button automatic = Switch(GameSettings.AutomaticAssetCacheKey, "Automatic cache size");
        string cache = TextFor(GameSettings.AssetCacheSizeKey, "Asset cache size (MiB)");
        LineEdit size = Number(Row(cache), GameSettings.AssetCacheSizeKey, cache);
        Bind(Additional, GameSettings.AutomaticAssetCacheKey, RefreshCache);
        StorageOptions();

        void RefreshCache()
        {
            bool enabled = !automatic.ButtonPressed;
            size.Editable = enabled;
            size.FocusMode = enabled ? FocusModeEnum.All : FocusModeEnum.None;
        }
    }

    private void StorageOptions()
    {
        Heading("storage", "Storage");
        string limit = TextFor(GameSettings.DiskCacheLimitKey, "Disk cache limit (MiB, 0 disables)");
        Number(Row(limit), GameSettings.DiskCacheLimitKey, limit);
        Label characters = UsageLabel(TextFor("character_cache", "Character cache"));
        Label thumbnails = UsageLabel(TextFor("thumbnail_cache", "Thumbnail cache"));
        Button clear = ActionButton("ClearCaches", TextFor("clear_caches", "Clear caches"));
        Field(Row(""), clear);
        var generation = 0;
        clear.Pressed += Clear;
        Bind(Additional, GameSettings.DiskCacheLimitKey, RefreshUsage);

        Label UsageLabel(string caption)
        {
            Label size = Caption("…");
            size.HorizontalAlignment = HorizontalAlignment.Right;
            Field(Row(caption), size);

            return size;
        }

        void Clear()
        {
            PlayCue();
            ClearCachesRequested?.Invoke();
            RefreshUsage();
        }

        async void RefreshUsage()
        {
            int request = ++generation;

            if (!CacheCleanup.IsCompleted)
            {
                clear.Disabled = true;
                await CacheCleanup;

                if (request != generation || !IsInstanceValid(clear) || !clear.IsInsideTree())
                    return;
            }

            clear.Disabled = false;
            DiskCacheUsage usage = await DiskCache.GetUsageAsync();

            if (request != generation || !IsInstanceValid(clear) || !clear.IsInsideTree())
                return;

            characters.Text = CacheSize(usage.CharacterBytes);
            thumbnails.Text = CacheSize(usage.ThumbnailBytes);
        }
    }

    internal static string CacheCleanupNotice(DiskCacheCleanup cleanup)
    {
        UiStrings strings = Assets.Instance.Strings;
        string notice = cleanup.Complete ? strings.Get("settings.caches_cleared", "Caches cleared. Freed {size}.") : strings.Get("settings.caches_partly_cleared", "Some cache files could not be removed. Freed {size}.");

        return notice.Replace("{size}", CacheSize(cleanup.FreedBytes));
    }

    private static string CacheSize(long bytes)
    {
        const long kibibyte = 1024;
        const long mebibyte = kibibyte * kibibyte;
        const long gibibyte = mebibyte * kibibyte;

        return bytes switch
        {
            >= gibibyte => $"{(double)bytes / gibibyte:0.##} GiB",
            >= mebibyte => $"{(double)bytes / mebibyte:0.##} MiB",
            >= kibibyte => $"{(double)bytes / kibibyte:0.##} KiB",
            _ => $"{bytes} B"
        };
    }

    private void Resolution()
    {
        OptionButton picker = Picker("resolution", "Resolution");
        Vector2I screen = DisplayServer.ScreenGetSize().Max(GameSettings.MinimumResolution);
        List<Vector2I> resolutions = new(CommonResolutions.Length + 1);

        foreach (Vector2I size in CommonResolutions)
        {
            if (size.X <= screen.X && size.Y <= screen.Y)
                resolutions.Add(size);
        }

        if (!resolutions.Contains(screen))
            resolutions.Add(screen);

        foreach (Vector2I size in resolutions)
            picker.AddItem(FormattableString.Invariant($"{size.X} × {size.Y}"));

        int customIndex = picker.ItemCount;
        picker.AddItem(TextFor("custom", "Custom"));

        HBoxContainer customRow = Row(TextFor("custom_resolution", "Custom resolution"));
        Number(customRow, GameSettings.ResolutionWidthKey, TextFor("width", "Width"));
        customRow.AddChild(Caption("×"));
        Number(customRow, GameSettings.ResolutionHeightKey, TextFor("height", "Height"));
        Bind(Additional, GameSettings.ResolutionWidthKey, RefreshResolution);
        Bind(Additional, GameSettings.ResolutionHeightKey, RefreshResolution);
        picker.ItemSelected += SelectResolution;

        void RefreshResolution()
        {
            int index = resolutions.IndexOf(_settings.Resolution);
            bool custom = _customResolution || index < 0;
            picker.Select(custom ? customIndex : index);
            customRow.Visible = custom;
        }

        void SelectResolution(long index)
        {
            _customResolution = index == customIndex;

            if (!_customResolution)
            {
                Vector2I size = resolutions[(int)index];
                _settings.SetValue(Additional, GameSettings.ResolutionWidthKey, size.X);
                _settings.SetValue(Additional, GameSettings.ResolutionHeightKey, size.Y);
            }

            RefreshResolution();
            PlayCue();
        }
    }

    private void Framerate()
    {
        OptionButton picker = Picker(GameSettings.FramerateKey, "Frame rate");

        ReadOnlySpan<int> rates =
        [
            30,
            60,
            90,
            120,
            144,
            165,
            240
        ];

        picker.AddItem(TextFor("no_limit", "No Limit"), 0);

        foreach (int rate in rates)
            picker.AddItem($"{rate} FPS", rate);

        int custom = picker.ItemCount;
        picker.AddItem(TextFor("custom", "Custom"));
        string label = TextFor("custom_fps", "Custom frame rate (FPS)");
        HBoxContainer row = Row(label);
        Number(row, GameSettings.FramerateKey, label);
        Bind(Additional, GameSettings.FramerateKey, Refresh);
        picker.ItemSelected += Select;

        void Refresh()
        {
            int index = picker.GetItemIndex(_settings.GetValue(Additional, GameSettings.FramerateKey).AsInt32());
            picker.Select(index < 0 ? custom : index);
            row.Visible = index < 0;
        }

        void Select(long index)
        {
            if (index != custom)
            {
                _settings.SetValue(Additional, GameSettings.FramerateKey, picker.GetItemId((int)index));
                Refresh();
            }
            else
            {
                row.Show();
            }

            PlayCue();
        }
    }

    private void Audio()
    {
        Heading("volume", "Volume");

        string[] names =
        [
            "Music",
            "Voices",
            "Sound effects",
            "Encounter sounds"
        ];

        for (var index = 0; index < GameSettings.SoundChannels.Length; index++)
        {
            string channel = GameSettings.SoundChannels[index];
            AddSound(new SoundRow(channel, TextFor(channel, names[index])));
        }

        Heading("playback", "Playback");
        string background = TextFor("background_voices_enabled", "NPC background voices");
        HBoxContainer row = Row(background);
        Toggle(row, Additional, "background_voices_enabled", background);
        Slider(row, Additional, "background_voice_volume", background);
        Switch("custom_bgm_enabled", "Use custom music");
        Switch(GameSettings.SubtitlesEnabledKey, "Subtitles");
        Heading("personalities", "Personality voices");

        foreach (OriginalPersonality personality in Assets.Instance.Personalities.Entries)
            AddSound(new SoundRow(GameSettings.PersonalitySoundChannel(personality.Id), personality.DisplayName, personality.Id));
    }

    private void OverrideNumber(string toggle, string key, string caption)
    {
        string label = TextFor(key, caption);
        HBoxContainer row = Row(label);
        Toggle(row, Additional, toggle, label);
        Number(row, key, label);
    }

    private void GameplayOptions()
    {
        Heading("movement", "Movement");
        OverrideNumber("pc_speed_enabled", "pc_speed", "PC movement speed");
        OverrideNumber("npc_speed_enabled", "npc_speed", "NPC movement speed");

        Switch(GameSettings.AutoPlayerKey, "Auto PC");
        Heading("time", "Time");
        OverrideNumber("global_speed_enabled", "global_speed", "Global speed");
        OverrideNumber("period_length_enabled", "period_minutes", "Period length (minutes)");
        Autosave();
        Heading("training", "Training");
        Switch("max_training_bonus", "Maximum training bonus for PC");
        Switch("disable_training_study_and_clubs", "Disable training, studying and club actions");
        Heading("relationships", "Relationship point multipliers");

        string[] labels =
        [
            "PC to NPC · Love",
            "PC to NPC · Hate",
            "NPC to PC · Love",
            "NPC to PC · Hate",
            "NPC to NPC · Love",
            "NPC to NPC · Hate"
        ];

        for (var index = 0; index < GameSettings.RelationshipRates.Length; index++)
        {
            string key = GameSettings.RelationshipRates[index];
            OverrideNumber(key + "_enabled", key, labels[index]);
        }
    }

    private void CameraOptions()
    {
        Heading("focus", "Focus");
        Switch("show_focus_point", "Show focus point", SystemGroup);
        Switch("click_to_move_focus", "Move focus point on click", SystemGroup);
        Switch("auto_reset_camera", "Automatically reset camera", SystemGroup);
        Heading("visibility", "Visibility");
        Switch("show_current_character", "Show player character", SystemGroup);
        Switch("show_partner", "Show partner", SystemGroup);
        Switch("show_body_detail", "Show penis/toy", SystemGroup);
        Switch("show_background_characters", "Show background characters", SystemGroup);
        Switch("show_3d_objects", "Show 3D objects", SystemGroup);
        Heading("transparency", "PC transparency");
        Switch("boy_transparency_enabled", "Toggle transparency", SystemGroup);
        var preview = new ColorRect();
        Field(Row(TextFor("preview", "Preview")), preview);

        string[] names =
        [
            "Opacity",
            "Red",
            "Green",
            "Blue"
        ];

        foreach (string name in names)
        {
            string key = "boy_" + name.ToLowerInvariant();
            string label = TextFor(key, name);
            Slider(Row(label), SystemGroup, key, label);
            Bind(SystemGroup, key, UpdatePreview);
        }

        void UpdatePreview()
        {
            preview.Color = GameSettings.BoyTransparencyColor();
        }
    }

    private void Interactions()
    {
        Heading("npc", "NPC behavior");
        Switch("disable_npc_to_pc_action", "Disable NPC to PC actions");
        Switch("disable_npc_to_pc_interruption", "Disable NPC to PC interruptions");
        Switch("disable_npc_to_npc_action", "Disable NPC to NPC actions");
        Switch("disable_npc_to_npc_interruption", "Disable NPC to NPC Interruptions");
        Switch("disable_auto_pc_action", "Disable Auto PC actions");
        Switch("disable_auto_pc_interruption", "Disable Auto PC interruptions");
        Switch("prevent_npc_escape", "Prevent NPCs from escaping");
        Switch("prevent_npc_going_home", "Prevent NPCs from going home");
        Heading("social", "Social actions");
        Switch("disable_insults_and_rumors", "Disable insults and rumors actions");
        Switch("disable_violence", "Disable violent actions");
        Switch("disable_fighting_over_someone", "Disable fighting over someone");
        Switch("disable_commands", "Disable command actions");
        Switch("disable_club_invitations", "Disable club invitations");
        Switch("disable_ask_to_be_lover", "Disable requests to start dating");
        Switch("disable_breakup", "Disable breakups");
        Switch("disable_close_contact", "Disable close contact");
        Switch("disable_intimate_actions", "Disable H actions");
        Switch("disable_sexual_acts_outside_scenes", "Disable sexual acts other than H");
        Switch("disable_everyone_actions", "Disable group actions");
        Switch("always_accept_pc_action", "Always accept player actions");
        Heading("encounters", "Encounters");
        Button master = Switch(EncounterAiOptions.MasterKey, "H AI", EncounterAiOptions.Group);
        Button lovers = Switch(EncounterAiOptions.EvilLoversKey, "Evil Lover AI", EncounterAiOptions.Group);
        BindDependentSwitch(EncounterAiOptions.Group, EncounterAiOptions.MasterKey, master, lovers);
        Switch("skip_intimate_scene", "Skip H scene");
        Switch("everyone_in_mood", "Everyone in H mood");
        Switch("pregnancy_chance_enabled", "Override pregnancy chance");
        OptionButton risk = Picker("pregnancy_chance", "Pregnancy chance");
        risk.AddItem(TextFor("normal", "Normal"), 0);
        risk.AddItem(TextFor("safe", "Safe"), 1);
        risk.AddItem(TextFor("risky", "Risky"), 2);
        BindPicker(risk, "pregnancy_chance");
        Switch("force_condom_enabled", "Override condom use");
        Switch("force_condom", "Use condoms");
    }

    private void Autosave()
    {
        Heading("autosave", "Autosave");

        foreach (CampusPeriod period in ExtendedSaveOptions.AutosavePeriods)
        {
            string label = period switch
            {
                CampusPeriod.Lunch => "Lunch",
                CampusPeriod.BeforeClubs => "Before clubs",
                CampusPeriod.Evening => "Evening",
                CampusPeriod.Home => "Home",
                _ => throw new ArgumentOutOfRangeException(nameof(period))
            };

            Switch(ExtendedSaveOptions.AutosavePeriodSetting(period), label, ExtendedSaveOptions.Group);
        }
    }

    private void Appearance()
    {
        Heading("packs", "Interface packs");
        Packs(UiPack.Languages, "Language", _appearance.Language);
        Packs(UiPack.Icons, "Icons", _appearance.Icons);
        OptionButton theme = Packs(UiPack.Themes, "Color theme", _appearance.Theme);
        Button reload = ActionButton("Reload", TextFor("reload", "Reload"));
        string status = _appearance.InvalidPack ? TextFor("invalid_pack", "Some files could not be loaded. Defaults are in use.") : TextFor("reload_packs", "Reload UI files");
        Field(Row(status), reload);
        reload.Pressed += Reload;

        Heading("colors", "Interface colors");
        StyleBoxFlat primary = Box(_appearance.Primary, 6, Border);
        StyleBoxFlat selection = Box(_appearance.Selection, 6, Border);
        StyleBoxFlat board = Box(_appearance.Board, 6, Border);
        StyleBoxFlat header = Box(_appearance.Header, 6, Border);
        StyleBoxFlat sidebar = Box(_appearance.Sidebar, 6, Border);
        bool customListed = _appearance.CustomColors;
        ColorField("primary", "Primary buttons", primary);
        ColorField("selection", "Secondary accent", selection);
        ColorField("board", "Settings background", board);
        ColorField("header", "Settings header", header);
        ColorField("sidebar", "Settings sidebar", sidebar);

        void Edit()
        {
            if (!customListed)
            {
                theme.AddItem(TextFor("custom", "Custom"));
                customListed = true;
            }

            theme.Select(theme.ItemCount - 1);
            _appearance.Edit(primary.BgColor, selection.BgColor, board.BgColor, new UiAppearance.SettingsChrome(header.BgColor, sidebar.BgColor));
            _bars.RefreshColors();
            ApplyPalette();
            AppearanceChanged?.Invoke();
        }

        void ColorField(string id, string caption, StyleBoxFlat sample)
        {
            string label = TextFor(id, caption);

            var field = new Button
            {
                Name = id,
                AccessibilityName = label
            };

            foreach (string state in new[]
            {
                "normal",
                "hover",
                "pressed"
            })
                field.AddThemeStyleboxOverride(state, sample);

            Field(Row(label), field);
            field.Pressed += Open;

            void Open()
            {
                _layout.ProcessMode = ProcessModeEnum.Disabled;

                var dialog = new ColorDialog
                {
                    Name = "ColorEditor"
                };

                _colorDialog = dialog;
                AddChild(dialog);
                dialog.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
                dialog.Closed += Dismiss;
                dialog.ShowColorDialog(label, sample.BgColor, Apply);

                void Dismiss()
                {
                    _colorDialog = null;
                    dialog.QueueFree();
                    _layout.ProcessMode = ProcessModeEnum.Inherit;
                    field.GrabFocus(true);
                }
            }

            void Apply(Color selected)
            {
                sample.BgColor = selected;
                Edit();
            }
        }

        void Reload()
        {
            _appearance.Reload();
            BuildLayout();
        }
    }

    private OptionButton Packs(UiPack kind, string caption, string current)
    {
        OptionButton picker = Picker(kind.ToString().ToLowerInvariant(), caption);
        string[] names = _appearance.Packs(kind);
        picker.AddItem(kind == UiPack.Languages ? TextFor("automatic", "Automatic") : TextFor("default", "Default"));

        foreach (string name in names)
            picker.AddItem(name);

        if (kind == UiPack.Themes && _appearance.CustomColors)
        {
            picker.AddItem(TextFor("custom", "Custom"));
            picker.Select(picker.ItemCount - 1);
        }
        else
        {
            picker.Select(Array.IndexOf(names, current) + 1);
        }

        picker.ItemSelected += SelectPack;

        void SelectPack(long index)
        {
            if (index > names.Length)
                return;

            _appearance.Select(kind, index == 0 ? "" : names[index - 1]);
            Callable.From(BuildLayout).CallDeferred();
        }

        return picker;
    }

    private void Shortcuts()
    {
        foreach (ShortcutBindings.Binding binding in ShortcutBindings.Entries)
        {
            switch (binding.Original)
            {
                case Key.Escape:
                    Heading("basic", "Basic controls");

                    break;
                case Key.Space:
                    Heading("camera", "Camera");

                    break;
                case Key.Key1:
                    Heading("display", "Display");

                    break;
            }

            string label = TextFor(binding.Id, binding.Caption);
            Button button = ActionButton(binding.Id, ShortcutLabel(binding.Original));
            button.AccessibilityName = label;
            button.Pressed += StartCapture;
            button.FocusExited += CancelCapture;
            Field(Row(label), button, 340);

            void StartCapture()
            {
                button.GrabFocus();
                _capture = button;
                _editing = binding.Original;
                button.Text = TextFor("capture", "Key · Backspace clears · Del resets");
            }

            void CancelCapture()
            {
                if (_capture != button)
                    return;

                button.Text = ShortcutLabel(binding.Original);
                _capture = null;
            }
        }
    }

    private string ShortcutLabel(Key original)
    {
        Key key = _settings.Shortcuts.Assigned(original);

        return key == Key.None ? TextFor("unbound", "Unassigned") : OS.GetKeycodeString(key);
    }

    public override void _Input(InputEvent input)
    {
        if (input is not InputEventKey key || (_capture is null && _consumeRelease == Key.None))
            return;

        Key physical = ShortcutBindings.Physical(key);

        if (physical == Key.None)
            return;

        if (_consumeRelease == physical)
        {
            GetViewport().SetInputAsHandled();

            if (!key.Pressed)
                _consumeRelease = Key.None;

            return;
        }

        if (_capture is null)
            return;

        GetViewport().SetInputAsHandled();

        if (!key.Pressed || key.Echo || key.CtrlPressed || key.AltPressed || key.MetaPressed || key.ShiftPressed)
            return;

        _consumeRelease = physical;

        if (physical is Key.Tab or Key.Enter or Key.KpEnter or Key.Ctrl or Key.Shift or Key.Alt or Key.Meta)
        {
            _capture.Text = TextFor("reserved", "Menu key · Choose another");

            return;
        }

        Key requested = physical switch
        {
            Key.Backspace => Key.None,
            Key.Delete => _editing,
            _ => physical
        };

        if (physical != Key.Escape && !_settings.Shortcuts.TryAssign(_editing, requested))
        {
            _capture.Text = TextFor("conflict", "Already assigned · Choose another");

            return;
        }

        _capture.Text = ShortcutLabel(_editing);
        _capture = null;
        PlayCue();
    }
}