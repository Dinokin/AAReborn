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
            _ => Viewport.Msaa.Disabled
        };

        viewport.ScreenSpaceAA = mode switch
        {
            AntialiasingMode.Fxaa => Viewport.ScreenSpaceAAEnum.Fxaa,
            AntialiasingMode.Smaa => Viewport.ScreenSpaceAAEnum.Smaa,
            _ => Viewport.ScreenSpaceAAEnum.Disabled
        };
    }

    internal static void FitWindow(SubViewport viewport, Vector2I? logicalSize, Control? surface = null, float widthFactor = 1)
    {
        if (viewport.IsInsideTree())
            Attach();
        else
            viewport.Ready += Attach;

        void Attach()
        {
            Window window = viewport.GetWindow();
            GameSettings? settings = GameSettings.Instance;
            window.SizeChanged += Resize;

            if (surface is not null)
                surface.Resized += Resize;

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

                if (surface is not null)
                    surface.Resized -= Resize;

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
                Vector2 canvasSize = window.GetVisibleRect().Size;
                Vector2 extent = surface?.Size ?? logicalSize ?? canvasSize;
                extent.X *= widthFactor;
                viewport.Size = WindowPixels(window, extent, canvasSize);
            }
        }
    }

    internal static Vector2I WindowPixels(Window window, Vector2 logicalSize, Vector2 layoutSize)
    {
        Vector2 scale = window.GetFinalTransform().Scale;
        Vector2 pixels = logicalSize * scale;

        if (GameSettings.Instance is { } settings && GameSettings.HasDesktopResolution && window.Mode is Window.ModeEnum.Fullscreen or Window.ModeEnum.ExclusiveFullscreen)
        {
            Vector2I resolution = settings.Resolution;
            // Apply the same cap to every surface, including centered conversation previews.
            Vector2 canvasPixels = layoutSize * scale;
            pixels *= Mathf.Min(1f, Mathf.Min(resolution.X / canvasPixels.X, resolution.Y / canvasPixels.Y));
        }

        return new Vector2I(Mathf.Max(MinimumDimension, Mathf.RoundToInt(pixels.X)), Mathf.Max(MinimumDimension, Mathf.RoundToInt(pixels.Y)));
    }
}