using System.Globalization;
using Godot;

public partial class SettingsScreen : Control
{
    public event Action<bool>? Closed;
    public event Action<string, Control>? FooterActionRequested;

    private const int SoundExpansionPage = 6;
    private const int NumberFontSize = 20;

    private static readonly string[] PageArt =
    [
        "sp_16_00_00.bmp", "sp_16_00_01.bmp", "sp_16_00_02.bmp",
        "sp_16_03_00.bmp", "sp_16_04_00.bmp", "sp_16_04_01.bmp", "sp_16_01_00.bmp",
    ];

    private static readonly string[] ControlArt =
    [
        "sp_16_00_03.bmp", "sp_07_02_00.bmp", "sp_16_01_01.bmp", "sp_16_01_02.bmp",
        "sp_16_00_04.tga", "sp_16_00_05.tga", "sp_16_00_06.tga",
        "sp_16_00_07.bmp", "sp_16_00_08.bmp",
        "sp_16_00_09.tga", "sp_16_00_10.tga", "sp_16_00_11.tga",
        "sp_16_00_12.bmp", "sp_16_00_13.bmp", "sp_16_00_14.bmp",
        "sp_16_00_15.bmp", "sp_16_00_16.bmp", "sp_16_03_01.tga",
        "sp_16_03_02.tga", "sp_07_01_04.tga", "sp_07_01_08.tga",
        "sp_07_01_00.tga", "sp_07_01_01.tga", "sp_07_01_03.tga",
    ];

    private static readonly string[] PageNames =
        ["System", "Sound", "Shortcuts", "AdditionalOne", "AdditionalTwo", "AdditionalThree", "SoundExpansion"];
    private static readonly string[] PageGroups = ["system", "sound", "", "additional", "additional", "additional", "sound"];

    private static readonly (string Key, string Label, int X, int Y)[] SystemToggles =
    [
        ("show_shadows", "Show shadow", 320, 171),
        ("show_outlines", "Show line", 584, 171),
        ("show_focus_point", "Show focus point", 848, 171),
        ("show_current_character", "Show current character", 320, 347),
        ("show_partner", "Show partner", 320, 411),
        ("show_body_detail", "Show body detail", 320, 475),
        ("show_background_characters", "Show background character", 584, 347),
        ("show_3d_objects", "Show 3D objects", 584, 411),
        ("click_to_move_focus", "Click to move focus point", 584, 475),
        ("auto_reset_camera", "Automatically reset camera", 320, 539),
        ("boy_transparency_enabled", "Boy transparent", 848, 347),
    ];

    private static readonly (string Key, string Label, int X, int Y)[] AdditionalOneToggles =
    [
        ("background_voices_enabled", "NPC background voices", 396, 191),
        ("custom_bgm_enabled", "Use custom BGM", 400, 319),
        ("cursor_unlocked", "Unlock cursor from window", 400, 383),
        ("pc_speed_enabled", "Override PC movement speed", 400, 447),
        ("npc_speed_enabled", "Override NPC movement speed", 400, 511),
        ("global_speed_enabled", "Override global speed", 964, 191),
        ("period_length_enabled", "Override period length", 964, 255),
        ("pregnancy_chance_enabled", "Override pregnancy chance", 964, 319),
        ("force_condom_enabled", "Override condom use", 964, 384),
    ];

    private static readonly string[][] AdditionalTwoColumns =
    [
        [
            "disable_npc_to_pc_action", "disable_npc_to_pc_interruption",
            "disable_npc_to_npc_action", "disable_npc_to_npc_interruption",
            "disable_auto_pc_action", "disable_auto_pc_interruption",
        ],
        [
            "disable_insults_and_rumors", "disable_violence", "disable_fighting_over_someone",
            "prevent_npc_escape", "disable_commands", "disable_club_invitations",
        ],
        [
            "disable_ask_to_be_lover", "disable_breakup", "disable_close_contact",
            "disable_intimate_actions", "disable_sexual_acts_outside_scenes", "disable_everyone_actions",
        ],
    ];

    private readonly Dictionary<string, Texture2D> _textures = new();
    private readonly List<Control> _pages = new();
    private readonly Dictionary<(string Group, string Key), List<Action>> _bindings = new();
    private readonly CanvasItemMaterial _highlightMaterial = new()
    {
        BlendMode = CanvasItemMaterial.BlendModeEnum.Add
    };
    private readonly StyleBoxEmpty _emptyStyle = new();
    // Center the visible digits within the original inset.
    private readonly StyleBoxEmpty _numberStyle = new()
    {
        ContentMarginRight = 6f,
        ContentMarginBottom = 8f
    };
    private int _pageIndex;
    private int _additionalPage = 3;
    private int _soundPage = 1;
    private Button _reset = null!;
    private AudioStreamPlayer _cue = null!;
    private AudioStreamPlayer _preview = null!;
    private string _previewKey = "";
    private bool _previewDragging;
    private bool _previewPending;
    private AcceptDialog _errorDialog = null!;
    private GameSettings _settings = null!;

    public override void _Ready()
    {
        _settings = GameSettings.Instance;
        _errorDialog = new AcceptDialog
        {
            Title = "Settings"
        };
        AddChild(_errorDialog);
        _cue = new AudioStreamPlayer();
        AddChild(_cue);
        _preview = new AudioStreamPlayer
        {
            Name = "VolumePreview"
        };
        AddChild(_preview);

        foreach (string fileName in PageArt.Concat(ControlArt))
        {
            if (Assets.Instance.Texture(fileName) is not { } texture)
            {
                ShowMissingArt();

                return;
            }
            _textures[fileName] = texture;
        }

        for (int index = 0; index < PageArt.Length; index++)
        {
            var page = new Control
            {
                Name = PageNames[index],
                MouseFilter = MouseFilterEnum.Ignore
            };
            page.Hide();
            AddChild(page);
            AddSprite(page, new Rect2(
                0,
                0,
                1280,
                720), PageArt[index]);
            _pages.Add(page);
        }

        BuildSystem();
        BuildSound();
        BuildAdditional();
        BuildNavigation();
        _settings.ValueChanged += RefreshBinding;
        ShowPage(0);
    }

    public override void _ExitTree()
    {
        _settings.ValueChanged -= RefreshBinding;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        var viewport = GetViewport();
        if (@event.IsActionPressed("ui_cancel"))
        {
            viewport.SetInputAsHandled();
            CloseSettings();
        }
        else if (viewport.GuiGetFocusOwner() is null && @event.IsActionPressed("ui_focus_next")
            && GetNodeOrNull<Button>("TabSystem") is { } first)
        {
            first.GrabFocus();
            viewport.SetInputAsHandled();
        }
    }

    public bool SaveChanges()
    {
        if (GetViewport().GuiGetFocusOwner() is LineEdit focused)
        {
            focused.ReleaseFocus();
        }

        if (_settings.Save() == Error.Ok)
        {
            return true;
        }

        _errorDialog.DialogText = "Settings are still active but could not be saved. Try Back again.";
        _errorDialog.PopupCentered();

        return false;
    }

    public void CloseSettings(bool confirmed = false)
    {
        if (SaveChanges())
        {
            StopPreview();
            Closed?.Invoke(confirmed);
        }
    }

    private void BuildSystem()
    {
        Control page = _pages[0];
        AddCheckRows(page, "system", SystemToggles);
        AddSlider(
            page,
            "system",
            "boy_opacity",
            "Transparency when activated",
            new Vector2(896, 431),
            176,
            "sp_16_00_05.tga");
        string[] colorChannels = ["red", "green", "blue"];
        for (int index = 0; index < colorChannels.Length; index++)
        {
            string channel = colorChannels[index];
            AddSlider(
                page,
                "system",
                "boy_" + channel,
                "Set color " + channel,
                new Vector2(798 + index * 111, 484),
                88,
                $"sp_16_00_{9 + index:D2}.tga");
        }

        var opacity = AddSprite(page, new Rect2(
            1130,
            398,
            40,
            40), "sp_16_00_07.bmp");
        opacity.Name = "OpacityPreview";
        var color = AddSprite(page, new Rect2(
            1130,
            462,
            40,
            40), "sp_16_00_08.bmp");
        color.Name = "ColorPreview";
        AddSprite(page, new Rect2(
            1128,
            392,
            48,
            112), "sp_16_00_06.tga");

        void UpdatePreview()
        {
            color.Modulate = new Color(
                _settings.GetValue("system", "boy_red").AsSingle() / 100f,
                _settings.GetValue("system", "boy_green").AsSingle() / 100f,
                _settings.GetValue("system", "boy_blue").AsSingle() / 100f);
            Color tint = opacity.Modulate;
            tint.A = _settings.GetValue("system", "boy_opacity").AsSingle() / 100f;
            opacity.Modulate = tint;
        }

        foreach (string key in new[]
        {
            "boy_opacity",
            "boy_red",
            "boy_green",
            "boy_blue"
        })
        {
            Bind("system", key, UpdatePreview);
        }
    }

    private void BuildSound()
    {
        Control page = _pages[1];
        Control expansion = _pages[SoundExpansionPage];
        string[] channelLabels = ["BGM", "Voice", "Sound", "H sound"];
        for (int index = 0; index < GameSettings.SoundChannels.Length; index++)
        {
            string key = GameSettings.SoundChannels[index];
            AddSoundRow(
                page,
                key,
                channelLabels[index],
                index,
                179);
            AddSoundRow(
                expansion,
                key,
                channelLabels[index],
                index,
                179);
        }

        for (int index = 0; index < GameSettings.BasePersonalityCount; index++)
        {
            string personality = GameSettings.Personalities[index];
            string personalityId = index < 21 ? $"a{index:D2}" : $"s{index - 21:D2}";
            int y = 307 + index / 4 * 40;
            AddSoundRow(
                page,
                personality.ToLowerInvariant(),
                personality,
                index % 4,
                y,
                personalityId);
        }

        for (int index = 0; index < GameSettings.ExpansionVoiceIds.Length; index++)
        {
            string personality = GameSettings.Personalities[GameSettings.BasePersonalityCount + index];
            string id = GameSettings.ExpansionVoiceIds[index];
            string fileName = FormattableString.Invariant($"sp_16_02_{index + 1:D2}.tga");
            if (Assets.Instance.Texture($"jg2p05_{id}_01", fileName) is not { } art)
            {
                continue;
            }

            // The native sprite includes the name, checkbox outline, and slider track.
            var origin = new Vector2(96 + index % 4 * 280, 288 + index / 4 * 40);
            AddSprite(expansion, new Rect2(origin, art.GetSize()), art);
            AddSoundControls(
                expansion,
                personality.ToLowerInvariant(),
                personality,
                origin + new Vector2(56, 0),
                origin + new Vector2(107, 19),
                id);
        }

        AddPageButton(
            page,
            new Rect2(
                1040,
                560,
                152,
                40),
            "sp_16_01_01.bmp",
            "sp_16_01_02.bmp",
            SoundExpansionPage);
        AddPageButton(
            expansion,
            new Rect2(
                1040,
                560,
                152,
                40),
            "sp_16_01_01.bmp",
            "sp_16_01_02.bmp",
            1);
    }

    private void AddSoundRow(
        Control page,
        string key,
        string label,
        int column,
        int y,
        string personalityId = "")
    {
        int x = 148 + column * 280;
        AddSoundControls(
            page,
            key,
            label,
            new Vector2(x, y - 16),
            new Vector2(x + 55, y),
            personalityId);
    }

    private void AddSoundControls(
        Control page,
        string key,
        string label,
        Vector2 checkboxPosition,
        Vector2 sliderStart,
        string personalityId)
    {
        AddCheckbox(
            page,
            "sound",
            key + "_enabled",
            label + " enabled",
            checkboxPosition);
        var slider = AddSlider(
            page,
            "sound",
            key + "_volume",
            label + " volume",
            sliderStart,
            128,
            "sp_16_00_05.tga");
        if (key is "effects" or "intimate_effects" || personalityId.Length > 0)
        {
            slider.DragStarted += () =>
            {
                _previewDragging = true;
                QueuePreview(key, personalityId);
            };
            slider.DragEnded += _ => _previewDragging = false;
            slider.ValueChanged += _ =>
            {
                if (!_previewDragging && !(_previewKey == key && _preview.Playing))
                {
                    QueuePreview(key, personalityId);
                }
            };
        }
    }

    private void BuildAdditional()
    {
        Control first = _pages[3];
        AddCheckRows(first, "additional", AdditionalOneToggles);
        AddSlider(
            first,
            "additional",
            "background_voice_volume",
            "NPC background voice volume",
            new Vector2(451, 210),
            128,
            "sp_16_00_05.tga");
        AddNumber(
            first,
            "pc_speed",
            "PC movement speed",
            new Vector2(526, 447),
            decimalValue: true);
        AddNumber(
            first,
            "npc_speed",
            "NPC movement speed",
            new Vector2(526, 511),
            decimalValue: true);
        AddNumber(
            first,
            "global_speed",
            "Global speed",
            new Vector2(1090, 191),
            decimalValue: true);
        AddNumber(
            first,
            "period_minutes",
            "Period length in minutes",
            new Vector2(1090, 255));
        string[] pregnancyLabels = ["Normal", "Safe", "Risky"];
        for (int index = 0; index < pregnancyLabels.Length; index++)
        {
            AddChoice(
                first,
                "pregnancy_chance",
                pregnancyLabels[index],
                index,
                new Vector2(1005 + index * 56, 320),
                $"sp_16_00_{12 + index:D2}.bmp");
        }

        AddChoice(
            first,
            "force_condom",
            "On",
            true,
            new Vector2(1005, 385),
            "sp_16_00_15.bmp");
        AddChoice(
            first,
            "force_condom",
            "Off",
            false,
            new Vector2(1061, 385),
            "sp_16_00_16.bmp");

        int[] columnPositions = [400, 766, 1133];
        for (int column = 0; column < AdditionalTwoColumns.Length; column++)
        {
            for (int row = 0; row < AdditionalTwoColumns[column].Length; row++)
            {
                string key = AdditionalTwoColumns[column][row];
                AddCheckbox(
                    _pages[4],
                    "additional",
                    key,
                    key.Capitalize(),
                    new Vector2(columnPositions[column], 191 + row * 64));
            }
        }

        Control third = _pages[5];
        AddCheckRows(third, "additional",
        [
            ("prevent_npc_going_home", "Prevent NPCs from going home", 400, 191),
            ("disable_training_study_and_clubs", "Disable training, studying and club actions", 400, 255),
            ("always_accept_pc_action", "999% response to PC's action", 964, 319),
            ("max_training_bonus", "Maximum training bonus for PC", 964, 383),
            ("skip_intimate_scene", "Skip H scene", 964, 447),
            ("everyone_in_mood", "Everyone in H mood", 964, 511),
        ]);
        for (int index = 0; index < GameSettings.RelationshipRates.Length; index++)
        {
            string rate = GameSettings.RelationshipRates[index];
            string label = rate.Capitalize();
            bool leftColumn = index < 4;
            int rowY = leftColumn ? 319 + index * 64 : 191 + (index - 4) * 64;
            AddCheckbox(
                third,
                "additional",
                rate + "_enabled",
                "Override " + label,
                new Vector2(leftColumn ? 400 : 964, rowY));
            AddNumber(
                third,
                rate,
                label + " point ratio",
                new Vector2(leftColumn ? 526 : 1090, rowY));
        }

        for (int index = 3; index < 6; index++)
        {
            AddPageButton(
                _pages[index],
                new Rect2(
                    1048,
                    91,
                    136,
                    32),
                "sp_16_03_01.tga",
                "sp_16_03_02.tga",
                3 + (index - 2) % 3);
        }
    }

    private void AddPageButton(
        Control page,
        Rect2 bounds,
        string normal,
        string hover,
        int destination)
    {
        var button = new TextureButton
        {
            Name = "NextPage",
            AccessibilityName = "Next page",
            IgnoreTextureSize = true,
            StretchMode = TextureButton.StretchModeEnum.Scale,
            TextureNormal = _textures[normal],
            TextureHover = _textures[hover],
        };
        button.FocusEntered += () => button.TextureNormal = _textures[hover];
        button.FocusExited += () => button.TextureNormal = _textures[normal];
        Place(page, button, bounds);
        button.Pressed += () => Navigate(destination);
    }

    private void BuildNavigation()
    {
        string[] tabLabels = ["System", "Sound", "Shortcuts", "Additional"];
        for (int index = 0; index < tabLabels.Length; index++)
        {
            int tabIndex = index;
            string label = tabLabels[index];
            var tab = AddButton(
                this,
                "Tab" + label,
                label,
                new Rect2(
                    704 + index * 144,
                    24,
                    136,
                    40));
            AddHighlight(tab, "sp_16_00_03.bmp");
            tab.Pressed += () => SelectTab(tabIndex);
        }

        var quit = AddFooterButton("Quit", 8, "sp_07_01_00.tga");
        var title = AddFooterButton("Title", 80, "sp_07_01_01.tga");
        var load = AddFooterButton("Load", 152, "sp_07_01_03.tga");
        quit.Pressed += () => FooterActionRequested?.Invoke("quit", quit);
        title.Pressed += () => FooterActionRequested?.Invoke("title", title);
        load.Pressed += () => FooterActionRequested?.Invoke("load", load);
        _reset = AddFooterButton("Reset", 1152, "sp_07_01_04.tga");
        _reset.Pressed += ResetTab;
        var back = AddFooterButton("Back", 1224, "sp_07_01_08.tga");
        back.Pressed += () => CloseSettings();
    }

    private Button AddFooterButton(string label, int x, string art)
    {
        var button = AddButton(
            this,
            label,
            label,
            new Rect2(
                x,
                664,
                48,
                48));
        AddSprite(button, new Rect2(
            0,
            0,
            48,
            48), art);
        AddHighlight(button, "sp_07_02_00.bmp");

        return button;
    }

    private void AddHighlight(Button button, string art)
    {
        var highlight = AddSprite(button, new Rect2(Vector2.Zero, button.Size), art);
        highlight.Material = _highlightMaterial;
        highlight.Hide();
        button.MouseEntered += highlight.Show;
        button.MouseExited += () => highlight.Visible = button.HasFocus();
        button.FocusEntered += highlight.Show;
        button.FocusExited += () => highlight.Visible = button.IsHovered();
    }

    private void AddCheckRows(Control page, string group, (string Key, string Label, int X, int Y)[] rows)
    {
        foreach (var (key, label, x, y) in rows)
        {
            AddCheckbox(
                page,
                group,
                key,
                label,
                new Vector2(x, y));
        }
    }

    private void AddCheckbox(
        Control page,
        string group,
        string key,
        string label,
        Vector2 position)
    {
        var button = AddButton(
            page,
            key,
            label,
            new Rect2(position, new Vector2(32, 32)));
        button.ToggleMode = true;
        var mark = AddSprite(button, new Rect2(
            0,
            0,
            32,
            32), "sp_16_00_04.tga");
        Bind(
            group,
            key,
            () =>
        {
            bool enabled = _settings.GetValue(group, key).AsBool();
            button.SetPressedNoSignal(enabled);
            mark.Visible = enabled;
        });
        button.Toggled += enabled =>
        {
            _settings.SetValue(group, key, enabled);
            PlayCue(enabled ? "dse_00_00.wav" : "dse_00_12.wav");
        };
    }

    private HSlider AddSlider(
        Control page,
        string group,
        string key,
        string label,
        Vector2 start,
        int length,
        string art)
    {
        var slider = new HSlider
        {
            Name = key,
            AccessibilityName = label,
            MaxValue = 100,
            Step = 1,
            Scrollable = false,
        };
        Texture2D grabber = _textures[art];
        foreach (string icon in new[]
        {
            "grabber",
            "grabber_highlight",
            "grabber_disabled"
        })
        {
            slider.AddThemeIconOverride(icon, grabber);
        }

        foreach (string style in new[]
        {
            "slider",
            "grabber_area",
            "grabber_area_highlight",
            "focus"
        })
        {
            slider.AddThemeStyleboxOverride(style, _emptyStyle);
        }

        Vector2 grabberSize = grabber.GetSize();
        Place(page, slider, new Rect2(start - grabberSize / 2f, new Vector2(length, 0) + grabberSize));
        Bind(
            group,
            key,
            () => slider.SetValueNoSignal(_settings.GetValue(group, key).AsDouble()));
        slider.ValueChanged += value => _settings.SetValue(group, key, value);

        return slider;
    }

    private void AddNumber(
        Control page,
        string key,
        string label,
        Vector2 position,
        bool decimalValue = false)
    {
        var field = new LineEdit
        {
            Name = key,
            AccessibilityName = label,
            Alignment = HorizontalAlignment.Center,
            MaxLength = 8,
        };
        field.AddThemeFontSizeOverride("font_size", NumberFontSize);
        field.AddThemeConstantOverride("caret_width", 3);
        field.AddThemeColorOverride("font_color", Colors.White);
        field.AddThemeColorOverride("font_selected_color", Colors.White);
        field.AddThemeColorOverride("selection_color", new Color(
            1,
            1,
            1,
            0.18f));
        field.AddThemeStyleboxOverride("normal", _numberStyle);
        field.AddThemeStyleboxOverride("focus", _emptyStyle);
        Place(page, field, new Rect2(position, new Vector2(75, 30)));

        void Refresh()
        {
            Variant value = _settings.GetValue("additional", key);
            field.Text = decimalValue
                ? value.AsDouble().ToString("F1", CultureInfo.InvariantCulture)
                : value.AsInt32().ToString(CultureInfo.InvariantCulture);
        }

        Bind("additional", key, Refresh);
        field.FocusEntered += field.Clear;
        field.FocusExited += () =>
        {
            string text = field.Text.StripEdges();
            if (decimalValue && double.TryParse(
                text,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out double number))
            {
                _settings.SetValue("additional", key, number);
            }
            else if (!decimalValue && int.TryParse(
                text,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int integer))
            {
                _settings.SetValue("additional", key, integer);
            }

            Refresh();
        };
        field.TextSubmitted += _ => field.ReleaseFocus();
    }

    private void AddChoice(
        Control page,
        string key,
        string label,
        Variant value,
        Vector2 position,
        string art)
    {
        var button = AddButton(
            page,
            key + label,
            key.Capitalize() + " " + label,
            new Rect2(position, new Vector2(54, 32)));
        var selected = AddSprite(button, new Rect2(
            0,
            0,
            54,
            32), art);
        Bind(
            "additional",
            key,
            () => selected.Visible = _settings.GetValue("additional", key).Equals(value));
        button.Pressed += () =>
        {
            _settings.SetValue("additional", key, value);
            PlayCue();
        };
    }

    private void SelectTab(int index)
    {
        Navigate(index switch
        {
            3 => _additionalPage,
            1 => _soundPage,
            _ => index
        });
    }

    private void Navigate(int index)
    {
        if (index != _pageIndex)
        {
            ShowPage(index);
            PlayCue();
        }
    }

    private void ShowPage(int index)
    {
        if (PageGroups[_pageIndex] == "sound" && index != _pageIndex)
        {
            StopPreview();
        }

        _pages[_pageIndex].Hide();
        _pageIndex = index;
        if (PageGroups[index] == "additional")
        {
            _additionalPage = index;
        }
        else if (PageGroups[index] == "sound")
        {
            _soundPage = index;
        }

        _pages[index].Show();
        _reset.Visible = index != 2;
    }

    private void ResetTab()
    {
        _settings.ResetGroup(PageGroups[_pageIndex]);
        PlayCue();
    }

    private void PlayCue(string fileName = "dse_00_00.wav")
    {
        if (Assets.Instance.Sound(fileName) is { } sound)
        {
            _cue.Stream = sound;
            _cue.VolumeDb = _settings.ChannelVolumeDb("effects");
            _cue.Play();
        }
    }

    private void QueuePreview(string key, string personalityId)
    {
        if (!_previewPending)
        {
            _previewPending = true;
            CallDeferred(MethodName.PlayVolumePreview, key, personalityId);
        }
    }

    private void PlayVolumePreview(string key, string personalityId)
    {
        _previewPending = false;
        if (PageGroups[_pageIndex] != "sound" || !IsVisibleInTree())
        {
            return;
        }

        var assets = Assets.Instance;
        AudioStream? next;
        if (personalityId.Length > 0)
        {
            var candidates = new List<AudioStream>();
            foreach (string suffix in new[]
            {
                "",
                "_k0_000_14_00",
                "_k0_001_00_00"
            })
            {
                if (assets.Voice(personalityId, suffix) is { } voice)
                {
                    candidates.Add(voice);
                }
            }
            if (candidates.Count == 0)
            {
                return;
            }

            if (candidates.Count > 1 && _preview.Stream is { } stream)
            {
                candidates.Remove(stream);
            }

            next = candidates[GD.RandRange(0, candidates.Count - 1)];
        }
        else
        {
            next = assets.Sound(key == "intimate_effects" ? "hse_01_00.wav" : "dse_00_01.wav");
        }

        if (next is null)
        {
            return;
        }

        _preview.Stop();
        _preview.Stream = next;
        _previewKey = key;
        UpdatePreviewVolume();
        _preview.Play();
    }

    private void UpdatePreviewVolume()
    {
        if (_previewKey is "effects" or "intimate_effects")
        {
            _preview.VolumeDb = _settings.ChannelVolumeDb(_previewKey);
        }
        else if (_previewKey.Length > 0)
        {
            float gain = _settings.GetValue("sound", _previewKey + "_volume").AsSingle() / 100f;
            if (!_settings.GetValue("sound", _previewKey + "_enabled").AsBool())
            {
                gain = 0f;
            }

            _preview.VolumeDb = _settings.ChannelVolumeDb("voice", gain);
        }
    }

    private void StopPreview()
    {
        _preview.Stop();
        _previewKey = "";
        _previewDragging = false;
    }

    private void Bind(string group, string key, Action update)
    {
        var id = (group, key);
        if (!_bindings.TryGetValue(id, out var updates))
        {
            updates = new List<Action>();
            _bindings.Add(id, updates);
        }
        updates.Add(update);
        update();
    }

    private void RefreshBinding(string group, string key)
    {
        if (_bindings.TryGetValue((group, key), out var updates))
        {
            foreach (Action update in updates)
            {
                update();
            }
        }
        if (group == "sound")
        {
            UpdatePreviewVolume();
        }
    }

    private Button AddButton(
        Control parent,
        string id,
        string label,
        Rect2 bounds)
    {
        var button = new Button
        {
            Name = id,
            AccessibilityName = label
        };
        foreach (string style in new[]
        {
            "normal",
            "pressed",
            "disabled",
            "hover",
            "focus"
        })
        {
            button.AddThemeStyleboxOverride(style, _emptyStyle);
        }

        Place(parent, button, bounds);

        return button;
    }

    private TextureRect AddSprite(Control parent, Rect2 bounds, string fileName)
    {
        return AddSprite(parent, bounds, _textures[fileName]);
    }

    private static TextureRect AddSprite(Control parent, Rect2 bounds, Texture2D texture)
    {
        var sprite = new TextureRect
        {
            Texture = texture,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        Place(parent, sprite, bounds);

        return sprite;
    }

    private static void Place(Control parent, Control control, Rect2 bounds)
    {
        parent.AddChild(control);
        control.Position = bounds.Position;
        control.Size = bounds.Size;
    }

    private void ShowMissingArt()
    {
        var backdrop = new ColorRect
        {
            Color = new Color(0.04f, 0.07f, 0.14f)
        };
        Place(this, backdrop, new Rect2(
            0,
            0,
            1280,
            720));
        var message = new Label
        {
            Text = "Settings artwork is missing from the AA2 data folder beside the executable.",
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        Place(this, message, new Rect2(
            0,
            315,
            1280,
            40));
        var back = new Button
        {
            Text = "Back"
        };
        Place(this, back, new Rect2(
            580,
            365,
            120,
            40));
        back.Pressed += () => CloseSettings();
        back.GrabFocus();
    }
}
