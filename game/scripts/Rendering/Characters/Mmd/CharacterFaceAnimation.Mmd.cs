using AAReborn.Rendering.Characters.Mmd;

namespace AAReborn.Rendering.Characters.Shared.Face;

internal sealed partial class CharacterFaceAnimation
{
    private MmdFaceMotion.AuthoredShapes? _paletteFace;

    internal void PreparePalette(MmdFaceMotion.AuthoredShapes face)
    {
        if (_paletteFace == face)
            return;

        BuildPalette(MmdFaceMotion.Palette(face));
        _paletteFace = face;
    }
}