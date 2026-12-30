using AAReborn.Settings;
using Godot;

namespace AAReborn.Rendering;

internal static class ViewportResolution
{
    private const int MinimumDimension = 2;

    internal static void FitWindow(SubViewport viewport, Vector2I? logicalSize, Control? surface = null, Action<bool>? applyGsr = null)
    {
        if (viewport.IsInsideTree())
            Attach();
        else
            viewport.Ready += Attach;

        void Attach()
        {
            Window window = viewport.GetWindow();
            GameSettings? settings = GameSettings.Instance;
            var renderScale = 1f;
            window.SizeChanged += Resize;

            if (surface is not null)
                surface.Resized += Resize;

            if (settings is not null)
            {
                settings.WindowSettingsApplied += Resize;
                settings.ValueChanged += RefreshRendering;
            }

            viewport.TreeExiting += Detach;
            GameSettings.ApplyAntialiasing(viewport, settings?.ActiveAntialiasing ?? GameSettings.DefaultAntialiasing);
            RefreshResolution();

            void Detach()
            {
                window.SizeChanged -= Resize;

                if (surface is not null)
                    surface.Resized -= Resize;

                if (settings is not null)
                {
                    settings.WindowSettingsApplied -= Resize;
                    settings.ValueChanged -= RefreshRendering;
                }
            }

            void RefreshRendering(string group, string key)
            {
                if (group != "additional")
                    return;

                switch (key)
                {
                    case GameSettings.AntialiasingKey:
                        GameSettings.ApplyAntialiasing(viewport, settings.ActiveAntialiasing);

                        break;
                    case GameSettings.SnapdragonGsrKey when applyGsr is not null:
                        RefreshResolution();

                        break;
                    default:
                        return;
                }
            }

            void RefreshResolution()
            {
                GsrQuality quality = applyGsr is null ? GsrQuality.Off : settings?.ActiveGsrQuality ?? GsrQuality.Off;
                bool wasEnabled = renderScale < 1f;

                renderScale = quality switch
                {
                    GsrQuality.Off => 1f,
                    GsrQuality.UltraQuality => 1f / 1.25f,
                    GsrQuality.Quality => 1f / 1.50f,
                    GsrQuality.Balanced => 1f / 1.75f,
                    GsrQuality.Performance => 1f / 2f,
                    _ => throw new ArgumentOutOfRangeException(nameof(quality))
                };

                bool enabled = quality != GsrQuality.Off;

                if (enabled != wasEnabled)
                    applyGsr?.Invoke(enabled);

                Resize();
            }

            void Resize()
            {
                Vector2 canvasSize = window.GetVisibleRect().Size;
                Vector2 extent = surface?.Size ?? (Vector2?)logicalSize ?? canvasSize;
                viewport.Size = WindowPixels(window, extent * renderScale, canvasSize);
            }
        }
    }

    internal static Vector2I WindowPixels(Window window, Vector2 logicalSize, Vector2? cappedLayoutSize = null)
    {
        Vector2 scale = window.GetFinalTransform().Scale;
        Vector2 pixels = logicalSize * scale;

        if (cappedLayoutSize is { } layoutSize && GameSettings.Instance is { } settings && GameSettings.HasDesktopResolution && window.Mode is Window.ModeEnum.Fullscreen or Window.ModeEnum.ExclusiveFullscreen)
        {
            Vector2I resolution = settings.Resolution;
            Vector2 canvasPixels = layoutSize * scale;
            pixels *= Mathf.Min(1f, Mathf.Min(resolution.X / canvasPixels.X, resolution.Y / canvasPixels.Y));
        }

        return new Vector2I(Mathf.Max(MinimumDimension, Mathf.RoundToInt(pixels.X)), Mathf.Max(MinimumDimension, Mathf.RoundToInt(pixels.Y)));
    }
}