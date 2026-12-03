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

    internal static void FitWindow(SubViewport viewport, Vector2I logicalSize, Control? surface = null)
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
                if (surface is not null)
                {
                    var transform = window.GetFinalTransform() * surface.GetGlobalTransformWithCanvas();
                    var pixels = surface.Size * transform.Scale.Abs();
                    viewport.Size = new(Math.Max(MinimumDimension, Mathf.RoundToInt(pixels.X)), Math.Max(MinimumDimension, Mathf.RoundToInt(pixels.Y)));
                    return;
                }

                // Keep the original layout aspect ratio, including when the window is letterboxed.
                var scale = window.GetFinalTransform().Scale;
                float pixelScale = Mathf.Min(scale.X, scale.Y);
                if (settings is not null && GameSettings.HasDesktopResolution && window.Mode is Window.ModeEnum.Fullscreen or Window.ModeEnum.ExclusiveFullscreen)
                {
                    var resolution = settings.Resolution;
                    var layout = window.ContentScaleSize;
                    pixelScale = Mathf.Min(pixelScale, Mathf.Min((float)resolution.X / layout.X, (float)resolution.Y / layout.Y));
                }
                float scaledWidth = logicalSize.X * pixelScale;
                int roundedWidth = Mathf.RoundToInt(scaledWidth);
                int width = Mathf.Max(MinimumDimension, roundedWidth);
                float scaledHeight = logicalSize.Y * pixelScale;
                int roundedHeight = Mathf.RoundToInt(scaledHeight);
                int height = Mathf.Max(MinimumDimension, roundedHeight);
                viewport.Size = new Vector2I(width, height);
            }
        }
    }
}
