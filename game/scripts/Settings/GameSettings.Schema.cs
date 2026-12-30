using AAReborn.AssetLoading.Cache;
using AAReborn.Gameplay.Campus;
using AAReborn.Storage.Cache;
using Godot;

namespace AAReborn.Settings;

public partial class GameSettings
{
    private const double SettingPrecision = 0.1;
    private const int MaximumPercent = 100;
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

    internal static readonly string[] RelationshipRates =
    [
        "pc_to_npc_love",
        "pc_to_npc_hate",
        "npc_to_pc_love",
        "npc_to_pc_hate",
        "npc_to_npc_love",
        "npc_to_npc_hate"
    ];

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
            ["boy_opacity"] = new(DefaultBoyOpacityPercent, 0, MaximumPercent),
            ["boy_red"] = new(DefaultRedPercent, 0, MaximumPercent),
            ["boy_green"] = new(MaximumPercent, 0, MaximumPercent),
            ["boy_blue"] = new(MaximumPercent, 0, MaximumPercent)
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
            [SnapdragonGsrKey] = new((int)GsrQuality.Off, (int)GsrQuality.Off, (int)GsrQuality.Performance),
            [ShadowResolutionKey] = new((int)DefaultShadowResolution, (int)ShadowResolution.Off, (int)ShadowResolution.Pixels8192),
            ["background_voices_enabled"] = new(false),
            ["background_voice_volume"] = new(DefaultBackgroundVoiceVolumePercent, 0, MaximumPercent),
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

    private void RegisterDynamicSettings()
    {
        Dictionary<string, Setting> additional = _schema["additional"];

        foreach (string rate in RelationshipRates)
        {
            additional[rate + "_enabled"] = new Setting(false);
            additional[rate] = new Setting(1, 0, MaximumRelationshipRate);
        }

        Dictionary<string, Setting> extendedSave = _schema[ExtendedSaveOptions.Group];

        foreach (CampusPeriod period in ExtendedSaveOptions.AutosavePeriods)
            extendedSave[ExtendedSaveOptions.AutosavePeriodSetting(period)] = new Setting(false);

        if (HasDesktopResolution)
        {
            additional[ResolutionWidthKey] = new Setting(MinimumResolutionWidth, MinimumResolutionWidth, int.MaxValue);
            additional[ResolutionHeightKey] = new Setting(MinimumResolutionHeight, MinimumResolutionHeight, int.MaxValue);
            additional[FullscreenKey] = new Setting(false);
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