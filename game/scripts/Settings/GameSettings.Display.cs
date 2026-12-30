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
    Smaa = 5
}

internal enum GsrQuality
{
    Off = 0,
    UltraQuality = 1,
    Quality = 2,
    Balanced = 3,
    Performance = 4
}

internal enum ShadowResolution
{
    Off = 0,
    Pixels256 = 1,
    Pixels512 = 2,
    Pixels1024 = 3,
    Pixels2048 = 4,
    Pixels4096 = 5,
    Pixels8192 = 6
}

public partial class GameSettings
{
    internal const string ResolutionWidthKey = "resolution_width";
    internal const string ResolutionHeightKey = "resolution_height";
    internal const string FullscreenKey = "fullscreen";
    internal const string FramerateKey = "framerate";
    internal const string VSyncKey = "vsync";
    internal const string AntialiasingKey = "antialiasing";
    internal const string SnapdragonGsrKey = "snapdragon_gsr";
    internal const string ShadowResolutionKey = "shadow_resolution";
    private const int MinimumResolutionWidth = 1280;
    private const int MinimumResolutionHeight = 720;
    private const int MinimumFramerate = 30;
    internal const AntialiasingMode DefaultAntialiasing = AntialiasingMode.Off;
    private const ShadowResolution DefaultShadowResolution = ShadowResolution.Pixels1024;
    internal static readonly Vector2I MinimumResolution = new(MinimumResolutionWidth, MinimumResolutionHeight);
    private bool _displayDirty;
    private bool _windowSettingsPending;
    internal static bool HasDesktopResolution => OS.HasFeature("pc");
    internal static bool ShadowsEnabled => EnabledShadowMapSize > 0;
    internal static int EnabledShadowMapSize => ShadowPixels((ShadowResolution)(Instance?.GetValue("additional", ShadowResolutionKey).AsInt32() ?? (int)DefaultShadowResolution));

    internal Vector2I Resolution => new(GetValue("additional", ResolutionWidthKey).AsInt32(), GetValue("additional", ResolutionHeightKey).AsInt32());

    internal AntialiasingMode ActiveAntialiasing => (AntialiasingMode)GetValue("additional", AntialiasingKey).AsInt32();

    internal GsrQuality ActiveGsrQuality => (GsrQuality)GetValue("additional", SnapdragonGsrKey).AsInt32();

    internal event Action? WindowSettingsApplied;

    internal static bool IsShadowSetting(string group, string key) => (group, key) is ("additional", ShadowResolutionKey);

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
            _ => throw new ArgumentOutOfRangeException(nameof(resolution), resolution, null)
        };
    }

    private void ApplyDisplaySettings(bool applyWindow)
    {
        ApplyVSync();
        Window window = GetTree().Root;
        ApplyAntialiasing(window, ActiveAntialiasing);
        ApplyDirectionalShadowResolution();

        if (HasDesktopResolution)
        {
            window.MinSize = MinimumResolution;

            if (applyWindow)
                ApplyWindowSettings();
        }
    }

    internal static void ApplyAntialiasing(Viewport viewport, AntialiasingMode mode)
    {
        viewport.Msaa3D = mode switch
        {
            AntialiasingMode.Msaa2X => Viewport.Msaa.Msaa2X,
            AntialiasingMode.Msaa4X => Viewport.Msaa.Msaa4X,
            AntialiasingMode.Msaa8X => Viewport.Msaa.Msaa8X,
            _ => Viewport.Msaa.Disabled
        };

        viewport.ScreenSpaceAA = mode switch
        {
            AntialiasingMode.Fxaa => Viewport.ScreenSpaceAAEnum.Fxaa,
            AntialiasingMode.Smaa => Viewport.ScreenSpaceAAEnum.Smaa,
            _ => Viewport.ScreenSpaceAAEnum.Disabled
        };
    }

    private static void ApplyDirectionalShadowResolution()
    {
        bool use16Bits = ProjectSettings.GetSettingWithOverride("rendering/lights_and_shadows/directional_shadow/16_bits").AsBool();
        // A thumbnail render in flight can still have shadow casting enabled when the setting changes to Off.
        int atlasSize = Math.Max(EnabledShadowMapSize, ShadowPixels(ShadowResolution.Pixels256));
        RenderingServer.DirectionalShadowAtlasSetSize(atlasSize, use16Bits);
    }

    private void ApplyVSync()
    {
        if (HasDesktopResolution)
            DisplayServer.WindowSetVsyncMode(GetValue("additional", VSyncKey).AsBool() ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled);
    }

    private void ScheduleWindowSettings()
    {
        _displayDirty = true;

        if (_windowSettingsPending)
            return;

        _windowSettingsPending = true;
        Callable.From(ApplyWindowSettings).CallDeferred();
    }

    private void ApplyWindowSettings()
    {
        _windowSettingsPending = false;
        Window window = GetTree().Root;
        Window.ModeEnum mode = ConfiguredWindowMode();

        if (window.Mode != mode)
            window.Mode = mode;

        if (mode == Window.ModeEnum.Windowed)
        {
            Vector2I size = WindowedResolution();

            if (window.Size != size)
                window.Size = size;
        }

        WindowSettingsApplied?.Invoke();
    }

    private Window.ModeEnum ConfiguredWindowMode() => GetValue("additional", FullscreenKey).AsBool() ? Window.ModeEnum.Fullscreen : Window.ModeEnum.Windowed;

    private Vector2I WindowedResolution() => Resolution.Min(DisplayServer.ScreenGetSize().Max(MinimumResolution));

    private void RememberStartupDisplay()
    {
        StartupDisplayFile.Write(WindowedResolution(), ConfiguredWindowMode());
    }
}