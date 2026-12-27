using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Content.Original;
using AAReborn.Rendering.Characters;
using AAReborn.Rendering.Characters.Shared.Materials;
using Godot;
using CharacterLighting = AAReborn.Rendering.Characters.Shared.Materials.CharacterLighting;

namespace AAReborn.Rendering.Creator.Thumbnails;

internal sealed partial class CreatorThumbnailRenderer
{
    private const int NeutralHairPartCount = 4;
    private PreviewBase? _base;
    private int _styleGender;
    private Dictionary<int, OriginalWardrobeCatalog.Style>? _styles;

    private RosterMember CreatePreviewMember(CreatorThumbnailRequest request)
    {
        string catalogField = CreatorThumbnailRequest.ThumbnailField(request.CatalogField);
        var document = CreatorDocument.New(request.Gender);
        document.Set("face", (uint)request.FaceSlot);

        if (catalogField == "lipColor")
            document.Set("lipOpacity", 100);

        for (var part = 0; part < NeutralHairPartCount; part++)
            document.Set($"hair{part}", 0);

        document.Set("hairColor", 0xff685449);
        document.Set("eyebrowColor", 0xff685449);

        if (catalogField == "outfit")
        {
            if (_styles is null || _styleGender != document.Gender)
            {
                _styles = CreatorCatalog.OutfitStyles(document.Gender).ToDictionary(static style => style.Id);
                _styleGender = document.Gender;
            }

            OriginalWardrobeCatalog.Style style = _styles[request.ChoiceId];
            WardrobeOutfit outfit = document.Wardrobe[(int)WardrobeSlot.Uniform].SelectStyle(style);
            bool male = request.Gender == 0;

            if (OriginalWardrobeCatalog.DefaultPalette(male, request.ChoiceId, Assets.Instance.ReadOptionalMember, Assets.Instance.ReadRegisteredMember) is { } palette)
                outfit = outfit.ResetPalette(palette);

            document.Wardrobe[(int)WardrobeSlot.Uniform] = outfit;
        }
        else if (CreatorCatalog.EyeTextureKind(catalogField) is { } eyeKind)
        {
            if (request.FileName is null)
                document.Set(catalogField, (uint)request.ChoiceId);
            else
                document.SetEyeTextureFile(eyeKind, request.FileName);
        }
        else
        {
            document.Set(catalogField, (uint)request.ChoiceId);
        }

        if (request.EmbeddedTexture is { } embedded)
            document.EmbeddedAssets = [embedded];

        return document.ToMember();
    }

    private PreviewBase CatalogModel(CreatorThumbnailRequest request, RosterMember member, CharacterLightingBinding lighting, CatalogThumbnailKind kind)
    {
        string field = CreatorCatalog.HairPart(request.CatalogField).HasValue ? "hair" : CreatorThumbnailRequest.ThumbnailField(request.CatalogField);
        int face = field == "face" ? request.ChoiceId : request.FaceSlot;

        if (_base is { } cached && cached.Field == field && cached.Gender == request.Gender && cached.FaceSlot == face)
        {
            CharacterLighting.ForModel(cached.Catalog.Model)!.Configure(lighting);

            return cached;
        }

        _base?.Catalog.Model.Free();
        _base = null;
        ReleaseSkeletons(_baseSkeletons);
        CharacterModel.CatalogModel catalog;

        if (kind == CatalogThumbnailKind.Outfit)
        {
            CharacterModel.BuildResult mannequin = CharacterModel.Build(member, (int)WardrobeSlot.Uniform, false, CharacterModel.WardrobePreviewMode.Catalog, null, lighting: lighting);
            catalog = new CharacterModel.CatalogModel(mannequin.Model, mannequin.DressCatalogModel);
        }
        else
        {
            catalog = CharacterModel.BuildCatalogHead(member, lighting, field);
        }

        _base = new PreviewBase(catalog, field, request.Gender, face, catalog.Model.GetChildren().ToHashSet());

        return _base;
    }

    private sealed record PreviewBase(CharacterModel.CatalogModel Catalog, string Field, int Gender, int FaceSlot, HashSet<Node> Permanent);
}