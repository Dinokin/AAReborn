using Godot;

internal static class ViewportResolution
{
    internal static void FitWindow(SubViewport viewport, Vector2I logicalSize)
    {
        if (viewport.IsInsideTree())
            Attach();
        else
            viewport.Ready += Attach;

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
                viewport.Size = new Vector2I(
                    Mathf.Max(2, Mathf.RoundToInt(logicalSize.X * pixelScale)),
                    Mathf.Max(2, Mathf.RoundToInt(logicalSize.Y * pixelScale)));
            }
        }
    }
}
