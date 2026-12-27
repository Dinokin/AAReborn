using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Characters.Creator;

internal sealed partial class CreatorDocument
{
    private byte[]? _eyeAndHairCard;
    private AauEyeEdits? _importedEyeNames;
    private string _importedHairHighlight = "";
    private IReadOnlyList<CharacterEmbeddedAsset> _importedIris = [];
    private byte[]? _irisAssetCard;

    internal AauEyeEdits? EyeEdits => CurrentLook.EyeEdits;
    internal string? EditedHairHighlight => CurrentLook.EditedHairHighlight;

    internal string HairHighlight
    {
        get
        {
            if (EditedHairHighlight is { } edited)
                return edited;

            ReadImportedEyesAndHair();

            return _importedHairHighlight;
        }
    }

    internal void SetHairHighlight(string filename)
    {
        ReadImportedEyesAndHair();
        string name = filename.Replace('\\', '/');
        CurrentLook.EditedHairHighlight = name.Equals(_importedHairHighlight, StringComparison.OrdinalIgnoreCase) ? null : name;
    }

    private void ReadImportedEyesAndHair()
    {
        if (ReferenceEquals(_eyeAndHairCard, AppearanceCard))
            return;

        AauCardMetadata? metadata = AppearanceCard.Length == 0 ? null : AauCardMetadata.Read(AppearanceCard, RosterCard.PreviewLength(AppearanceCard), false);

        _importedEyeNames = metadata is null ? null : new AauEyeEdits(metadata.LeftEye, metadata.RightEye, metadata.EyeHighlight);
        _importedHairHighlight = metadata?.HairHighlight ?? "";
        _importedExtraHair = metadata?.ExtraHairByPart;
        _eyeAndHairCard = AppearanceCard;
    }

    private string NamedIris(ExternalTextureKind kind)
    {
        string named = GetEyeTextureFile(kind);

        if (named.Length == 0 && kind == ExternalTextureKind.RightEye)
            named = GetEyeTextureFile(ExternalTextureKind.LeftEye);

        return named;
    }

    internal string IrisTextureFile(ExternalTextureKind kind)
    {
        string named = NamedIris(kind);

        return named.Length > 0 ? named : CharacterExternalTextures.StockIrisFile(Gender, (int)Get("eyeTexture"));
    }

    private IReadOnlyList<CharacterEmbeddedAsset> EmbeddedIrisTextures()
    {
        if (!ReferenceEquals(_irisAssetCard, ImportedCard))
        {
            if (_importedAssets is { IsValueCreated: true })
            {
                _importedIris = Array.FindAll(_importedAssets.Value, static asset => asset.Path.StartsWith(CharacterExternalTextures.IrisDirectory + "/", StringComparison.OrdinalIgnoreCase));
            }
            else
            {
                CardModelOverrides? packed = RosterCard.HasEmbeddedAssets(ImportedCard) ? CardModelOverrides.Read(ImportedCard, RosterCard.PreviewLength(ImportedCard)) : null;
                _importedIris = packed?.EmbeddedAssets(CharacterExternalTextures.IrisDirectory) ?? [];
            }

            _irisAssetCard = ImportedCard;
        }

        if (_importedIris.Count == 0 && EmbeddedAssets.Length == 0)
            return [];

        var attached = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        foreach (CharacterEmbeddedAsset asset in EmbeddedAssets)
        {
            string path = AauCardMetadata.NormalizeAssetPath(asset.Path);

            if (path.StartsWith(CharacterExternalTextures.IrisDirectory + "/", StringComparison.OrdinalIgnoreCase))
                attached[path] = asset.Bytes;
        }

        var result = new List<CharacterEmbeddedAsset>(_importedIris.Count + attached.Count);

        foreach (CharacterEmbeddedAsset asset in _importedIris)
        {
            if (!attached.ContainsKey(asset.Path))
                result.Add(asset);
        }

        foreach ((string path, byte[] bytes) in attached)
            result.Add(new CharacterEmbeddedAsset(path, bytes));

        return result;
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
                var path = $"{CharacterExternalTextures.IrisDirectory}/{left}";
                CharacterEmbeddedAsset? embedded = EmbeddedIrisTextures().FirstOrDefault(asset => asset.Path.Equals(path, StringComparison.OrdinalIgnoreCase));

                if (CharacterExternalTextures.MatchesStockIris(Gender, left, embedded?.Bytes))
                {
                    left = "";
                    right = "";
                }
            }
        }

        // AA2U only applies split textures when both names are present and AA2Edit reads the left one from the native slot.
        CurrentLook.EyeEdits = (EyeEdits ?? new AauEyeEdits()) with
        {
            LeftIris = left,
            RightIris = right
        };
    }

    internal string GetEyeTextureFile(ExternalTextureKind kind)
    {
        string? edited = EyeEdits?.Texture(kind);

        if (edited is not null)
            return edited;

        if (AppearanceCard.Length == 0)
            return "";

        ReadImportedEyesAndHair();
        string? overrideName = _importedEyeNames?.Texture(kind);

        if (!string.IsNullOrEmpty(overrideName))
            return overrideName;

        if (kind == ExternalTextureKind.RightEye)
            return "";

        return (kind == ExternalTextureKind.Highlight ? CurrentLook.ImportedEyes.Highlight : CurrentLook.ImportedEyes.Iris) ?? "";
    }

    internal void SetEyeTextureFile(ExternalTextureKind kind, string filename)
    {
        AauEyeEdits previous = EyeEdits ?? new AauEyeEdits();

        CurrentLook.EyeEdits = kind switch
        {
            ExternalTextureKind.LeftEye => previous with
            {
                LeftIris = filename
            },
            ExternalTextureKind.RightEye => previous with
            {
                RightIris = filename
            },
            ExternalTextureKind.Highlight => previous with
            {
                Highlight = filename
            },
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }
}