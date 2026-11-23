using AAReborn.Formats.AA2U;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Characters.Creator;

internal sealed partial class CreatorDocument
{
    private NativeEyeTexturePaths _importedEyeTextures;
    private NativeEyeTexturePaths _styledEyeTextures;

    internal AauEyeEdits? SelectedEyeEdits => _aauEyeEdits.GetValueOrDefault(AauStyleIndex);
    internal bool HasAauEyeEdits => _aauEyeEdits.Count > 0;

    internal string IrisTextureFile(ExternalTextureKind kind)
    {
        string named = GetEyeTextureFile(kind);
        if (named.Length == 0 && kind == ExternalTextureKind.RightEye)
            named = GetEyeTextureFile(ExternalTextureKind.LeftEye);

        return named.Length > 0 ? named : CharacterExternalTextures.StockIrisFile(Gender, (int)Get("eyeTexture"));
    }

    internal IReadOnlyList<CharacterEmbeddedAsset> EmbeddedIrisTextures()
    {
        bool hasCardAssets = RosterCard.HasEmbeddedAssets(ImportedCard);
        if (!hasCardAssets && EmbeddedAssets.Length == 0)
            return [];

        var overrides = hasCardAssets ? CardModelOverrides.ReadStyle(ImportedCard, RosterCard.PreviewLength(ImportedCard), AauStyleIndex) : null;

        return (overrides ?? new CardModelOverrides()).WithEmbeddedAssets(EmbeddedAssets).EmbeddedAssets(CharacterExternalTextures.IrisDirectory);
    }

    internal void SetIrisTexture(ExternalTextureKind kind, string filename)
    {
        if (filename.Equals(IrisTextureFile(kind), StringComparison.OrdinalIgnoreCase))
            return;

        string left = kind == ExternalTextureKind.LeftEye ? filename : IrisTextureFile(ExternalTextureKind.LeftEye);
        string right = kind == ExternalTextureKind.RightEye ? filename : IrisTextureFile(ExternalTextureKind.RightEye);
        int stock = CharacterExternalTextures.StockIrisIndex(left);
        if (stock >= 0)
        {
            Set("eyeTexture", (uint)stock);
            if (left.Equals(right, StringComparison.OrdinalIgnoreCase))
            {
                string path = $"{CharacterExternalTextures.IrisDirectory}/{left}";
                var embedded = EmbeddedIrisTextures().FirstOrDefault(asset => asset.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
                if (CharacterExternalTextures.MatchesStockIris(left, embedded?.Bytes))
                {
                    left = "";
                    right = "";
                }
            }
        }

        // AA2U only applies split textures when both names are present and AA2Edit reads the left one from the native slot.
        StoreEyeEdits((SelectedEyeEdits ?? new AauEyeEdits()) with
        {
            LeftIris = left,
            RightIris = right
        });
    }

    internal string GetEyeTextureFile(ExternalTextureKind kind)
    {
        string? edited = SelectedEyeEdits?.Texture(kind);
        if (edited is not null)
            return edited;

        if (ImportedCard.Length == 0)
            return "";

        int preview = RosterCard.PreviewLength(ImportedCard);
        var overrides = CardModelOverrides.ReadStyle(ImportedCard, preview, AauStyleIndex, loadAssets: false);
        string? overrideName = overrides?.EyeTextureName(kind);
        if (!string.IsNullOrEmpty(overrideName))
            return overrideName;
        if (kind == ExternalTextureKind.RightEye)
            return "";

        var selections = AauStyleIndex == DefaultAauStyle ? _importedEyeTextures : _styledEyeTextures;

        return (kind == ExternalTextureKind.Highlight ? selections.Highlight : selections.Iris) ?? "";
    }

    internal void SetEyeTextureFile(ExternalTextureKind kind, string filename)
    {
        var previous = SelectedEyeEdits ?? new AauEyeEdits();
        var updated = kind switch
        {
            ExternalTextureKind.LeftEye => previous with { LeftIris = filename },
            ExternalTextureKind.RightEye => previous with { RightIris = filename },
            ExternalTextureKind.Highlight => previous with { Highlight = filename },
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        StoreEyeEdits(updated);
    }

    private void StoreEyeEdits(AauEyeEdits edits)
    {
        _aauEyeEdits = new(_aauEyeEdits)
        {
            [AauStyleIndex] = edits
        };
    }

    internal ReadOnlySpan<byte> WriteAauEyeEdits(ReadOnlySpan<byte> chunk)
    {
        return HasAauEyeEdits ? AauCardMetadata.WriteEyeTextures(chunk, _aauEyeEdits) : chunk;
    }
}
