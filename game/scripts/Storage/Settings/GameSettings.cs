using Godot;
using GodotDictionary = Godot.Collections.Dictionary;

public partial class GameSettings : Node
{
    public static readonly string[] Personalities =
    [
        "Lively", "Delicate", "Cheerful", "Quiet", "Playful", "Frisky", "Kind", "Joyful",
        "Ordinary", "Irritated", "Harsh", "Sweet", "Creepy", "Reserved", "Dignified", "Aloof",
        "Smart", "Genuine", "Mature", "Lazy", "Manly", "Gentle", "Positive", "Otaku", "Savage",
        "Cadet", "Caring", "Schemer", "Carefree", "Warm",
    ];

    internal const int BasePersonalityCount = 25;
    internal static readonly string[] ExpansionVoiceIds = ["a21", "a22", "s04", "a23", "s05"];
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

    private readonly record struct Setting(Variant Default, double Minimum = 0, double Maximum = 0)
    {
        public Variant Normalize(Variant value)
        {
            if (Default.VariantType == Variant.Type.Bool)
            {
                return value.VariantType == Variant.Type.Bool ? value : default;
            }

            if (value.VariantType is not (Variant.Type.Int or Variant.Type.Float))
            {
                return default;
            }

            double number = value.AsDouble();
            if (!double.IsFinite(number))
            {
                return default;
            }

            double bounded = Math.Clamp(number, Minimum, Maximum);

            return Default.VariantType == Variant.Type.Int
                ? Variant.From((int)Math.Round(bounded, MidpointRounding.AwayFromZero))
                : Variant.From(Mathf.Snapped(bounded, 0.1));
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
            ["boy_opacity"] = new(80, 0, 100),
            ["boy_red"] = new(50, 0, 100),
            ["boy_green"] = new(100, 0, 100),
            ["boy_blue"] = new(100, 0, 100),
        },
        ["sound"] = new(),
        ["additional"] = new()
        {
            ["background_voices_enabled"] = new(false),
            ["background_voice_volume"] = new(80, 0, 100),
            ["custom_bgm_enabled"] = new(false),
            ["cursor_unlocked"] = new(true),
            ["pc_auto_mode"] = new(false),
            ["pc_speed_enabled"] = new(false),
            ["pc_speed"] = new(1.0, 0.1, 5.0),
            ["npc_speed_enabled"] = new(false),
            ["npc_speed"] = new(1.0, 0.1, 5.0),
            ["global_speed_enabled"] = new(false),
            ["global_speed"] = new(1.0, 1.0, 5.0),
            ["period_length_enabled"] = new(false),
            ["period_minutes"] = new(20, 1, 60),
            ["pregnancy_chance_enabled"] = new(false),
            ["pregnancy_chance"] = new(0, 0, 2),
            ["force_condom_enabled"] = new(false),
            ["force_condom"] = new(true),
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
    private readonly HashSet<(string Group, string Key)> _dirty = [];

    public override void _Ready()
    {
        if (!Assets.Instance.IsPrimaryInstance)
        {
            return;
        }

        foreach (string channel in SoundChannels)
        {
            AddSoundPair(channel, 80);
        }

        foreach (string personality in Personalities)
        {
            AddSoundPair(personality.ToLowerInvariant(), 100);
        }

        foreach (string rate in RelationshipRates)
        {
            _schema["additional"][rate + "_enabled"] = new(false);
            _schema["additional"][rate] = new(1, 0, 10);
        }

        LoadSettings();
        Instance = this;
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
            GD.PushWarning($"Could not save game settings: {result}");
        }

        Instance = null!;
    }

    public Variant GetValue(string group, string key)
    {
        return _values.TryGetValue(group, out var values) && values.TryGetValue(key, out Variant value)
            ? value
            : default;
    }

    public bool SetValue(string group, string key, Variant value)
    {
        if (!_schema.TryGetValue(group, out var settings) || !settings.TryGetValue(key, out Setting setting))
        {
            return false;
        }

        Variant normalized = setting.Normalize(value);
        if (normalized.VariantType == Variant.Type.Nil)
        {
            return false;
        }

        if (!_values[group][key].Equals(normalized))
        {
            _values[group][key] = normalized;
            _dirty.Add((group, key));
            ValueChanged?.Invoke(group, key);
        }

        return true;
    }

    public void ResetGroup(string group)
    {
        if (!_schema.TryGetValue(group, out var settings))
        {
            return;
        }

        foreach (var (key, setting) in settings)
        {
            // Sound reset sets the sliders to maximum, including the main channels.
            Variant resetValue = group == "sound" && key.EndsWith("_volume", StringComparison.Ordinal)
                ? Variant.From(100)
                : setting.Default;
            SetValue(group, key, resetValue);
        }
    }

    public float ChannelVolumeDb(string channel, float gain = 1f)
    {
        float volume = GetValue("sound", channel + "_volume").AsSingle() * gain;
        if (!GetValue("sound", channel + "_enabled").AsBool() || volume <= 0f)
        {
            return -100f;
        }

        return Mathf.Lerp(-40f, 0f, volume / 100f);
    }

    public Error Save()
    {
        if (_dirty.Count == 0)
        {
            return Error.Ok;
        }

        var result = SettingsFile.Write(_dirty, GetValue);
        if (result == Error.Ok)
        {
            _dirty.Clear();
        }

        return result;
    }

    private void AddSoundPair(string key, int defaultVolume)
    {
        _schema["sound"][key + "_enabled"] = new(true);
        _schema["sound"][key + "_volume"] = new(defaultVolume, 0, 100);
    }

    private void LoadSettings()
    {
        var saved = SettingsFile.Read();
        foreach (var (group, settings) in _schema)
        {
            var values = new GodotDictionary();
            foreach (var (key, setting) in settings)
            {
                Variant normalized = saved.TryGetValue((group, key), out Variant savedValue)
                    ? setting.Normalize(savedValue)
                    : default;
                values[key] = normalized.VariantType == Variant.Type.Nil ? setting.Default : normalized;
            }
            _values[group] = values;
        }
    }
}
