using Godot;

namespace AAReborn.Characters.Creator.Rendering;

internal static class CoverFrame
{
    internal static ImageTexture Import(string path)
    {
        using var image = new Image();
        if (image.LoadPngFromBuffer(Godot.FileAccess.GetFileAsBytes(path)) != Error.Ok)
            throw new InvalidDataException("Choose a PNG image for the cover frame.");

        var size = image.GetSize().Min(CreatorCoverOverlay.RenderSize);
        if (size != image.GetSize())
            image.Resize(size.X, size.Y, Image.Interpolation.Lanczos);

        return ImageTexture.CreateFromImage(image);
    }
}
