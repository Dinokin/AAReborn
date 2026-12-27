using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Characters.Creator;
using Godot;

namespace AAReborn.Rendering.Creator.Thumbnails;

internal enum CatalogThumbnailKind
{
    FrontHair = 0,
    SideHair = 1,
    BackHair = 2,
    ExtraHair = 3,
    General = -1,
    Outfit = -2,
    Eye = -3,
    Eyebrow = -4,
    Lips = -5,
    Glasses = -6,
    Face = -7
}

internal sealed record CreatorThumbnailRequest(string CacheKey, string CatalogField, int ChoiceId, int Gender, string? FileName, int Generation, Vector2I RenderSize)
{
    internal bool IsSwatch => CatalogField == CreatorCatalog.HairHighlightField || CreatorCatalog.IsPattern(CatalogField) || CreatorCatalog.IsBodyTexture(CatalogField);

    internal CatalogThumbnailKind RenderKind
    {
        get
        {
            return CatalogField switch
            {
                "outfit" => CatalogThumbnailKind.Outfit,
                "face" => CatalogThumbnailKind.Face,
                "glasses" => CatalogThumbnailKind.Glasses,
                "irisShape" or "eyeTexture" or CreatorCatalog.RightIrisField or "eyeHighlight" or "eyelid" or "upperLash" or "lowerLash" => CatalogThumbnailKind.Eye,
                "eyebrow" => CatalogThumbnailKind.Eyebrow,
                "lipColor" => CatalogThumbnailKind.Lips,
                _ => (CatalogThumbnailKind)(CreatorCatalog.HairPart(CatalogField) ?? (int)CatalogThumbnailKind.General)
            };
        }
    }

    internal int PatternSlot { get; init; }

    internal CreatorCatalog.TanMask[]? TanMasks { get; init; }

    internal CharacterEmbeddedAsset? EmbeddedTexture { get; init; }

    internal int FaceSlot { get; init; }

    internal ulong ButtonInstanceId { get; init; }
    internal static string ThumbnailField(string catalogField) => catalogField == CreatorCatalog.RightIrisField ? "eyeTexture" : catalogField;
}

internal sealed record CreatorThumbnailResult(CreatorThumbnailRequest Request, Image? Image, string? Error);