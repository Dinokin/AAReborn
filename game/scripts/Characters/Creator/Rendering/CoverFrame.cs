using Godot;

namespace AAReborn.Characters.Creator.Rendering;

internal static class CoverFrame
{
    internal static ImageTexture Import(Image image)
    {
        Vector2I size = image.GetSize().Min(CreatorCoverOverlay.RenderSize);

        if (size != image.GetSize())
            image.Resize(size.X, size.Y, Image.Interpolation.Lanczos);

        return ImageTexture.CreateFromImage(image);
    }
}