using Godot;

namespace AAReborn.Rendering;

internal static class ViewportResolution
{
    private const int MinimumDimension = 2;

    internal static void FitWindow(SubViewport viewport, Vector2I logicalSize)
    {
        viewport.Msaa3D = (Viewport.Msaa)ProjectSettings.GetSetting(
            "rendering/anti_aliasing/quality/msaa_3d", (int)Viewport.Msaa.Msaa8X).AsInt32();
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
            window.SizeChanged += Resize;
            viewport.TreeExiting += () => window.SizeChanged -= Resize;
            Resize();

            void Resize()
            {
                // Keep the original layout aspect ratio, including when the window is letterboxed.
                var scale = window.GetFinalTransform().Scale;
                float pixelScale = Mathf.Min(scale.X, scale.Y);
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
