using AAReborn.AssetLoading;

namespace AAReborn.Characters.Appearance.Overrides;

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

    private string EyeTextureName(ExternalTextureKind kind)
    {
        return _editedEyeTextures?.Texture(kind) ??
            kind switch
            {
                ExternalTextureKind.LeftEye => _metadata.LeftEye,
                ExternalTextureKind.RightEye => _metadata.RightEye,
                ExternalTextureKind.Highlight => _metadata.EyeHighlight,
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            };
    }

    internal AssetFile? FindEyeTexture(ExternalTextureKind kind)
    {
        string name = EyeTextureName(kind);

        if (name.Length == 0)
            return null;

        AssetFile? edited = FindTexture(name);

        if (edited is not null)
            return edited;

        string folder = kind == ExternalTextureKind.Highlight ? "hilight" : "eye";
        var path = $"texture/{folder}/{name}";
        byte[]? bytes = ReadLooseAsset(path, true) ?? CharacterEyeTextures.ReadPackedIris(path);

        if (bytes is null)
            Assets.Instance?.ReportMissingAsset(path);

        return bytes is null ? null : new AssetFile(name, bytes);
    }
}