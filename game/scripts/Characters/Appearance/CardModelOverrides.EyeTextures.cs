using AAReborn.Characters.Rendering.Shared;

namespace AAReborn.Characters.Appearance;

internal sealed record AauEyeEdits(string? LeftIris = null, string? RightIris = null, string? Highlight = null)
{
    internal string? Texture(ExternalTextureKind kind)
    {
        return kind switch
        {
            ExternalTextureKind.LeftEye => LeftIris,
            ExternalTextureKind.RightEye => RightIris,
            ExternalTextureKind.Highlight => Highlight,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }
}

internal sealed partial class CardModelOverrides
{
    private AauEyeEdits? _editedEyeTextures;

    internal void ApplyEyeEdits(AauEyeEdits? edits)
    {
        _editedEyeTextures = edits;
    }
}
