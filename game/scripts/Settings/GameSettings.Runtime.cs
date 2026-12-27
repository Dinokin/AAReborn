using AAReborn.AssetLoading;
using AAReborn.AssetLoading.Cache;
using AAReborn.Storage.Cache;
using AAReborn.Storage.Settings;
using Godot;

namespace AAReborn.Settings;

public partial class GameSettings
{
    internal const string BuiltInBackgroundsKey = "use_built_in_backgrounds";
    internal const string CampusModelsKey = "high_poly_campus_models";
    internal const string CampusCorrectionKey = "campus_animation_correction";
    internal const string CampusPhysicsKey = "campus_character_physics";

    internal bool UseBuiltInBackgrounds { get; private set; }
    internal bool HighPolyCampus { get; private set; }
    internal bool CorrectCampusAnimations { get; private set; }
    internal bool CampusPhysics { get; private set; }

    internal static bool StoredAutoPlayer => Instance?.GetValue("additional", AutoPlayerKey).AsBool() == true;
    internal bool SubtitlesEnabled => GetValue("additional", SubtitlesEnabledKey).AsBool();

    internal static float? CampusPlayerSpeedMultiplier() => Instance?.GetValue("additional", "pc_speed_enabled").AsBool() == true ? Instance.GetValue("additional", "pc_speed").AsSingle() : null;

    internal static void ConfigureAssetCache(AssetByteCache cache, SavedSettings saved)
    {
        Variant automatic = saved.Values.GetValueOrDefault(("additional", AutomaticAssetCacheKey));
        Variant size = AssetCacheSizeSetting.Normalize(saved.Values.GetValueOrDefault(("additional", AssetCacheSizeKey)));

        cache.Configure(automatic.VariantType != Variant.Type.Bool || automatic.AsBool(), size.VariantType == Variant.Type.Nil ? AssetByteCache.DefaultSizeMiB : size.AsInt32());
    }

    internal static Color BoyTransparencyColor()
    {
        GameSettings? settings = Instance;

        return new Color((settings?.GetValue("system", "boy_red").AsSingle() ?? DefaultRedPercent) / MaximumPercent, (settings?.GetValue("system", "boy_green").AsSingle() ?? MaximumPercent) / MaximumPercent, (settings?.GetValue("system", "boy_blue").AsSingle() ?? MaximumPercent) / MaximumPercent, (settings?.GetValue("system", "boy_opacity").AsSingle() ?? DefaultBoyOpacityPercent) / MaximumPercent);
    }

    private void ApplyRuntimeSettings(bool mounted)
    {
        if (mounted)
            DiskCache.Configure(GetValue("additional", DiskCacheLimitKey).AsInt32());

        Engine.MaxFps = GetValue("additional", FramerateKey).AsInt32();
        UseBuiltInBackgrounds = GetValue("additional", BuiltInBackgroundsKey).AsBool();
        HighPolyCampus = GetValue("additional", CampusModelsKey).AsBool();
        CorrectCampusAnimations = GetValue("additional", CampusCorrectionKey).AsBool();
        CampusPhysics = GetValue("additional", CampusPhysicsKey).AsBool();
        ApplyDisplaySettings(mounted);

        if (!mounted)
            return;

        if (HasDesktopResolution)
            RememberStartupDisplay();

        if (SubtitlesEnabled)
            _ = Assets.Instance.Subtitles;

        ApplyCursorMode();
        ApplyWorldSpeed();
    }

    private void ApplyRuntimeChange(string key, Variant normalized)
    {
        switch (key)
        {
            case AutomaticAssetCacheKey:
                Assets.Instance.ConfigureAssetCache(normalized.AsBool(), GetValue("additional", AssetCacheSizeKey).AsInt32());

                break;
            case AssetCacheSizeKey when !GetValue("additional", AutomaticAssetCacheKey).AsBool():
                Assets.Instance.ConfigureAssetCache(false, normalized.AsInt32());

                break;
            case DiskCacheLimitKey:
                DiskCache.Configure(normalized.AsInt32());

                break;
            case "cursor_unlocked":
                ApplyCursorMode();

                break;
            case "global_speed_enabled":
            case "global_speed":
                ApplyWorldSpeed();

                break;
            case SubtitlesEnabledKey when normalized.AsBool():
                _ = Assets.Instance.Subtitles;

                break;
            case ResolutionWidthKey or ResolutionHeightKey or FullscreenKey:
                ScheduleWindowSettings();

                break;
            case FramerateKey:
                Engine.MaxFps = normalized.AsInt32();

                break;
            case BuiltInBackgroundsKey:
                UseBuiltInBackgrounds = normalized.AsBool();
                Assets.Instance.ClearBackgroundTextures();

                break;
            case CampusModelsKey:
                HighPolyCampus = normalized.AsBool();

                break;
            case CampusCorrectionKey:
                CorrectCampusAnimations = normalized.AsBool();

                break;
            case CampusPhysicsKey:
                CampusPhysics = normalized.AsBool();

                break;
            case VSyncKey:
                ApplyVSync();

                break;
            case AntialiasingKey:
                ApplyAntialiasing(GetTree().Root, ActiveAntialiasing);

                break;
            case ShadowResolutionKey:
                ApplyDirectionalShadowResolution();

                break;
            default:
                return;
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
}