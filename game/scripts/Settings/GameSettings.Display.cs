using AAReborn.Rendering;
using AAReborn.Storage.Settings;
using Godot;

namespace AAReborn.Settings;

internal enum AntialiasingMode
{
    Off = 0,
    Msaa2X = 1,
    Msaa4X = 2,
    Msaa8X = 3,
    Fxaa = 4,
    Smaa = 5,
}

internal enum ShadowResolution
{
    Off = 0,
    Pixels256 = 1,
    Pixels512 = 2,
    Pixels1024 = 3,
    Pixels2048 = 4,
    Pixels4096 = 5,
    Pixels8192 = 6,
}

internal enum ReflectionResolution
{
    Pixels128 = 0,
    Pixels256 = 1,
    Pixels512 = 2,
    Pixels1024 = 3,
    Pixels2048 = 4,
    Pixels4096 = 5,
    Pixels8192 = 6,
}

public partial class GameSettings
{
    internal const string ResolutionWidthKey = "resolution_width";
    internal const string ResolutionHeightKey = "resolution_height";
    internal const string FullscreenKey = "fullscreen";
    internal const string FramerateKey = "framerate";
    internal const string VSyncKey = "vsync";
    internal const string AntialiasingKey = "antialiasing";
    internal const string ShadowResolutionKey = "shadow_resolution";
    internal const string ReflectionResolutionKey = "reflection_resolution";
    private const int MinimumResolutionWidth = 1280;
    private const int MinimumResolutionHeight = 720;
    private const int MinimumFramerate = 30;
    internal const AntialiasingMode DefaultAntialiasing = AntialiasingMode.Off;
    private const ShadowResolution DefaultShadowResolution = ShadowResolution.Pixels1024;
    private const ReflectionResolution DefaultReflectionResolution = ReflectionResolution.Pixels512;
    internal static readonly Vector2I MinimumResolution = new(MinimumResolutionWidth, MinimumResolutionHeight);
    internal static bool HasDesktopResolution => OS.HasFeature("pc");
    internal static bool ShadowsEnabled => EnabledShadowMapSize > 0;
    internal static int EnabledShadowMapSize => Instance is not { } settings || settings.GetValue("system", "show_shadows").AsBool() ? ConfiguredShadowMapSize : 0;
    private static int ConfiguredShadowMapSize => ShadowPixels((ShadowResolution)(Instance?.GetValue("additional", ShadowResolutionKey).AsInt32() ?? (int)DefaultShadowResolution));

    internal event Action? WindowSettingsApplied;
    private bool _windowSettingsPending;

    internal Vector2I Resolution => new(
        GetValue("additional", ResolutionWidthKey).AsInt32(), GetValue("additional", ResolutionHeightKey).AsInt32());

    internal AntialiasingMode ActiveAntialiasing
    {
        get
        {
            var mode = (AntialiasingMode)GetValue("additional", AntialiasingKey).AsInt32();
            return SupportsAntialiasing(mode) ? mode : DefaultAntialiasing;
        }
    }

    internal static bool SupportsAntialiasing(AntialiasingMode mode)
    {
        return mode switch
        {
            AntialiasingMode.Off or AntialiasingMode.Msaa2X or AntialiasingMode.Msaa4X or AntialiasingMode.Msaa8X => true,
            AntialiasingMode.Fxaa or AntialiasingMode.Smaa => RenderingServer.GetCurrentRenderingMethod() is "forward_plus" or "mobile",
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };
    }

    internal static bool IsShadowSetting(string group, string key)
    {
        return (group, key) is ("system", "show_shadows") or ("additional", ShadowResolutionKey);
    }

    internal static int ShadowPixels(ShadowResolution resolution)
    {
        return resolution switch
        {
            ShadowResolution.Off => 0,
            ShadowResolution.Pixels256 => 256,
            ShadowResolution.Pixels512 => 512,
            ShadowResolution.Pixels1024 => 1024,
            ShadowResolution.Pixels2048 => 2048,
            ShadowResolution.Pixels4096 => 4096,
            ShadowResolution.Pixels8192 => 8192,
            _ => throw new ArgumentOutOfRangeException(nameof(resolution), resolution, null),
        };
    }

    internal static int ReflectionPixels(ReflectionResolution resolution)
    {
        return resolution switch
        {
            ReflectionResolution.Pixels128 => 128,
            ReflectionResolution.Pixels256 => 256,
            ReflectionResolution.Pixels512 => 512,
            ReflectionResolution.Pixels1024 => 1024,
            ReflectionResolution.Pixels2048 => 2048,
            ReflectionResolution.Pixels4096 => 4096,
            ReflectionResolution.Pixels8192 => 8192,
            _ => throw new ArgumentOutOfRangeException(nameof(resolution), resolution, null),
        };
    }

    private void ApplyDisplaySettings(bool applyWindow)
    {
        Engine.MaxFps = GetValue("additional", FramerateKey).AsInt32();
        ApplyVSync();
        var window = GetTree().Root;
        ViewportResolution.ApplyAntialiasing(window, ActiveAntialiasing);
        ApplyDirectionalShadowResolution();
        if (HasDesktopResolution)
        {
            window.MinSize = MinimumResolution;
            if (applyWindow)
                ApplyWindowSettings();
        }
    }

    private static void ApplyDirectionalShadowResolution()
    {
        bool use16Bits = ProjectSettings.GetSettingWithOverride("rendering/lights_and_shadows/directional_shadow/16_bits").AsBool();
        // A thumbnail render in flight can still have shadow casting enabled when the setting changes to Off.
        int atlasSize = Math.Max(ConfiguredShadowMapSize, ShadowPixels(ShadowResolution.Pixels256));
        RenderingServer.DirectionalShadowAtlasSetSize(atlasSize, use16Bits);
    }

    private void ApplyVSync()
    {
        DisplayServer.WindowSetVsyncMode(GetValue("additional", VSyncKey).AsBool()
            ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled);
    }

    private void ScheduleWindowSettings()
    {
        if (_windowSettingsPending)
            return;

        _windowSettingsPending = true;
        Callable.From(ApplyWindowSettings).CallDeferred();
    }

    private void ApplyWindowSettings()
    {
        _windowSettingsPending = false;
        var window = GetTree().Root;
        var mode = ConfiguredWindowMode();
        if (window.Mode != mode)
            window.Mode = mode;

        if (mode == Window.ModeEnum.Windowed)
        {
            var size = WindowedResolution();
            if (window.Size != size)
                window.Size = size;
        }

        WindowSettingsApplied?.Invoke();
    }

    private Window.ModeEnum ConfiguredWindowMode()
    {
        return GetValue("additional", FullscreenKey).AsBool() ? Window.ModeEnum.Fullscreen : Window.ModeEnum.Windowed;
    }

    private Vector2I WindowedResolution()
    {
        return Resolution.Min(DisplayServer.ScreenGetSize().Max(MinimumResolution));
    }

    private void RememberStartupDisplay()
    {
        SettingsFile.WriteStartupDisplay(WindowedResolution(), ConfiguredWindowMode());
    }
}
