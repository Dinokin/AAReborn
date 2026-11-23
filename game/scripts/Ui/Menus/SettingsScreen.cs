using System.Globalization;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Content.Original;
using AAReborn.Settings;
using AAReborn.Audio;

namespace AAReborn.Ui.Menus;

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
        ExtendedSave = 7,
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
    private const int PersonalitySoundTop = 307;
    private const int SoundColumns = 4;
    private const int ExpansionSoundPageSize = 30;
    private const int SoundRowStep = 40;
    private const int SoundColumnStep = 280;
    private const int PersonalitySoundLeft = 76;
    private const int PersonalityNameGap = 4;
    private const int PersonalityNameFontSize = 16;
    private const int PersonalityNameMinimumFontSize = 12;
    private const int PersonalityNameOutlineSize = 2;
    private const int PersonalitySoundTrackThickness = 2;
    private const int NoPreviewPersonality = -1;
    private const int SoundRowLeft = 148;
    private const int SoundCheckboxTopOffset = 16;
    private const int SoundSliderLeftOffset = 55;
    private const int SoundSliderLength = 128;
    private const string SoundRowsArtwork = "sp_16_00_01.bmp";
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
    private static readonly Vector2 PersonalitySoundRowSize = new(SoundColumnStep, SoundRowStep);
    private static readonly Vector2 PersonalityCheckboxPosition = new(SoundRowLeft - PersonalitySoundLeft, SoundRowStep / 2 - SoundCheckboxTopOffset);
    private static readonly Vector2 PersonalitySliderStart = new(SoundRowLeft + SoundSliderLeftOffset - PersonalitySoundLeft, SoundRowStep / 2);
    // High-resolution sprites still share the same row and control positions.
    private static readonly Rect2 ExpansionSoundArtBounds = new(20, 4, 248, 32);
    private static readonly Vector2 ExpansionCheckboxPosition = ExpansionSoundArtBounds.Position + new Vector2(56, 0);
    private static readonly Vector2 ExpansionSliderStart = ExpansionSoundArtBounds.Position + new Vector2(107, 19);
    private static readonly Vector2 PersonalityCheckboxFrameSize = new(16, 16);
    private static readonly Rect2 ExpansionSoundBounds = new(PersonalitySoundLeft, 281, SoundColumns * SoundColumnStep, (ExpansionSoundPageSize + SoundColumns - 1) / SoundColumns * SoundRowStep);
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
    private const int NumberFontSize = 20;
    private const float PercentageScale = 100f;

    private static readonly string[] PageArt =
    [
        "sp_16_00_00.bmp", "sp_16_01_00.bmp", "sp_16_00_02.bmp",
        "sp_16_03_00.bmp", "sp_16_04_00.bmp", "sp_16_04_01.bmp", "sp_16_01_00.bmp", "sp_16_03_00.bmp",
    ];
    private static readonly string[] PreviewVoiceSuffixes = ["_k0_000_14_00", "_k0_001_00_00"];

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
        ["System", "Sound", "Shortcuts", "AdditionalOne", "AdditionalTwo", "AdditionalThree", "SoundExpansion", "ExtendedSave"];
    private static readonly SettingsGroup[] PageGroups =
    [
        SettingsGroup.System,
        SettingsGroup.Sound,
        SettingsGroup.None,
        SettingsGroup.Additional,
        SettingsGroup.Additional,
        SettingsGroup.Additional,
        SettingsGroup.Sound,
        SettingsGroup.Additional,
    ];

    private static readonly (string Key, string Label, int X, int Y)[] SystemToggles =
    [
        ("show_shadows", "Show shadow", 320, 171),
        ("show_outlines", "Show line", 584, 171),
        ("show_focus_point", "Show focus point", 848, 171),
        ("show_current_character", "Show current character", 320, 347),
        ("show_partner", "Show partner", 320, 411),
        ("show_body_detail", "Show penis", 320, 475),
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
    private readonly record struct SoundRow(string Channel, string Label, int PersonalityId = NoPreviewPersonality, int? BitmapSlot = null);

    private AudioStreamPlayer _preview = null!;
    private string _previewKey = "";
    private int _previewPersonalityId = NoPreviewPersonality;
    private bool _previewDragging;
    private SoundRow? _pendingPreview;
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

        foreach (string fileName in PageArt.Concat(ControlArt).Distinct())
        {
            if (Assets.Instance.Texture(fileName) is not { } texture)
            {
                ShowMissingArt();

                return;
            }
            _textures[fileName] = texture;
        }

        for (int pageIndex = 0; pageIndex < PageArt.Length; pageIndex++)
        {
            var page = new Control
            {
                Name = PageNames[pageIndex],
                MouseFilter = MouseFilterEnum.Ignore
            };
            page.Hide();
            AddChild(page);
            AddSprite(page, SettingsFrameBounds, PageArt[pageIndex]);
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
            && GetNodeOrNull<Button>("TabSystem") is { } systemTab)
        {
            systemTab.GrabFocus();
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
        ModalDialogInput.PopupCentered(_errorDialog);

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
        Control systemPage = _pages[(int)SettingsPage.System];
        AddCheckRows(systemPage, "system", SystemToggles);
        AddSlider(
            systemPage,
            "system",
            "boy_opacity",
            "Transparency when activated",
            BoyOpacitySliderStart,
            BoyOpacitySliderLength,
            "sp_16_00_05.tga");
        string[] colorChannels = ["red", "green", "blue"];
        for (int channelIndex = 0; channelIndex < colorChannels.Length; channelIndex++)
        {
            string channel = colorChannels[channelIndex];
            global::Godot.Control colorPage = systemPage;
            string colorSettingKey = "boy_" + channel;
            string colorLabel = "Set color " + channel;
            float sliderX = BoyColorFirstX + channelIndex * BoyColorColumnStep;
            global::Godot.Vector2 sliderStart = new Vector2(sliderX, BoyColorSliderY);
            string sliderArt = $"sp_16_00_{FirstBoyColorSliderArt + channelIndex:D2}.tga";
            AddSlider(
                colorPage,
                "system",
                colorSettingKey,
                colorLabel,
                sliderStart,
                BoyColorSliderLength,
                sliderArt);
        }

        var opacity = AddSprite(systemPage, BoyOpacityPreviewBounds, "sp_16_00_07.bmp");
        opacity.Name = "OpacityPreview";
        var color = AddSprite(systemPage, BoyColorPreviewBounds, "sp_16_00_08.bmp");
        color.Name = "ColorPreview";
        AddSprite(systemPage, BoyPreviewFrameBounds, "sp_16_00_06.tga");

        void UpdatePreview()
        {
            Color tint = GameSettings.BoyTransparencyColor();
            color.Modulate = tint with
            {
                A = 1f
            };
            opacity.Modulate = opacity.Modulate with
            {
                A = tint.A
            };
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
        Control soundPage = _pages[(int)SettingsPage.Sound];
        Control expansionPage = _pages[(int)SettingsPage.SoundExpansion];
        string[] channelLabels = ["BGM", "Voice", "Sound", "H sound"];
        for (int channelIndex = 0; channelIndex < GameSettings.SoundChannels.Length; channelIndex++)
        {
            var sound = new SoundRow(GameSettings.SoundChannels[channelIndex], channelLabels[channelIndex]);
            int checkboxX = SoundRowLeft + channelIndex * SoundColumnStep;
            var checkboxPosition = new Vector2(checkboxX, MainSoundRowY - SoundCheckboxTopOffset);
            var sliderStart = new Vector2(checkboxX + SoundSliderLeftOffset, MainSoundRowY);
            AddSoundControls(soundPage, sound, checkboxPosition, sliderStart);
            AddSoundControls(expansionPage, sound, checkboxPosition, sliderStart);
        }

        var assets = Assets.Instance;
        var personalities = assets.Personalities;
        var bitmap = assets.Texture(SoundRowsArtwork);
        foreach (var personality in personalities.Entries)
        {
            if (personality.SoundBitmapSlot is not { } slot)
                continue;

            var position = new Vector2(PersonalitySoundLeft + slot % SoundColumns * SoundColumnStep, PersonalitySoundTop - SoundRowStep / 2 + slot / SoundColumns * SoundRowStep);
            var sound = new SoundRow(GameSettings.PersonalitySoundChannel(personality.Id), personality.DisplayName, personality.Id, slot);
            var artwork = bitmap is null ? null : new AtlasTexture
            {
                Atlas = bitmap,
                Region = new Rect2(position, PersonalitySoundRowSize),
                FilterClip = true,
            };
            AddPersonalitySoundRow(soundPage, sound, position, artwork);
        }

        // DEVIATION: original toggles a single add-on page with 30 slots and seven row positions; now Next visits successive 30-entry pages. Reason: all installed entries fit the panel and stay reachable.
        var expansionPages = new List<Control>();
        var addedPersonalities = personalities.Entries.Where(personality => personality.SoundBitmapSlot is null);
        foreach (var pagePersonalities in addedPersonalities.Chunk(ExpansionSoundPageSize))
        {
            var rows = new Control
            {
                Name = $"Page{expansionPages.Count + 1}",
                Visible = expansionPages.Count == 0,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            Place(expansionPage, rows, ExpansionSoundBounds);
            expansionPages.Add(rows);
            for (int slot = 0; slot < pagePersonalities.Length; slot++)
            {
                var personality = pagePersonalities[slot];
                var position = new Vector2(slot % SoundColumns * SoundColumnStep, slot / SoundColumns * SoundRowStep);
                var sound = new SoundRow(GameSettings.PersonalitySoundChannel(personality.Id), personality.DisplayName, personality.Id);
                Texture2D? artwork = personalities.Resolve(personality.Id, PersonalityResourceKind.SoundRow) is { } resource
                    ? assets.Texture(resource.Pack, resource.Member) : null;
                AddPersonalitySoundRow(rows, sound, position, artwork);
            }
        }

        if (expansionPages.Count == 0)
            return;

        int expansionPageIndex = 0;
        var soundNext = AddPageButton(soundPage, SoundPageSwitchBounds, "sp_16_01_01.bmp", "sp_16_01_02.bmp");
        soundNext.Pressed += () => Navigate(SettingsPage.SoundExpansion);
        var expansionNext = AddPageButton(expansionPage, SoundPageSwitchBounds, "sp_16_01_01.bmp", "sp_16_01_02.bmp");
        expansionNext.Pressed += AdvanceExpansionPage;

        void AdvanceExpansionPage()
        {
            expansionPages[expansionPageIndex].Hide();
            expansionPageIndex = (expansionPageIndex + 1) % expansionPages.Count;
            expansionPages[expansionPageIndex].Show();
            if (expansionPageIndex == 0)
            {
                Navigate(SettingsPage.Sound);

                return;
            }

            StopPreview();
            PlayCue();
        }
    }

    private void AddPersonalitySoundRow(Control page, SoundRow sound, Vector2 position, Texture2D? artwork)
    {
        var row = new Control
        {
            Name = $"Personality{sound.PersonalityId}",
            AccessibilityName = sound.Label,
            TooltipText = sound.Label,
            MouseFilter = MouseFilterEnum.Pass,
        };
        Place(page, row, new Rect2(position, PersonalitySoundRowSize));

        bool bitmapRow = sound.BitmapSlot.HasValue;
        var checkboxPosition = bitmapRow ? PersonalityCheckboxPosition : ExpansionCheckboxPosition;
        var sliderStart = bitmapRow ? PersonalitySliderStart : ExpansionSliderStart;
        var artworkBounds = bitmapRow ? new Rect2(Vector2.Zero, PersonalitySoundRowSize) : ExpansionSoundArtBounds;
        if (artwork is not null)
            AddSprite(row, artworkBounds, artwork).Name = "NameArt";
        else
            AddPersonalitySoundLabel(row, sound, checkboxPosition, sliderStart);

        AddSoundControls(row, sound, checkboxPosition, sliderStart);
    }

    private static void AddPersonalitySoundLabel(Control row, SoundRow sound, Vector2 checkboxPosition, Vector2 sliderStart)
    {
        var label = new Label
        {
            Name = "DisplayName",
            Text = sound.Label,
            TooltipText = sound.Label,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            MouseFilter = MouseFilterEnum.Pass,
        };
        var frameOffset = (SettingsCheckboxSize - PersonalityCheckboxFrameSize) / 2;
        float nameWidth = checkboxPosition.X + frameOffset.X - PersonalityNameGap;
        Place(row, label, new Rect2(0, sliderStart.Y - SoundRowStep / 2, nameWidth, SoundRowStep));
        float textWidth = label.GetThemeFont("font").GetStringSize(sound.Label, fontSize: PersonalityNameFontSize).X;
        int fontSize = textWidth > nameWidth ? Math.Max(PersonalityNameMinimumFontSize, (int)(PersonalityNameFontSize * nameWidth / textWidth)) : PersonalityNameFontSize;
        label.AddThemeFontSizeOverride("font_size", fontSize);
        label.AddThemeConstantOverride("outline_size", PersonalityNameOutlineSize);

        var checkboxFrame = new ReferenceRect
        {
            BorderColor = Colors.Azure,
            BorderWidth = 1,
            EditorOnly = false,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        Place(row, checkboxFrame, new Rect2(checkboxPosition + frameOffset, PersonalityCheckboxFrameSize));
        var track = new ColorRect
        {
            Color = Colors.Azure,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        float trackY = sliderStart.Y - PersonalitySoundTrackThickness / 2f;
        Place(row, track, new Rect2(sliderStart.X, trackY, SoundSliderLength, PersonalitySoundTrackThickness));
    }

    private void AddSoundControls(Control page, SoundRow sound, Vector2 checkboxPosition, Vector2 sliderStart)
    {
        string enabledKey = sound.Channel + "_enabled";
        var toggle = AddCheckbox(page, "sound", enabledKey, sound.Label + " enabled", checkboxPosition);
        bool personality = sound.PersonalityId != NoPreviewPersonality;
        var slider = AddSlider(
            page,
            "sound",
            sound.Channel + "_volume",
            sound.Label + " volume",
            sliderStart,
            SoundSliderLength,
            "sp_16_00_05.tga");
        if (personality)
        {
            toggle.TooltipText = sound.Label;
            slider.TooltipText = sound.Label;
            bool available = _settings.GetValue("sound", enabledKey).VariantType != Variant.Type.Nil;
            if (!available)
            {
                toggle.Disabled = true;
                slider.Editable = false;

                return;
            }

            var focus = new StyleBoxFlat
            {
                DrawCenter = false,
                BorderColor = Colors.Azure,
            };
            focus.SetBorderWidthAll(1);
            toggle.AddThemeStyleboxOverride("focus", focus);
            slider.AddThemeStyleboxOverride("focus", focus);
        }

        if (!personality && sound.Channel is not ("effects" or "intimate_effects"))
            return;

        slider.DragStarted += BeginPreview;
        slider.DragEnded += _ => _previewDragging = false;
        slider.ValueChanged += PreviewIfIdle;

        void BeginPreview()
        {
            _previewDragging = true;
            QueuePreview(sound);
        }

        void PreviewIfIdle(double percent)
        {
            if (!_previewDragging && !(_previewKey == sound.Channel && _previewPersonalityId == sound.PersonalityId && _preview.Playing))
                QueuePreview(sound);
        }
    }

    private void BuildAdditional()
    {
        Control firstAdditionalPage = _pages[(int)SettingsPage.AdditionalOne];
        AddCheckRows(firstAdditionalPage, "additional", AdditionalOneToggles);
        AddSlider(
            firstAdditionalPage,
            "additional",
            "background_voice_volume",
            "NPC background voice volume",
            BackgroundVoiceSliderStart,
            SoundSliderLength,
            "sp_16_00_05.tga");
        AddNumber(
            firstAdditionalPage,
            "pc_speed",
            "PC movement speed",
            PcSpeedNumberPosition,
            decimalValue: true);
        AddNumber(
            firstAdditionalPage,
            "npc_speed",
            "NPC movement speed",
            NpcSpeedNumberPosition,
            decimalValue: true);
        AddNumber(
            firstAdditionalPage,
            "global_speed",
            "Global speed",
            GlobalSpeedNumberPosition,
            decimalValue: true);
        AddNumber(
            firstAdditionalPage,
            "period_minutes",
            "Period length in minutes",
            PeriodNumberPosition);
        string[] pregnancyLabels = ["Normal", "Safe", "Risky"];
        for (int riskCode = 0; riskCode < pregnancyLabels.Length; riskCode++)
        {
            global::Godot.Control riskPage = firstAdditionalPage;
            string riskLabel = pregnancyLabels[riskCode];
            global::Godot.Variant riskValue = riskCode;
            float riskChoiceX = PregnancyChoiceLeft + riskCode * PregnancyChoiceStep;
            global::Godot.Vector2 riskChoicePosition = new Vector2(riskChoiceX, PregnancyChoiceTop);
            string riskChoiceArt = $"sp_16_00_{FirstPregnancyChoiceArt + riskCode:D2}.bmp";
            AddChoice(
                riskPage,
                "pregnancy_chance",
                riskLabel,
                riskValue,
                riskChoicePosition,
                riskChoiceArt);
        }

        AddChoice(
            firstAdditionalPage,
            "force_condom",
            "On",
            true,
            ProtectionOnPosition,
            "sp_16_00_15.bmp");
        AddChoice(
            firstAdditionalPage,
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
                global::Godot.Control togglePage = _pages[(int)SettingsPage.AdditionalTwo];
                string toggleKey = key;
                string toggleLabel = key.Capitalize();
                float toggleX = columnPositions[column];
                float toggleY = AdditionalToggleTop + row * AdditionalToggleRowStep;
                global::Godot.Vector2 togglePosition = new Vector2(toggleX, toggleY);
                AddCheckbox(
                    togglePage,
                    "additional",
                    toggleKey,
                    toggleLabel,
                    togglePosition);
            }
        }

        Control thirdAdditionalPage = _pages[(int)SettingsPage.AdditionalThree];
        (string Key, string Label, int X, int Y)[] thirdToggles =
        [
            ("prevent_npc_going_home", "Prevent NPCs from going home", 400, 191),
            ("disable_training_study_and_clubs", "Disable training, studying and club actions", 400, 255),
            ("always_accept_pc_action", "999% response to PC's action", 964, 319),
            ("max_training_bonus", "Maximum training bonus for PC", 964, 383),
            ("skip_intimate_scene", "Skip H scene", 964, 447),
            ("everyone_in_mood", "Everyone in H mood", 964, 511),
        ];
        AddCheckRows(thirdAdditionalPage, "additional", thirdToggles);
        for (int rateIndex = 0; rateIndex < GameSettings.RelationshipRates.Length; rateIndex++)
        {
            string rate = GameSettings.RelationshipRates[rateIndex];
            string label = rate.Capitalize();
            bool leftColumn = rateIndex < RelationshipLeftCount;
            int rowY = leftColumn ? RelationshipLeftTop + rateIndex * AdditionalToggleRowStep : RelationshipRightTop + (rateIndex - RelationshipLeftCount) * AdditionalToggleRowStep;
            global::Godot.Control rateTogglePage = thirdAdditionalPage;
            string rateEnabledKey = rate + "_enabled";
            string rateEnabledLabel = "Override " + label;
            float rateToggleX = leftColumn ? RelationshipLeftCheckX : RelationshipRightCheckX;
            global::Godot.Vector2 rateTogglePosition = new Vector2(rateToggleX, rowY);
            AddCheckbox(
                rateTogglePage,
                "additional",
                rateEnabledKey,
                rateEnabledLabel,
                rateTogglePosition);
            global::Godot.Control rateNumberPage = thirdAdditionalPage;
            string rateKey = rate;
            string rateLabel = label + " point ratio";
            float rateNumberX = leftColumn ? RelationshipLeftNumberX : RelationshipRightNumberX;
            global::Godot.Vector2 rateNumberPosition = new Vector2(rateNumberX, rowY);
            AddNumber(
                rateNumberPage,
                rateKey,
                rateLabel,
                rateNumberPosition);
        }

        BuildExtendedSave(_pages[(int)SettingsPage.ExtendedSave]);
        SettingsPage[] additionalPages = [SettingsPage.AdditionalOne, SettingsPage.AdditionalTwo, SettingsPage.AdditionalThree, SettingsPage.ExtendedSave];
        for (int pageIndex = 0; pageIndex < additionalPages.Length; pageIndex++)
        {
            global::Godot.Control additionalPage = _pages[(int)additionalPages[pageIndex]];
            global::Godot.Rect2 pageSwitchBounds = AdditionalPageSwitchBounds;
            var nextPage = additionalPages[(pageIndex + 1) % additionalPages.Length];
            var pageButton = AddPageButton(
                additionalPage,
                pageSwitchBounds,
                "sp_16_03_01.tga",
                "sp_16_03_02.tga");
            pageButton.Pressed += () => Navigate(nextPage);
        }
    }

    private TextureButton AddPageButton(
        Control page,
        Rect2 bounds,
        string normal,
        string hover)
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

        return button;
    }

    private void BuildNavigation()
    {
        string[] tabLabels = ["System", "Sound", "Shortcuts", "Additional"];
        for (int tabArrayIndex = 0; tabArrayIndex < tabLabels.Length; tabArrayIndex++)
        {
            var tabIndex = (SettingsPage)tabArrayIndex;
            string label = tabLabels[tabArrayIndex];
            global::Godot.Control tabParent = this;
            string tabNodeName = "Tab" + label;
            string tabLabel = label;
            float tabX = SettingsTabLeft + tabArrayIndex * SettingsTabStep;
            global::Godot.Rect2 tabBounds = new Rect2(
                tabX,
                SettingsTabTop,
                SettingsTabWidth,
                SettingsTabHeight);
            var tab = AddButton(
                tabParent,
                tabNodeName,
                tabLabel,
                tabBounds);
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

    private Button AddCheckbox(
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
            string cueFileName = enabled ? "dse_00_00.wav" : "dse_00_12.wav";
            PlayCue(cueFileName);
        };

        return button;
    }

    private HSlider AddSlider(
        Control page,
        string group,
        string key,
        string label,
        Vector2 trackStart,
        int trackLength,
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
        global::Godot.Control sliderParent = page;
        global::Godot.Control sliderControl = slider;
        global::Godot.Vector2 sliderPosition = trackStart - grabberSize / 2f;
        global::Godot.Vector2 sliderSize = new Vector2(trackLength, 0) + grabberSize;
        global::Godot.Rect2 sliderBounds = new Rect2(sliderPosition, sliderSize);
        Place(sliderParent, sliderControl, sliderBounds);
        Bind(
            group,
            key,
            () =>
            {
                global::Godot.HSlider boundSlider = slider;
                double settingPercent = _settings.GetValue(group, key).AsDouble();
                boundSlider.SetValueNoSignal(settingPercent);
            });
        slider.ValueChanged += percent => _settings.SetValue(group, key, percent);

        return slider;
    }

    private void AddNumber(
        Control page,
        string key,
        string label,
        Vector2 position,
        bool decimalValue = false)
    {
        var numberInput = new LineEdit
        {
            Name = key,
            AccessibilityName = label,
            Alignment = HorizontalAlignment.Center,
            MaxLength = NumberInputMaximumLength,
        };
        numberInput.AddThemeFontSizeOverride("font_size", NumberFontSize);
        numberInput.AddThemeConstantOverride("caret_width", NumberInputCaretWidth);
        numberInput.AddThemeColorOverride("font_color", Colors.White);
        numberInput.AddThemeColorOverride("font_selected_color", Colors.White);
        var selectionColor = new Color(
            1,
            1,
            1,
            NumberSelectionOpacity);
        numberInput.AddThemeColorOverride("selection_color", selectionColor);
        numberInput.AddThemeStyleboxOverride("normal", _numberStyle);
        numberInput.AddThemeStyleboxOverride("focus", _emptyStyle);
        var bounds = new Rect2(position, SettingsNumberSize);
        Place(page, numberInput, bounds);

        void Refresh()
        {
            if (numberInput.HasFocus())
            {
                return;
            }

            Variant settingValue = _settings.GetValue("additional", key);
            numberInput.Text = decimalValue
                ? settingValue.AsDouble().ToString("F1", CultureInfo.InvariantCulture)
                : settingValue.AsInt32().ToString(CultureInfo.InvariantCulture);
        }

        Bind(
            "additional",
            key,
            Refresh);
        numberInput.FocusEntered += numberInput.Clear;

        void ApplyNumber(string inputText)
        {
            string text = inputText.StripEdges();
            if (decimalValue && double.TryParse(
                text,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out double decimalNumber))
            {
                _settings.SetValue("additional", key, decimalNumber);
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

        numberInput.TextChanged += ApplyNumber;
        numberInput.FocusExited += Refresh;
        numberInput.TextSubmitted += _ => numberInput.ReleaseFocus();
    }

    private void AddChoice(
        Control page,
        string key,
        string label,
        Variant choiceValue,
        Vector2 position,
        string art)
    {
        global::Godot.Control choicePage = page;
        string choiceNodeName = key + label;
        string choiceLabel = key.Capitalize() + " " + label;
        var bounds = new Rect2(position, SettingsChoiceSize);
        var button = AddButton(
            choicePage,
            choiceNodeName,
            choiceLabel,
            bounds);
        var selected = AddSprite(button, SettingsChoiceMarkBounds, art);
        Bind(
            "additional",
            key,
            () => selected.Visible = _settings.GetValue("additional", key).Equals(choiceValue));
        button.Pressed += () =>
        {
            _settings.SetValue("additional", key, choiceValue);
            PlayCue();
        };
    }

    private void SelectTab(SettingsPage tab)
    {
        SettingsPage page = tab switch
        {
            SettingsPage.AdditionalOne => _additionalPage,
            SettingsPage.Sound => _soundPage,
            SettingsPage.System => tab,
            SettingsPage.Shortcuts => tab,
            SettingsPage.AdditionalTwo => tab,
            SettingsPage.AdditionalThree => tab,
            SettingsPage.SoundExpansion => tab,
            SettingsPage.ExtendedSave => tab,
            _ => tab
        };
        Navigate(page);
    }

    private void Navigate(SettingsPage destination)
    {
        if (destination != _pageIndex)
        {
            ShowPage(destination);
            PlayCue();
        }
    }

    private void ShowPage(SettingsPage page)
    {
        if (PageGroups[(int)_pageIndex] == SettingsGroup.Sound && page != _pageIndex)
        {
            StopPreview();
        }

        _pages[(int)_pageIndex].Hide();
        _pageIndex = page;
        switch (PageGroups[(int)page])
        {
            case SettingsGroup.Additional:
                _additionalPage = page;
                break;
            case SettingsGroup.Sound:
                _soundPage = page;
                break;
            case SettingsGroup.System:
            case SettingsGroup.None:
                break;
            default:
                throw new InvalidOperationException("Unknown settings page group.");
        }

        _pages[(int)page].Show();
        _reset.Visible = page != SettingsPage.Shortcuts;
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

    private void QueuePreview(SoundRow sound)
    {
        if (_pendingPreview is not null)
            return;

        _pendingPreview = sound;
        CallDeferred(MethodName.PlayVolumePreview);
    }

    private void PlayVolumePreview()
    {
        if (_pendingPreview is not { } sound)
            return;

        _pendingPreview = null;
        if (PageGroups[(int)_pageIndex] != SettingsGroup.Sound || !IsVisibleInTree())
        {
            return;
        }

        var assets = Assets.Instance;
        AudioStream? previewStream;
        if (sound.PersonalityId != NoPreviewPersonality)
        {
            var candidates = new List<AudioStream>();
            if (assets.VoicePreview(sound.PersonalityId) is { } audition)
                candidates.Add(audition);

            foreach (string suffix in PreviewVoiceSuffixes)
            {
                if (CharacterVoice.LoadLine(assets, sound.PersonalityId, suffix) is { } voice)
                    candidates.Add(voice);
            }
            if (candidates.Count == 0)
            {
                StopPreview();

                return;
            }

            if (candidates.Count > 1 && _preview.Stream is { } stream)
            {
                candidates.Remove(stream);
            }

            int maximumIndex = candidates.Count - 1;
            int candidateIndex = GD.RandRange(0, maximumIndex);
            previewStream = candidates[candidateIndex];
        }
        else
        {
            string fileName = sound.Channel == "intimate_effects" ? "hse_01_00.wav" : "dse_00_01.wav";
            previewStream = assets.Sound(fileName);
        }

        if (previewStream is null)
        {
            return;
        }

        _preview.Stop();
        _preview.Stream = previewStream;
        _previewKey = sound.Channel;
        _previewPersonalityId = sound.PersonalityId;
        UpdatePreviewVolume();
        _preview.Play();
    }

    private void UpdatePreviewVolume()
    {
        if (_previewPersonalityId != NoPreviewPersonality)
            _preview.VolumeDb = _settings.ChannelVolumeDb("voice", _settings.PersonalityVoiceGain(_previewPersonalityId));
        else if (_previewKey.Length > 0)
            _preview.VolumeDb = _settings.ChannelVolumeDb(_previewKey);
    }

    private void StopPreview()
    {
        _pendingPreview = null;
        _preview.Stop();
        _previewKey = "";
        _previewPersonalityId = NoPreviewPersonality;
        _previewDragging = false;
    }

    private void Bind(string group, string key, Action update)
    {
        var settingIdentity = (group, key);
        if (!_bindings.TryGetValue(settingIdentity, out var updates))
        {
            updates = new List<Action>();
            _bindings.Add(settingIdentity, updates);
        }
        updates.Add(
            update);
        update();
    }

    private void RefreshBinding(string group, string key)
    {
        var bindings = _bindings;
        var settingIdentity = (group, key);
        if (bindings.TryGetValue(settingIdentity, out var updates))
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
        string nodeName,
        string label,
        Rect2 bounds)
    {
        var button = new Button
        {
            Name = nodeName,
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
