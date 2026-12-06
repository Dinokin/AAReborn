using AAReborn.Settings;
using Godot;

namespace AAReborn.Rendering;

internal static class ViewportResolution
{
    private const int MinimumDimension = 2;

    internal static void ApplyAntialiasing(Viewport viewport, AntialiasingMode mode)
    {
        viewport.Msaa3D = mode switch
        {
            AntialiasingMode.Msaa2X => Viewport.Msaa.Msaa2X,
            AntialiasingMode.Msaa4X => Viewport.Msaa.Msaa4X,
            AntialiasingMode.Msaa8X => Viewport.Msaa.Msaa8X,
            _ => Viewport.Msaa.Disabled,
        };
        viewport.ScreenSpaceAA = mode switch
        {
            AntialiasingMode.Fxaa => Viewport.ScreenSpaceAAEnum.Fxaa,
            AntialiasingMode.Smaa => Viewport.ScreenSpaceAAEnum.Smaa,
            _ => Viewport.ScreenSpaceAAEnum.Disabled,
        };
    }

    internal static void FitWindow(SubViewport viewport, Vector2I logicalSize)
    {
        if (viewport.IsInsideTree())
        {
            Attach();
        }
        else
        {
            viewport.Ready += Attach;
        }

        void Attach()
        {
            var window = viewport.GetWindow();
            var settings = GameSettings.Instance;
            window.SizeChanged += Resize;
            if (settings is not null)
            {
                settings.WindowSettingsApplied += Resize;
                settings.ValueChanged += RefreshAntialiasing;
            }
            viewport.TreeExiting += Detach;
            ApplyAntialiasing(viewport, settings?.ActiveAntialiasing ?? GameSettings.DefaultAntialiasing);
            Resize();

            void Detach()
            {
                window.SizeChanged -= Resize;
                if (settings is not null)
                {
                    settings.WindowSettingsApplied -= Resize;
                    settings.ValueChanged -= RefreshAntialiasing;
                }
            }

            void RefreshAntialiasing(string group, string key)
            {
                if (group == "additional" && key == GameSettings.AntialiasingKey)
                    ApplyAntialiasing(viewport, settings.ActiveAntialiasing);
            }

            void Resize()
            {
                viewport.Size = WindowPixels(window, logicalSize, window.ContentScaleSize);
            }
        }
    }

    internal static Vector2I WindowPixels(Window window, Vector2 logicalSize, Vector2 layoutSize)
    {
        // Keep the original layout aspect ratio, including when the window is letterboxed.
        var scale = window.GetFinalTransform().Scale;
        float pixelScale = Mathf.Min(scale.X, scale.Y);
        if (GameSettings.Instance is { } settings && GameSettings.HasDesktopResolution && window.Mode is Window.ModeEnum.Fullscreen or Window.ModeEnum.ExclusiveFullscreen)
        {
            var resolution = settings.Resolution;
            pixelScale = Mathf.Min(pixelScale, Mathf.Min(resolution.X / layoutSize.X, resolution.Y / layoutSize.Y));
        }

        return new(Mathf.Max(MinimumDimension, Mathf.RoundToInt(logicalSize.X * pixelScale)), Mathf.Max(MinimumDimension, Mathf.RoundToInt(logicalSize.Y * pixelScale)));
    }
}
