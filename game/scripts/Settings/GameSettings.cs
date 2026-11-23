using Godot;
using GodotDictionary = Godot.Collections.Dictionary;
using AAReborn.AssetLoading;
using AAReborn.Content.Original;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;
using AAReborn.Storage.Settings;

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
    internal static readonly string[] SoundChannels = ["bgm", "voice", "effects", "intimate_effects"];
    internal static readonly string[] RelationshipRates =
    [
        "pc_to_npc_love", "pc_to_npc_hate", "npc_to_pc_love", "npc_to_pc_hate",
        "npc_to_npc_love", "npc_to_npc_hate",
    ];

    public static GameSettings Instance
    {
        get;
        private set;
    } = null!;
    public event Action<string, string>? ValueChanged;

    internal static float? CampusPlayerSpeedMultiplier()
    {
        return Instance?.GetValue("additional", "pc_speed_enabled").AsBool() == true
            ? Instance.GetValue("additional", "pc_speed").AsSingle() : null;
    }

    private readonly record struct Setting(Variant Default, double Minimum = 0, double Maximum = 0)
    {
        public Variant Normalize(Variant settingInput)
        {
            if (Default.VariantType == Variant.Type.Bool)
            {
                return settingInput.VariantType == Variant.Type.Bool ? settingInput : default;
            }

            if (settingInput.VariantType is not (Variant.Type.Int or Variant.Type.Float))
            {
                return default;
            }

            double number = settingInput.AsDouble();
            if (!double.IsFinite(number))
            {
                return default;
            }

            double bounded = Math.Clamp(number, Minimum, Maximum);

            if (Default.VariantType == Variant.Type.Int)
            {
                int rounded = (int)Math.Round(bounded, MidpointRounding.AwayFromZero);

                return Variant.From(rounded);
            }

            double snapped = Mathf.Snapped(bounded, SettingPrecision);

            return Variant.From(snapped);
        }
    }

    private readonly Dictionary<string, Dictionary<string, Setting>> _schema = new()
    {
        ["system"] = new()
        {
            ["show_shadows"] = new(true),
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
            ["boy_blue"] = new(MaximumVolumePercent, 0, MaximumVolumePercent),
        },
        ["sound"] = new(),
        [ExtendedSaveOptions.Group] = new(),
        [EncounterAiOptions.Group] = new()
        {
            [EncounterAiOptions.MasterKey] = new(true),
            [EncounterAiOptions.EvilLoversKey] = new(true),
        },
        ["additional"] = new()
        {
            ["background_voices_enabled"] = new(false),
            ["background_voice_volume"] = new(DefaultBackgroundVoiceVolumePercent, 0, MaximumVolumePercent),
            ["custom_bgm_enabled"] = new(false),
            ["cursor_unlocked"] = new(false),
            ["pc_auto_mode"] = new(false),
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
            ["everyone_in_mood"] = new(false),
        },
    };

    private readonly Dictionary<string, GodotDictionary> _values = new();
    private bool? _classAutoPlayer;
    private readonly HashSet<(string Group, string Key)> _dirty = [];

    public override void _Ready()
    {
        if (!Assets.Instance.IsPrimaryInstance)
        {
            return;
        }

        foreach (string channel in SoundChannels)
        {
            AddSoundPair(channel, DefaultChannelVolumePercent);
        }

        foreach (var personality in Assets.Instance.Personalities.Entries)
            AddSoundPair(PersonalitySoundChannel(personality.Id), DefaultChannelVolumePercent);

        foreach (string rate in RelationshipRates)
        {
            _schema["additional"][rate + "_enabled"] = new(false);
            _schema["additional"][rate] = new(1, 0, MaximumRelationshipRate);
        }

        foreach (var period in ExtendedSaveOptions.AutosavePeriods)
            _schema[ExtendedSaveOptions.Group][ExtendedSaveOptions.AutosavePeriodSetting(period)] = new(true);

        LoadSettings();
        Instance = this;
        ApplyCursorMode();
        ApplyWorldSpeed();
    }

    public override void _ExitTree()
    {
        if (Instance != this)
        {
            return;
        }

        Error result = Save();
        if (result != Error.Ok)
        {
            string settingsSaveFailureMessage = $"Could not save game settings: {result}";
            GD.PushWarning(settingsSaveFailureMessage);
        }

        Engine.TimeScale = 1;
        Instance = null!;
    }

    public Variant GetValue(string group, string key)
    {
        lock (_values)
        {
            if ((group, key) is ("additional", "pc_auto_mode") && _classAutoPlayer is { } enabled)
                return enabled;

            if ((group, key) is ("additional", "disable_npc_to_pc_interruption") && GameSession.Instance?.Modules?.SuppressScriptedEncounterInterruption == true)
                return true;

            return _values.TryGetValue(group, out var values) && values.TryGetValue(key, out Variant storedSetting)
                ? storedSetting
                : default;
        }
    }

    internal void SetClassAutoPlayer(bool? enabled)
    {
        bool previous = GetValue("additional", "pc_auto_mode").AsBool();
        lock (_values)
            _classAutoPlayer = enabled;

        if (previous != GetValue("additional", "pc_auto_mode").AsBool())
            ValueChanged?.Invoke("additional", "pc_auto_mode");
    }

    internal static Color BoyTransparencyColor()
    {
        var settings = Instance;
        return new Color(
            (settings?.GetValue("system", "boy_red").AsSingle() ?? DefaultRedPercent) / MaximumVolumePercent,
            (settings?.GetValue("system", "boy_green").AsSingle() ?? MaximumVolumePercent) / MaximumVolumePercent,
            (settings?.GetValue("system", "boy_blue").AsSingle() ?? MaximumVolumePercent) / MaximumVolumePercent,
            (settings?.GetValue("system", "boy_opacity").AsSingle() ?? DefaultBoyOpacityPercent) / MaximumVolumePercent);
    }

    public bool SetValue(string group, string key, Variant requestedSetting)
    {
        if (!_schema.TryGetValue(group, out var groupSchema) || !groupSchema.TryGetValue(key, out Setting setting))
        {
            return false;
        }

        Variant normalized = setting.Normalize(requestedSetting);
        if (normalized.VariantType == Variant.Type.Nil)
        {
            return false;
        }

        bool changed = false;
        if ((group, key) is ("additional", "pc_auto_mode"))
        {
            lock (_values)
            {
                changed = _classAutoPlayer is { } previous && previous != normalized.AsBool();
                _classAutoPlayer = null;
            }
        }
        if (!_values[group][key].Equals(normalized))
        {
            lock (_values)
            {
                _values[group][key] = normalized;
            }
            var dirtyKey = (group, key);
            _dirty.Add(dirtyKey);
            switch ((group, key))
            {
                case ("additional", "cursor_unlocked"):
                    ApplyCursorMode();
                    break;
                case ("additional", "global_speed_enabled"):
                case ("additional", "global_speed"):
                    ApplyWorldSpeed();
                    break;
                default:
                    break;
            }
            changed = true;
        }

        if (changed)
            ValueChanged?.Invoke(group, key);

        return true;
    }

    public void ResetAll()
    {
        foreach (var (group, groupSchema) in _schema)
        {
            foreach (var (key, setting) in groupSchema)
            {
                SetValue(group, key, setting.Default);
            }
        }
    }

    internal bool ToggleDisplayShortcut(Key key)
    {
        string? setting = key switch
        {
            Key.Key1 => "show_shadows",
            Key.Key2 => "show_outlines",
            Key.Key3 => "show_focus_point",
            Key.Key4 => "show_current_character",
            Key.Key5 => "show_partner",
            Key.Key6 => "show_body_detail",
            Key.Key7 => "show_background_characters",
            Key.Key8 => "show_3d_objects",
            Key.Key9 => "click_to_move_focus",
            Key.Key0 => "boy_transparency_enabled",
            _ => null,
        };
        if (setting is null)
        {
            return false;
        }

        bool enabled = !GetValue("system", setting).AsBool();
        SetValue("system", setting, enabled);

        return true;
    }

    private void ApplyCursorMode()
    {
        Input.MouseMode = GetValue("additional", "cursor_unlocked").AsBool()
            ? Input.MouseModeEnum.Visible : Input.MouseModeEnum.Confined;
    }

    private void ApplyWorldSpeed()
    {
        // 416A80 / 4D79E0 select the scaled engine clock used by 615230.
        Engine.TimeScale = GetValue("additional", "global_speed_enabled").AsBool()
            ? GetValue("additional", "global_speed").AsDouble() : 1;
    }

    public float ChannelVolumeDb(string channel, float gain = 1f)
    {
        string volumeKey = channel + "_volume";
        float volume = GetValue("sound", volumeKey).AsSingle() * gain;
        string enabledKey = channel + "_enabled";
        if (!GetValue("sound", enabledKey).AsBool() || volume <= 0f)
        {
            return MutedVolumeDb;
        }

        float volumeRatio = volume / MaximumVolumePercent;

        return Mathf.Lerp(MinimumChannelVolumeDb, 0f, volumeRatio);
    }

    public static string PersonalitySoundChannel(int personalityId)
    {
        return FormattableString.Invariant($"Personality{personalityId}");
    }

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
        if (_dirty.Count == 0)
        {
            return Error.Ok;
        }

        var result = SettingsFile.Write(_dirty, GetValue, Assets.Instance.Personalities.Entries.Select(personality => personality.Id));
        if (result == Error.Ok)
        {
            _dirty.Clear();
        }

        return result;
    }

    private void AddSoundPair(string channel, int defaultVolume)
    {
        _schema["sound"][channel + "_enabled"] = new(true);
        _schema["sound"][channel + "_volume"] = new(defaultVolume, 0, MaximumVolumePercent);
    }

    private void LoadSettings()
    {
        var saved = SettingsFile.Read(Assets.Instance.Personalities.Entries.Select(personality => personality.Id));
        foreach (var (group, groupSchema) in _schema)
        {
            var groupValues = new GodotDictionary();
            foreach (var (key, setting) in groupSchema)
            {
                var savedKey = (group, key);
                Variant normalized = saved.TryGetValue(savedKey, out Variant savedValue)
                    ? setting.Normalize(savedValue)
                    : default;
                groupValues[key] = normalized.VariantType == Variant.Type.Nil ? setting.Default : normalized;
            }
            _values[group] = groupValues;
        }
    }
}
