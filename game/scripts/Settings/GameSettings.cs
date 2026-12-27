using System.Runtime.InteropServices;
using AAReborn.AssetLoading;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Campus;
using AAReborn.Rendering;
using AAReborn.Storage.Cache;
using AAReborn.Storage.Settings;
using Godot;

namespace AAReborn.Settings;

public partial class GameSettings : Node
{
    private const double SettingPrecision = 0.1;
    private const int MaximumVolumePercent = 100;
    private const float MutedVolumeDb = -100f;
    private const float MinimumChannelVolumeDb = -40f;
    private const int DefaultChannelVolumePercent = 100;
    private const int DefaultBoyOpacityPercent = 80;
    private const int DefaultBackgroundVoiceVolumePercent = 80;
    private const int DefaultRedPercent = 50;
    private const double MaximumSpeed = 5;
    private const int DefaultPeriodMinutes = 20;
    private const int MaximumPeriodMinutes = 60;
    private const int MaximumPregnancyChance = 2;
    private const int MaximumRelationshipRate = 10;
    internal const string AutoPlayerKey = "pc_auto_mode";
    internal const string SubtitlesEnabledKey = "subtitles_enabled";
    internal const string AutomaticAssetCacheKey = "automatic_asset_cache";
    internal const string AssetCacheSizeKey = "asset_cache_mib";
    internal const string DiskCacheLimitKey = "disk_cache_limit_mib";
    private static readonly Setting AssetCacheSizeSetting = new(AssetByteCache.DefaultSizeMiB, 0, int.MaxValue);
    internal static readonly string[] SoundChannels = ["bgm", "voice", "effects", "intimate_effects"];

    internal static readonly string[] RelationshipRates = ["pc_to_npc_love", "pc_to_npc_hate", "npc_to_pc_love", "npc_to_pc_hate", "npc_to_npc_love", "npc_to_npc_hate"];

    private readonly Dictionary<string, Dictionary<string, Setting>> _schema = new()
    {
        ["system"] = new Dictionary<string, Setting>
        {
            ["show_outlines"] = new(true),
            ["show_focus_point"] = new(true),
            ["show_current_character"] = new(true),
            ["show_partner"] = new(true),
            ["show_body_detail"] = new(true),
            ["show_background_characters"] = new(true),
            ["show_3d_objects"] = new(true),
            ["click_to_move_focus"] = new(true),
            ["auto_reset_camera"] = new(true),
            ["boy_transparency_enabled"] = new(false),
            ["boy_opacity"] = new(DefaultBoyOpacityPercent, 0, MaximumVolumePercent),
            ["boy_red"] = new(DefaultRedPercent, 0, MaximumVolumePercent),
            ["boy_green"] = new(MaximumVolumePercent, 0, MaximumVolumePercent),
            ["boy_blue"] = new(MaximumVolumePercent, 0, MaximumVolumePercent)
        },
        ["sound"] = new Dictionary<string, Setting>(),
        [ExtendedSaveOptions.Group] = new Dictionary<string, Setting>(),
        [EncounterAiOptions.Group] = new Dictionary<string, Setting>
        {
            [EncounterAiOptions.MasterKey] = new(false),
            [EncounterAiOptions.EvilLoversKey] = new(false)
        },
        ["additional"] = new Dictionary<string, Setting>
        {
            [AutomaticAssetCacheKey] = new(true),
            [AssetCacheSizeKey] = AssetCacheSizeSetting,
            [DiskCacheLimitKey] = new(DiskCache.DefaultLimitMiB, 0, int.MaxValue),
            [SubtitlesEnabledKey] = new(false),
            [FramerateKey] = new(MinimumFramerate, MinimumFramerate, int.MaxValue, true),
            [VSyncKey] = new(false),
            [BuiltInBackgroundsKey] = new(true),
            [CampusModelsKey] = new(false),
            [CampusCorrectionKey] = new(true),
            [CampusPhysicsKey] = new(true),
            [AntialiasingKey] = new((int)DefaultAntialiasing, (int)AntialiasingMode.Off, (int)AntialiasingMode.Smaa),
            [ShadowResolutionKey] = new((int)DefaultShadowResolution, (int)ShadowResolution.Off, (int)ShadowResolution.Pixels8192),
            ["background_voices_enabled"] = new(false),
            ["background_voice_volume"] = new(DefaultBackgroundVoiceVolumePercent, 0, MaximumVolumePercent),
            ["custom_bgm_enabled"] = new(false),
            ["cursor_unlocked"] = new(false),
            [AutoPlayerKey] = new(false),
            ["pc_speed_enabled"] = new(false),
            ["pc_speed"] = new(1.0, SettingPrecision, MaximumSpeed),
            ["npc_speed_enabled"] = new(false),
            ["npc_speed"] = new(1.0, SettingPrecision, MaximumSpeed),
            ["global_speed_enabled"] = new(false),
            ["global_speed"] = new(1.0, 1.0, MaximumSpeed),
            ["period_length_enabled"] = new(false),
            ["period_minutes"] = new(DefaultPeriodMinutes, 1, MaximumPeriodMinutes),
            ["pregnancy_chance_enabled"] = new(false),
            ["pregnancy_chance"] = new(0, 0, MaximumPregnancyChance),
            ["force_condom_enabled"] = new(false),
            ["force_condom"] = new(false),
            ["disable_npc_to_pc_action"] = new(false),
            ["disable_npc_to_pc_interruption"] = new(false),
            ["disable_npc_to_npc_action"] = new(false),
            ["disable_npc_to_npc_interruption"] = new(false),
            ["disable_auto_pc_action"] = new(false),
            ["disable_auto_pc_interruption"] = new(false),
            ["disable_insults_and_rumors"] = new(false),
            ["disable_violence"] = new(false),
            ["disable_fighting_over_someone"] = new(false),
            ["prevent_npc_escape"] = new(false),
            ["disable_commands"] = new(false),
            ["disable_club_invitations"] = new(false),
            ["disable_ask_to_be_lover"] = new(false),
            ["disable_breakup"] = new(false),
            ["disable_close_contact"] = new(false),
            ["disable_intimate_actions"] = new(false),
            ["disable_sexual_acts_outside_scenes"] = new(false),
            ["disable_everyone_actions"] = new(false),
            ["prevent_npc_going_home"] = new(false),
            ["disable_training_study_and_clubs"] = new(false),
            ["always_accept_pc_action"] = new(false),
            ["max_training_bonus"] = new(false),
            ["skip_intimate_scene"] = new(false),
            ["everyone_in_mood"] = new(false)
        }
    };

    private readonly Dictionary<string, Dictionary<string, Variant>> _values = [];

    private bool _dirty;
    private bool _displayDirty;

    public static GameSettings Instance { get; private set; } = null!;

    internal static bool StoredAutoPlayer => Instance?.GetValue("additional", AutoPlayerKey).AsBool() == true;
    internal bool SubtitlesEnabled => GetValue("additional", SubtitlesEnabledKey).AsBool();
    public event Action<string, string>? ValueChanged;

    internal static float? CampusPlayerSpeedMultiplier() => Instance?.GetValue("additional", "pc_speed_enabled").AsBool() == true ? Instance.GetValue("additional", "pc_speed").AsSingle() : null;

    public override void _Ready()
    {
        foreach (string rate in RelationshipRates)
        {
            _schema["additional"][rate + "_enabled"] = new Setting(false);
            _schema["additional"][rate] = new Setting(1, 0, MaximumRelationshipRate);
        }

        foreach (CampusPeriod period in ExtendedSaveOptions.AutosavePeriods)
            _schema[ExtendedSaveOptions.Group][ExtendedSaveOptions.AutosavePeriodSetting(period)] = new Setting(false);

        if (HasDesktopResolution)
        {
            Dictionary<string, Setting> additional = _schema["additional"];
            additional[ResolutionWidthKey] = new Setting(MinimumResolutionWidth, MinimumResolutionWidth, int.MaxValue);
            additional[ResolutionHeightKey] = new Setting(MinimumResolutionHeight, MinimumResolutionHeight, int.MaxValue);
            additional[FullscreenKey] = new Setting(false);
        }

        Instance = this;
        Assets.Instance.Mounted += LoadInstallationSettings;
        LoadInstallationSettings();
    }

    internal static void ConfigureAssetCache(AssetByteCache cache, SavedSettings saved)
    {
        Variant automatic = saved.Values.GetValueOrDefault(("additional", AutomaticAssetCacheKey));
        Variant size = AssetCacheSizeSetting.Normalize(saved.Values.GetValueOrDefault(("additional", AssetCacheSizeKey)));

        cache.Configure(automatic.VariantType != Variant.Type.Bool || automatic.AsBool(), size.VariantType == Variant.Type.Nil ? AssetByteCache.DefaultSizeMiB : size.AsInt32());
    }

    private void LoadInstallationSettings()
    {
        SavedSettings? saved = Assets.Instance.TakeSettings();
        ApplySettings(saved?.Values);

        if (saved is null)
        {
            ApplyDisplaySettings(false);

            return;
        }

        _dirty = saved.Missing;
        _displayDirty = false;
        DiskCache.Configure(GetValue("additional", DiskCacheLimitKey).AsInt32());
        ApplyDisplaySettings(true);

        if (HasDesktopResolution)
            RememberStartupDisplay();

        if (SubtitlesEnabled)
            _ = Assets.Instance.Subtitles;

        ApplyCursorMode();
        ApplyWorldSpeed();
    }

    public override void _ExitTree()
    {
        if (Instance != this)
            return;

        if (Assets.Instance is { } assets)
        {
            assets.Mounted -= LoadInstallationSettings;
            Error result = Save();

            if (result != Error.Ok)
                Assets.Log?.Warn($"Could not save game settings: {result}");
        }

        Engine.TimeScale = 1;
        Instance = null!;
    }

    public Variant GetValue(string group, string key)
    {
        lock (_values)
        {
            return _values.TryGetValue(group, out Dictionary<string, Variant>? values) && values.TryGetValue(key, out Variant storedSetting) ? storedSetting : default;
        }
    }

    internal static Color BoyTransparencyColor()
    {
        GameSettings? settings = Instance;

        return new Color((settings?.GetValue("system", "boy_red").AsSingle() ?? DefaultRedPercent) / MaximumVolumePercent, (settings?.GetValue("system", "boy_green").AsSingle() ?? MaximumVolumePercent) / MaximumVolumePercent, (settings?.GetValue("system", "boy_blue").AsSingle() ?? MaximumVolumePercent) / MaximumVolumePercent, (settings?.GetValue("system", "boy_opacity").AsSingle() ?? DefaultBoyOpacityPercent) / MaximumVolumePercent);
    }

    public bool SetValue(string group, string key, Variant requestedSetting)
    {
        if (!_schema.TryGetValue(group, out Dictionary<string, Setting>? groupSchema) || !groupSchema.TryGetValue(key, out Setting setting))
            return false;

        Variant normalized = setting.Normalize(requestedSetting);

        if (normalized.VariantType == Variant.Type.Nil)
            return false;

        lock (_values)
        {
            ref Variant current = ref CollectionsMarshal.GetValueRefOrNullRef(_values[group], key);

            bool unchanged = normalized.VariantType switch
            {
                Variant.Type.Bool => current.AsBool() == normalized.AsBool(),
                Variant.Type.Int => current.AsInt32() == normalized.AsInt32(),
                Variant.Type.Float => current.AsDouble() == normalized.AsDouble(),
                _ => throw new InvalidOperationException($"Unsupported setting {group}.{key}")
            };

            if (unchanged)
                return true;

            current = normalized;
        }

        _dirty = true;

        switch (group, key)
        {
            case ("additional", AutomaticAssetCacheKey):
                Assets.Instance.ConfigureAssetCache(normalized.AsBool(), GetValue(group, AssetCacheSizeKey).AsInt32());

                break;
            case ("additional", AssetCacheSizeKey) when !GetValue(group, AutomaticAssetCacheKey).AsBool():
                Assets.Instance.ConfigureAssetCache(false, normalized.AsInt32());

                break;
            case ("additional", DiskCacheLimitKey):
                DiskCache.Configure(normalized.AsInt32());

                break;
            case ("additional", "cursor_unlocked"):
                ApplyCursorMode();

                break;
            case ("additional", "global_speed_enabled"):
            case ("additional", "global_speed"):
                ApplyWorldSpeed();

                break;
            case ("additional", SubtitlesEnabledKey) when normalized.AsBool():
                _ = Assets.Instance.Subtitles;

                break;
            case ("additional", ResolutionWidthKey or ResolutionHeightKey or FullscreenKey):
                _displayDirty = true;
                ScheduleWindowSettings();

                break;
            case ("additional", FramerateKey):
                Engine.MaxFps = normalized.AsInt32();

                break;
            case ("additional", BuiltInBackgroundsKey):
                UseBuiltInBackgrounds = normalized.AsBool();
                Assets.Instance.ClearBackgroundTextures();

                break;
            case ("additional", CampusModelsKey):
                HighPolyCampus = normalized.AsBool();

                break;
            case ("additional", CampusCorrectionKey):
                CorrectCampusAnimations = normalized.AsBool();

                break;
            case ("additional", CampusPhysicsKey):
                CampusPhysics = normalized.AsBool();

                break;
            case ("additional", VSyncKey):
                ApplyVSync();

                break;
            case ("additional", AntialiasingKey):
                ViewportResolution.ApplyAntialiasing(GetTree().Root, ActiveAntialiasing);

                break;
            case ("additional", ShadowResolutionKey):
                ApplyDirectionalShadowResolution();

                break;
        }

        ValueChanged?.Invoke(group, key);

        return true;
    }

    public void ResetAll()
    {
        foreach ((string group, Dictionary<string, Setting> groupSchema) in _schema)
        {
            foreach ((string key, Setting setting) in groupSchema)
                SetValue(group, key, setting.Default);
        }
    }

    private void ApplyCursorMode()
    {
        Input.MouseMode = GetValue("additional", "cursor_unlocked").AsBool() ? Input.MouseModeEnum.Visible : Input.MouseModeEnum.Confined;
    }

    private void ApplyWorldSpeed()
    {
        // 416A80 / 4D79E0 select the scaled engine clock used by 615230.
        Engine.TimeScale = GetValue("additional", "global_speed_enabled").AsBool() ? GetValue("additional", "global_speed").AsDouble() : 1;
    }

    public float ChannelVolumeDb(string channel, float gain = 1f)
    {
        string volumeKey = channel + "_volume";
        float volume = GetValue("sound", volumeKey).AsSingle() * gain;
        string enabledKey = channel + "_enabled";

        if (!GetValue("sound", enabledKey).AsBool() || volume <= 0f)
            return MutedVolumeDb;

        float volumeRatio = volume / MaximumVolumePercent;

        return Mathf.Lerp(MinimumChannelVolumeDb, 0f, volumeRatio);
    }

    public static string PersonalitySoundChannel(int personalityId) => FormattableString.Invariant($"Personality{personalityId}");

    public float PersonalityVoiceGain(int personalityId)
    {
        string channel = PersonalitySoundChannel(personalityId);

        if (GetValue("sound", channel + "_enabled") is { VariantType: Variant.Type.Bool } enabled && !enabled.AsBool())
            return 0f;

        Variant volume = GetValue("sound", channel + "_volume");

        return volume.VariantType == Variant.Type.Nil ? (float)DefaultChannelVolumePercent / MaximumVolumePercent : volume.AsSingle() / MaximumVolumePercent;
    }

    public Error Save()
    {
        Assets assets = Assets.Instance;

        if (assets.OpenedFiles is not { } files || (!_dirty && !assets.Appearance.Changed))
            return Error.Ok;

        // Class-only overrides expire with the class. Persist only stored preferences.
        Error result = SettingsFile.Write(files, _values, assets.Appearance);

        if (result == Error.Ok)
        {
            if (_displayDirty)
                RememberStartupDisplay();

            _dirty = false;
            _displayDirty = false;
            assets.Appearance.Saved();
        }

        return result;
    }

    private void ApplySettings(Dictionary<(string, string), Variant>? saved)
    {
        const int settingsPerChannel = 2;
        IReadOnlyList<OriginalPersonality> personalities = Assets.Instance.Personalities.Entries;
        Dictionary<string, Setting> sound = _schema["sound"];

        if (sound.Count > SoundChannels.Length * settingsPerChannel)
            sound.Clear();

        sound.EnsureCapacity((SoundChannels.Length + personalities.Count) * settingsPerChannel);

        if (sound.Count == 0)
            foreach (string channel in SoundChannels)
                AddSoundPair(channel);

        foreach (OriginalPersonality personality in personalities)
            AddSoundPair(PersonalitySoundChannel(personality.Id));

        lock (_values)
        {
            foreach ((string group, Dictionary<string, Setting> groupSchema) in _schema)
            {
                if (!_values.TryGetValue(group, out Dictionary<string, Variant>? groupValues))
                {
                    groupValues = new Dictionary<string, Variant>(groupSchema.Count);
                    _values.Add(group, groupValues);
                }
                else if (group == "sound")
                {
                    groupValues.Clear();
                    groupValues.EnsureCapacity(groupSchema.Count);
                }

                foreach ((string key, Setting setting) in groupSchema)
                {
                    Variant normalized = saved is not null && saved.TryGetValue((group, key), out Variant stored) ? setting.Normalize(stored) : default;
                    groupValues[key] = normalized.VariantType == Variant.Type.Nil ? setting.Default : normalized;
                }
            }
        }

        void AddSoundPair(string channel)
        {
            sound[channel + "_enabled"] = new Setting(true);
            sound[channel + "_volume"] = new Setting(DefaultChannelVolumePercent, 0, MaximumVolumePercent);
        }
    }

    private readonly record struct Setting(Variant Default, double Minimum = 0, double Maximum = 0, bool AllowZero = false)
    {
        public Variant Normalize(Variant settingInput)
        {
            if (Default.VariantType == Variant.Type.Bool)
                return settingInput.VariantType == Variant.Type.Bool ? settingInput : default;

            if (settingInput.VariantType is not (Variant.Type.Int or Variant.Type.Float))
                return default;

            double number = settingInput.VariantType == Variant.Type.Int ? settingInput.AsInt64() : settingInput.AsDouble();

            if (!double.IsFinite(number))
                return default;

            double bounded = AllowZero && number == 0 ? 0 : Math.Clamp(number, Minimum, Maximum);

            if (Default.VariantType == Variant.Type.Int)
            {
                var rounded = (int)Math.Round(bounded, MidpointRounding.AwayFromZero);

                return Variant.From(rounded);
            }

            double snapped = Mathf.Snapped(bounded, SettingPrecision);

            return Variant.From(snapped);
        }
    }
}