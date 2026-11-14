using System.Globalization;
using Godot;

public partial class SettingsScreen : Control
{
    private enum SettingsPage
    {
        System = 0,
        Sound = 1,
        Shortcuts = 2,
        AdditionalOne = 3,
        AdditionalTwo = 4,
        AdditionalThree = 5,
        SoundExpansion = 6,
    }

    public event Action<bool>? Closed;
    public event Action<MenuAction, Control>? FooterActionRequested;

    private enum SettingsGroup
    {
        None = 0,
        System = 1,
        Sound = 2,
        Additional = 3,
    }

    private const int NumberStyleRightMargin = 6;
    private const int NumberStyleBottomMargin = 8;
    private const int BoyOpacitySliderLength = 176;
    private const int BoyColorFirstX = 798;
    private const int BoyColorColumnStep = 111;
    private const int BoyColorSliderY = 484;
    private const int BoyColorSliderLength = 88;
    private const int FirstBoyColorSliderArt = 9;
    private const int MainSoundRowY = 179;
    private const int OriginalAVoiceCount = 21;
    private const int PersonalitySoundTop = 307;
    private const int SoundColumns = 4;
    private const int SoundRowStep = 40;
    private const int SoundColumnStep = 280;
    private const int ExpansionSoundLeft = 96;
    private const int ExpansionSoundTop = 288;
    private const int SoundRowLeft = 148;
    private const int SoundCheckboxTopOffset = 16;
    private const int SoundSliderLeftOffset = 55;
    private const int SoundSliderLength = 128;
    private const int PregnancyChoiceLeft = 1005;
    private const int PregnancyChoiceStep = 56;
    private const int PregnancyChoiceTop = 320;
    private const int FirstPregnancyChoiceArt = 12;
    private const int AdditionalToggleTop = 191;
    private const int AdditionalToggleRowStep = 64;
    private const int RelationshipLeftCount = 4;
    private const int RelationshipLeftTop = 319;
    private const int RelationshipRightTop = 191;
    private const int RelationshipLeftCheckX = 400;
    private const int RelationshipRightCheckX = 964;
    private const int RelationshipLeftNumberX = 526;
    private const int RelationshipRightNumberX = 1090;
    private const int SettingsTabLeft = 704;
    private const int SettingsTabStep = 144;
    private const int SettingsTabTop = 24;
    private const int SettingsTabWidth = 136;
    private const int SettingsTabHeight = 40;
    private const int SettingsQuitX = 8;
    private const int SettingsTitleX = 80;
    private const int SettingsLoadX = 152;
    private const int SettingsResetX = 1152;
    private const int SettingsBackX = 1224;
    private const int SettingsFooterY = 664;
    private const int SettingsFooterSize = 48;
    private const int NumberInputMaximumLength = 8;
    private const int NumberInputCaretWidth = 3;
    private const float NumberSelectionOpacity = .18f;
    private static readonly Vector2 BoyOpacitySliderStart = new(896, 431);
    private static readonly Vector2 ExpansionCheckboxOffset = new(56, 0);
    private static readonly Vector2 ExpansionSliderOffset = new(107, 19);
    private static readonly Vector2 BackgroundVoiceSliderStart = new(451, 210);
    private static readonly Vector2 PcSpeedNumberPosition = new(526, 447);
    private static readonly Vector2 NpcSpeedNumberPosition = new(526, 511);
    private static readonly Vector2 GlobalSpeedNumberPosition = new(1090, 191);
    private static readonly Vector2 PeriodNumberPosition = new(1090, 255);
    private static readonly Vector2 ProtectionOnPosition = new(1005, 385);
    private static readonly Vector2 ProtectionOffPosition = new(1061, 385);
    private static readonly Vector2 SettingsCheckboxSize = new(32, 32);
    private static readonly Vector2 SettingsNumberSize = new(75, 30);
    private static readonly Vector2 SettingsChoiceSize = new(54, 32);
    private static readonly Rect2 SettingsFrameBounds = new(
        0,
        0,
        1280,
        720);
    private static readonly Rect2 BoyOpacityPreviewBounds = new(
        1130,
        398,
        40,
        40);
    private static readonly Rect2 BoyColorPreviewBounds = new(
        1130,
        462,
        40,
        40);
    private static readonly Rect2 BoyPreviewFrameBounds = new(
        1128,
        392,
        48,
        112);
    private static readonly Rect2 SoundPageSwitchBounds = new(
        1040,
        560,
        152,
        40);
    private static readonly Rect2 AdditionalPageSwitchBounds = new(
        1048,
        91,
        136,
        32);
    private static readonly Rect2 SettingsFooterIconBounds = new(
        0,
        0,
        48,
        48);
    private static readonly Rect2 SettingsCheckboxMarkBounds = new(
        0,
        0,
        32,
        32);
    private static readonly Rect2 SettingsChoiceMarkBounds = new(
        0,
        0,
        54,
        32);
    private static readonly Rect2 MissingSettingsMessageBounds = new(
        0,
        315,
        1280,
        40);
    private static readonly Rect2 MissingSettingsBackBounds = new(
        580,
        365,
        120,
        40);
    private const int AdditionalPageCount = 3;
    private const int NumberFontSize = 20;
    private const float PercentageScale = 100f;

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
    private static readonly SettingsGroup[] PageGroups =
    [
        SettingsGroup.System,
        SettingsGroup.Sound,
        SettingsGroup.None,
        SettingsGroup.Additional,
        SettingsGroup.Additional,
        SettingsGroup.Additional,
        SettingsGroup.Sound,
    ];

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
        ContentMarginRight = NumberStyleRightMargin,
        ContentMarginBottom = NumberStyleBottomMargin
    };
    private SettingsPage _pageIndex;
    private SettingsPage _additionalPage = SettingsPage.AdditionalOne;
    private SettingsPage _soundPage = SettingsPage.Sound;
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
            AddSprite(page, SettingsFrameBounds, PageArt[index]);
            _pages.Add(page);
        }

        BuildSystem();
        BuildSound();
        BuildAdditional();
        BuildNavigation();
        _settings.ValueChanged += RefreshBinding;
        ShowPage(SettingsPage.System);
    }

    public override void _ExitTree()
    {
        _settings.ValueChanged -= RefreshBinding;
    }

    internal void ShowShortcuts()
    {
        ShowPage(SettingsPage.Shortcuts);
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
        Control page = _pages[(int)SettingsPage.System];
        AddCheckRows(page, "system", SystemToggles);
        AddSlider(
            page,
            "system",
            "boy_opacity",
            "Transparency when activated",
            BoyOpacitySliderStart,
            BoyOpacitySliderLength,
            "sp_16_00_05.tga");
        string[] colorChannels = ["red", "green", "blue"];
        for (int index = 0; index < colorChannels.Length; index++)
        {
            string channel = colorChannels[index];
            global::Godot.Control computedPage = page;
            string computedKey = "boy_" + channel;
            string computedLabel = "Set color " + channel;
            float computedX4 = BoyColorFirstX + index * BoyColorColumnStep;
            global::Godot.Vector2 computedStart = new Vector2(computedX4, BoyColorSliderY);
            string computedArt = $"sp_16_00_{FirstBoyColorSliderArt + index:D2}.tga";
            AddSlider(
                computedPage,
                "system",
                computedKey,
                computedLabel,
                computedStart,
                BoyColorSliderLength,
                computedArt);
        }

        var opacity = AddSprite(page, BoyOpacityPreviewBounds, "sp_16_00_07.bmp");
        opacity.Name = "OpacityPreview";
        var color = AddSprite(page, BoyColorPreviewBounds, "sp_16_00_08.bmp");
        color.Name = "ColorPreview";
        AddSprite(page, BoyPreviewFrameBounds, "sp_16_00_06.tga");

        void UpdatePreview()
        {
            float red = _settings.GetValue("system", "boy_red").AsSingle() / PercentageScale;
            float green = _settings.GetValue("system", "boy_green").AsSingle() / PercentageScale;
            float blue = _settings.GetValue("system", "boy_blue").AsSingle() / PercentageScale;
            color.Modulate = new Color(red, green, blue);
            Color tint = opacity.Modulate;
            tint.A = _settings.GetValue("system", "boy_opacity").AsSingle() / PercentageScale;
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
            Bind(
                "system",
                key,
                UpdatePreview);
        }
    }

    private void BuildSound()
    {
        Control page = _pages[(int)SettingsPage.Sound];
        Control expansion = _pages[(int)SettingsPage.SoundExpansion];
        string[] channelLabels = ["BGM", "Voice", "Sound", "H sound"];
        for (int index = 0; index < GameSettings.SoundChannels.Length; index++)
        {
            string key = GameSettings.SoundChannels[index];
            AddSoundRow(
                page,
                key,
                channelLabels[index],
                index,
                MainSoundRowY);
            AddSoundRow(
                expansion,
                key,
                channelLabels[index],
                index,
                MainSoundRowY);
        }

        for (int index = 0; index < GameSettings.BasePersonalityCount; index++)
        {
            string personality = GameSettings.Personalities[index];
            string personalityId = index < OriginalAVoiceCount ? $"a{index:D2}" : $"s{index - OriginalAVoiceCount:D2}";
            int y = PersonalitySoundTop + index / SoundColumns * SoundRowStep;
            global::Godot.Control computedPage2 = page;
            string computedKey2 = personality.ToLowerInvariant();
            string computedLabel2 = personality;
            int computedColumn = index % SoundColumns;
            AddSoundRow(
                computedPage2,
                computedKey2,
                computedLabel2,
                computedColumn,
                y,
                personalityId);
        }

        for (int index = 0; index < GameSettings.ExpansionVoiceIds.Length; index++)
        {
            string personality = GameSettings.Personalities[GameSettings.BasePersonalityCount + index];
            string id = GameSettings.ExpansionVoiceIds[index];
            global::System.FormattableString computedFormattable = $"sp_16_02_{index + 1:D2}.tga";
            string fileName = FormattableString.Invariant(computedFormattable);
            var assets = Assets.Instance;
            string voicePack = $"jg2p05_{id}_01";
            if (assets.Texture(voicePack, fileName) is not { } art)
            {
                continue;
            }

            // The native sprite includes the name, checkbox outline, and slider track.
            float computedX = ExpansionSoundLeft + index % SoundColumns * SoundColumnStep;
            float computedY = ExpansionSoundTop + index / SoundColumns * SoundRowStep;
            var origin = new Vector2(computedX, computedY);
            global::Godot.Control computedParent = expansion;
            global::Godot.Vector2 computedPosition5 = origin;
            global::Godot.Vector2 computedSize2 = art.GetSize();
            global::Godot.Rect2 computedBounds = new Rect2(computedPosition5, computedSize2);
            AddSprite(computedParent, computedBounds, art);
            global::Godot.Control computedPage3 = expansion;
            string computedKey3 = personality.ToLowerInvariant();
            string computedLabel3 = personality;
            global::Godot.Vector2 computedCheckboxPosition = origin + ExpansionCheckboxOffset;
            global::Godot.Vector2 computedSliderStart = origin + ExpansionSliderOffset;
            AddSoundControls(
                computedPage3,
                computedKey3,
                computedLabel3,
                computedCheckboxPosition,
                computedSliderStart,
                id);
        }

        AddPageButton(
            page,
            SoundPageSwitchBounds,
            "sp_16_01_01.bmp",
            "sp_16_01_02.bmp",
            SettingsPage.SoundExpansion);
        AddPageButton(
            expansion,
            SoundPageSwitchBounds,
            "sp_16_01_01.bmp",
            "sp_16_01_02.bmp",
            SettingsPage.Sound);
    }

    private void AddSoundRow(
        Control page,
        string key,
        string label,
        int column,
        int y,
        string personalityId = "")
    {
        int x = SoundRowLeft + column * SoundColumnStep;
        global::Godot.Control computedPage4 = page;
        string computedKey4 = key;
        string computedLabel4 = label;
        float computedX5 = x;
        float computedY4 = y - SoundCheckboxTopOffset;
        global::Godot.Vector2 computedCheckboxPosition2 = new Vector2(computedX5, computedY4);
        float computedX6 = x + SoundSliderLeftOffset;
        global::Godot.Vector2 computedSliderStart2 = new Vector2(computedX6, y);
        AddSoundControls(
            computedPage4,
            computedKey4,
            computedLabel4,
            computedCheckboxPosition2,
            computedSliderStart2,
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
        global::Godot.Control computedPage5 = page;
        string computedKey5 = key + "_enabled";
        string computedLabel5 = label + " enabled";
        AddCheckbox(
            computedPage5,
            "sound",
            computedKey5,
            computedLabel5,
            checkboxPosition);
        global::Godot.Control computedPage6 = page;
        string computedKey6 = key + "_volume";
        string computedLabel6 = label + " volume";
        var slider = AddSlider(
            computedPage6,
            "sound",
            computedKey6,
            computedLabel6,
            sliderStart,
            SoundSliderLength,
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
        Control first = _pages[(int)SettingsPage.AdditionalOne];
        AddCheckRows(first, "additional", AdditionalOneToggles);
        AddSlider(
            first,
            "additional",
            "background_voice_volume",
            "NPC background voice volume",
            BackgroundVoiceSliderStart,
            SoundSliderLength,
            "sp_16_00_05.tga");
        AddNumber(
            first,
            "pc_speed",
            "PC movement speed",
            PcSpeedNumberPosition,
            decimalValue: true);
        AddNumber(
            first,
            "npc_speed",
            "NPC movement speed",
            NpcSpeedNumberPosition,
            decimalValue: true);
        AddNumber(
            first,
            "global_speed",
            "Global speed",
            GlobalSpeedNumberPosition,
            decimalValue: true);
        AddNumber(
            first,
            "period_minutes",
            "Period length in minutes",
            PeriodNumberPosition);
        string[] pregnancyLabels = ["Normal", "Safe", "Risky"];
        for (int index = 0; index < pregnancyLabels.Length; index++)
        {
            global::Godot.Control computedPage7 = first;
            string computedLabel7 = pregnancyLabels[index];
            global::Godot.Variant computedValue = index;
            float computedX7 = PregnancyChoiceLeft + index * PregnancyChoiceStep;
            global::Godot.Vector2 computedPosition = new Vector2(computedX7, PregnancyChoiceTop);
            string computedArt2 = $"sp_16_00_{FirstPregnancyChoiceArt + index:D2}.bmp";
            AddChoice(
                computedPage7,
                "pregnancy_chance",
                computedLabel7,
                computedValue,
                computedPosition,
                computedArt2);
        }

        AddChoice(
            first,
            "force_condom",
            "On",
            true,
            ProtectionOnPosition,
            "sp_16_00_15.bmp");
        AddChoice(
            first,
            "force_condom",
            "Off",
            false,
            ProtectionOffPosition,
            "sp_16_00_16.bmp");

        int[] columnPositions = [400, 766, 1133];
        for (int column = 0; column < AdditionalTwoColumns.Length; column++)
        {
            for (int row = 0; row < AdditionalTwoColumns[column].Length; row++)
            {
                string key = AdditionalTwoColumns[column][row];
                global::Godot.Control computedPage8 = _pages[(int)SettingsPage.AdditionalTwo];
                string computedKey7 = key;
                string computedLabel8 = key.Capitalize();
                float computedX8 = columnPositions[column];
                float computedY5 = AdditionalToggleTop + row * AdditionalToggleRowStep;
                global::Godot.Vector2 computedPosition2 = new Vector2(computedX8, computedY5);
                AddCheckbox(
                    computedPage8,
                    "additional",
                    computedKey7,
                    computedLabel8,
                    computedPosition2);
            }
        }

        Control third = _pages[(int)SettingsPage.AdditionalThree];
        (string Key, string Label, int X, int Y)[] thirdToggles =
        [
            ("prevent_npc_going_home", "Prevent NPCs from going home", 400, 191),
            ("disable_training_study_and_clubs", "Disable training, studying and club actions", 400, 255),
            ("always_accept_pc_action", "999% response to PC's action", 964, 319),
            ("max_training_bonus", "Maximum training bonus for PC", 964, 383),
            ("skip_intimate_scene", "Skip H scene", 964, 447),
            ("everyone_in_mood", "Everyone in H mood", 964, 511),
        ];
        AddCheckRows(third, "additional", thirdToggles);
        for (int index = 0; index < GameSettings.RelationshipRates.Length; index++)
        {
            string rate = GameSettings.RelationshipRates[index];
            string label = rate.Capitalize();
            bool leftColumn = index < RelationshipLeftCount;
            int rowY = leftColumn ? RelationshipLeftTop + index * AdditionalToggleRowStep : RelationshipRightTop + (index - RelationshipLeftCount) * AdditionalToggleRowStep;
            global::Godot.Control computedPage9 = third;
            string computedKey8 = rate + "_enabled";
            string computedLabel9 = "Override " + label;
            float computedX9 = leftColumn ? RelationshipLeftCheckX : RelationshipRightCheckX;
            global::Godot.Vector2 computedPosition3 = new Vector2(computedX9, rowY);
            AddCheckbox(
                computedPage9,
                "additional",
                computedKey8,
                computedLabel9,
                computedPosition3);
            global::Godot.Control computedPage10 = third;
            string computedKey9 = rate;
            string computedLabel10 = label + " point ratio";
            float computedX10 = leftColumn ? RelationshipLeftNumberX : RelationshipRightNumberX;
            global::Godot.Vector2 computedPosition4 = new Vector2(computedX10, rowY);
            AddNumber(
                computedPage10,
                computedKey9,
                computedLabel10,
                computedPosition4);
        }

        for (int index = (int)SettingsPage.AdditionalOne; index <= (int)SettingsPage.AdditionalThree; index++)
        {
            global::Godot.Control computedPage11 = _pages[index];
            global::Godot.Rect2 computedBounds2 = AdditionalPageSwitchBounds;
            var computedDestination = (SettingsPage)((int)SettingsPage.AdditionalOne + (index - (int)SettingsPage.Shortcuts) % AdditionalPageCount);
            AddPageButton(
                computedPage11,
                computedBounds2,
                "sp_16_03_01.tga",
                "sp_16_03_02.tga",
                computedDestination);
        }
    }

    private void AddPageButton(
        Control page,
        Rect2 bounds,
        string normal,
        string hover,
        SettingsPage destination)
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
            var tabIndex = (SettingsPage)index;
            string label = tabLabels[index];
            global::Godot.Control computedParent2 = this;
            string computedId = "Tab" + label;
            string computedLabel11 = label;
            float computedX11 = SettingsTabLeft + index * SettingsTabStep;
            global::Godot.Rect2 computedBounds3 = new Rect2(
                computedX11,
                SettingsTabTop,
                SettingsTabWidth,
                SettingsTabHeight);
            var tab = AddButton(
                computedParent2,
                computedId,
                computedLabel11,
                computedBounds3);
            AddHighlight(tab, "sp_16_00_03.bmp");
            tab.Pressed += () => SelectTab(tabIndex);
        }

        var quit = AddFooterButton("Quit", SettingsQuitX, "sp_07_01_00.tga");
        var title = AddFooterButton("Title", SettingsTitleX, "sp_07_01_01.tga");
        var load = AddFooterButton("Load", SettingsLoadX, "sp_07_01_03.tga");
        quit.Pressed += () => FooterActionRequested?.Invoke(MenuAction.Quit, quit);
        title.Pressed += () => FooterActionRequested?.Invoke(MenuAction.Title, title);
        load.Pressed += () => FooterActionRequested?.Invoke(MenuAction.Load, load);
        _reset = AddFooterButton("Reset", SettingsResetX, "sp_07_01_04.tga");
        _reset.Pressed += ResetSettings;
        var back = AddFooterButton("Back", SettingsBackX, "sp_07_01_08.tga");
        back.Pressed += () => CloseSettings();
    }

    private Button AddFooterButton(string label, int x, string art)
    {
        var bounds = new Rect2(
            x,
            SettingsFooterY,
            SettingsFooterSize,
            SettingsFooterSize);
        var button = AddButton(
            this,
            label,
            label,
            bounds);
        AddSprite(button, SettingsFooterIconBounds, art);
        AddHighlight(button, "sp_07_02_00.bmp");

        return button;
    }

    private void AddHighlight(Button button, string art)
    {
        var bounds = new Rect2(Vector2.Zero, button.Size);
        var highlight = AddSprite(button, bounds, art);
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
            var position = new Vector2(x, y);
            AddCheckbox(
                page,
                group,
                key,
                label,
                position);
        }
    }

    private void AddCheckbox(
        Control page,
        string group,
        string key,
        string label,
        Vector2 position)
    {
        var bounds = new Rect2(position, SettingsCheckboxSize);
        var button = AddButton(
            page,
            key,
            label,
            bounds);
        button.ToggleMode = true;
        var mark = AddSprite(button, SettingsCheckboxMarkBounds, "sp_16_00_04.tga");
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
            string computedFileName = enabled ? "dse_00_00.wav" : "dse_00_12.wav";
            PlayCue(computedFileName);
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
            MaxValue = PercentageScale,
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
        global::Godot.Control computedParent3 = page;
        global::Godot.Control computedControl = slider;
        global::Godot.Vector2 computedPosition6 = start - grabberSize / 2f;
        global::Godot.Vector2 computedSize3 = new Vector2(length, 0) + grabberSize;
        global::Godot.Rect2 computedBounds4 = new Rect2(computedPosition6, computedSize3);
        Place(computedParent3, computedControl, computedBounds4);
        Bind(
            group,
            key,
            () =>
            {
                global::Godot.HSlider receiverSlider = slider;
                double computedValue14 = _settings.GetValue(group, key).AsDouble();
                receiverSlider.SetValueNoSignal(computedValue14);
            });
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
            MaxLength = NumberInputMaximumLength,
        };
        field.AddThemeFontSizeOverride("font_size", NumberFontSize);
        field.AddThemeConstantOverride("caret_width", NumberInputCaretWidth);
        field.AddThemeColorOverride("font_color", Colors.White);
        field.AddThemeColorOverride("font_selected_color", Colors.White);
        var selectionColor = new Color(
            1,
            1,
            1,
            NumberSelectionOpacity);
        field.AddThemeColorOverride("selection_color", selectionColor);
        field.AddThemeStyleboxOverride("normal", _numberStyle);
        field.AddThemeStyleboxOverride("focus", _emptyStyle);
        var bounds = new Rect2(position, SettingsNumberSize);
        Place(page, field, bounds);

        void Refresh()
        {
            if (field.HasFocus())
            {
                return;
            }

            Variant value = _settings.GetValue("additional", key);
            field.Text = decimalValue
                ? value.AsDouble().ToString("F1", CultureInfo.InvariantCulture)
                : value.AsInt32().ToString(CultureInfo.InvariantCulture);
        }

        Bind(
            "additional",
            key,
            Refresh);
        field.FocusEntered += field.Clear;

        void ApplyNumber(string value)
        {
            string text = value.StripEdges();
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
        }

        field.TextChanged += ApplyNumber;
        field.FocusExited += Refresh;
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
        global::Godot.Control computedParent4 = page;
        string computedId2 = key + label;
        string computedLabel12 = key.Capitalize() + " " + label;
        var bounds = new Rect2(position, SettingsChoiceSize);
        var button = AddButton(
            computedParent4,
            computedId2,
            computedLabel12,
            bounds);
        var selected = AddSprite(button, SettingsChoiceMarkBounds, art);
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

    private void SelectTab(SettingsPage index)
    {
        SettingsPage page = index switch
        {
            SettingsPage.AdditionalOne => _additionalPage,
            SettingsPage.Sound => _soundPage,
            SettingsPage.System => index,
            SettingsPage.Shortcuts => index,
            SettingsPage.AdditionalTwo => index,
            SettingsPage.AdditionalThree => index,
            SettingsPage.SoundExpansion => index,
            _ => index
        };
        Navigate(page);
    }

    private void Navigate(SettingsPage index)
    {
        if (index != _pageIndex)
        {
            ShowPage(index);
            PlayCue();
        }
    }

    private void ShowPage(SettingsPage index)
    {
        if (PageGroups[(int)_pageIndex] == SettingsGroup.Sound && index != _pageIndex)
        {
            StopPreview();
        }

        _pages[(int)_pageIndex].Hide();
        _pageIndex = index;
        switch (PageGroups[(int)index])
        {
            case SettingsGroup.Additional:
                _additionalPage = index;
                break;
            case SettingsGroup.Sound:
                _soundPage = index;
                break;
            case SettingsGroup.System:
            case SettingsGroup.None:
                break;
            default:
                throw new InvalidOperationException("Unknown settings page group.");
        }

        _pages[(int)index].Show();
        _reset.Visible = index != SettingsPage.Shortcuts;
    }

    private void ResetSettings()
    {
        GetViewport().GuiGetFocusOwner()?.ReleaseFocus();
        _settings.ResetAll();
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
        if (PageGroups[(int)_pageIndex] != SettingsGroup.Sound || !IsVisibleInTree())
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

            int maximumIndex = candidates.Count - 1;
            int index = GD.RandRange(0, maximumIndex);
            next = candidates[index];
        }
        else
        {
            string fileName = key == "intimate_effects" ? "hse_01_00.wav" : "dse_00_01.wav";
            next = assets.Sound(fileName);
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
            string volumeKey = _previewKey + "_volume";
            float gain = _settings.GetValue("sound", volumeKey).AsSingle() / PercentageScale;
            string enabledKey = _previewKey + "_enabled";
            if (!_settings.GetValue("sound", enabledKey).AsBool())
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
        updates.Add(
            update);
        update();
    }

    private void RefreshBinding(string group, string key)
    {
        var bindings = _bindings;
        var id = (group, key);
        if (bindings.TryGetValue(id, out var updates))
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
        Place(this, backdrop, SettingsFrameBounds);
        var message = new Label
        {
            Text = "Settings artwork is missing from the AA2 data folder beside the executable.",
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        Place(this, message, MissingSettingsMessageBounds);
        var back = new Button
        {
            Text = "Back"
        };
        Place(this, back, MissingSettingsBackBounds);
        back.Pressed += () => CloseSettings();
        back.GrabFocus();
    }
}
