using AAReborn.Content.Original;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Models;
using AAReborn.Formats.Original.Textures;

namespace AAReborn.Characters.Rendering.LowDetail;

internal sealed class CampusAvatarMaterials(CampusAvatarMaterials.CardPalette colors, bool outdoorShoes, string? armSkinTexture) : IDisposable
{
    private const int IndoorShoeChannel = 8;
    private const int OutdoorShoeChannel = 9;
    private const int MaterialSeparatorLength = 3;
    private const int BlendModeShift = 2;
    private const int BlendModeMask = 7;
    private const int AlphaBlendMode = 3;
    private const byte AlphaTestFlag = 0x40;
    private const int LowSkinColumns = 3;
    private const int ArmSkinColumn = 1;
    private const string LowTextureArchive = "jg2p03_00_00";
    private readonly record struct Palette(Color Tint, Vector3 Fill, bool Flat = false);
    private readonly record struct MaterialKey(string Model, string Material, bool TwoSided, byte SurfaceFlags, byte Cutoff, XxMeshStencil Stencil);
    private sealed record PreparedMaterial(string TextureName, Image? TextureImage, Color AlbedoColor, bool EyeHighlight);

    internal sealed class CardPalette
    {
        internal readonly Color Skin, Hair, Brow, LeftEye, RightEye, Glasses;
        internal readonly Color[] Outfit = new Color[WardrobeOutfit.PaletteColorCount];
        internal readonly string IrisTexture, HighlightTexture;
        internal readonly CardModelOverrides? Overrides;
        internal readonly CharacterExternalTextures ExternalTextures;
        internal readonly float TanOpacity;
        internal readonly OriginalCampusAvatarTables.PartsTable Parts;

        internal CardPalette(ReadOnlySpan<byte> card, WardrobeOutfit outfit, int gender, CardModelOverrides? overrides)
        {
            Skin = CharacterModel.ReadAppearanceColor(card, OriginalCardFields.SkinColor);
            Hair = CharacterModel.ReadAppearanceColor(card, OriginalCardFields.HairColor);
            Brow = CharacterModel.ReadAppearanceColor(card, OriginalCardFields.EyebrowColor);
            LeftEye = CharacterModel.ReadAppearanceColor(card, OriginalCardFields.LeftEyeColor);
            RightEye = CharacterModel.ReadAppearanceColor(card, OriginalCardFields.RightEyeColor);
            Glasses = CharacterModel.ReadAppearanceColor(card, OriginalCardFields.GlassesColor);
            FormattableString irisName = $"{(gender == 0 ? 's' : 'a')}00_12_00_00_{card[OriginalCardFields.EyeTexture]:D2}.bmp";
            IrisTexture = FormattableString.Invariant(irisName);
            FormattableString highlightName = $"{(gender == 0 ? 's' : 'a')}00_13_00_00_{card[OriginalCardFields.EyeHighlight]:D2}.bmp";
            HighlightTexture = FormattableString.Invariant(highlightName);
            Overrides = overrides;
            ExternalTextures = CharacterExternalTextures.Resolve(RosterCard.ReadEyeTexturePaths(card), overrides);
            TanOpacity = card[OriginalCardFields.TanOpacity] / 100f;
            for (int outfitColorIndex = 0; outfitColorIndex < Outfit.Length; outfitColorIndex++)
            {
                Outfit[outfitColorIndex] = CharacterModel.ReadAppearanceColor(outfit.Palette[outfitColorIndex]);
            }
            Parts = OriginalCampusAvatarTables.ReadParts(gender, overrides);
        }

        internal string? ArmSkinTexture(XxModel body)
        {
            var arm = Parts.Skins[ArmSkinColumn];
            if (arm.Texture == "0")
                return null;

            return body.Materials.Any(HasTexturedArmMaterial) ? arm.Texture : null;

            bool HasTexturedArmMaterial(XxMaterial material)
            {
                return material.Name == arm.Material && material.Texture.Length > 0;
            }
        }
    }

    private readonly int _shoeChannel = outdoorShoes ? OutdoorShoeChannel : IndoorShoeChannel;
    private string _faceModel = "";
    private readonly Dictionary<MaterialKey, PreparedMaterial> _prepared = [];
    private readonly Dictionary<MaterialKey, Material> _materials = [];

    internal void Prepare(XxModel model, XxFrame frame)
    {
        foreach (var surface in frame.Surfaces)
        {
            if (surface.MaterialIndex >= 0)
                Prepare(model, model.Materials[surface.MaterialIndex], surface);
        }
    }

    private void Prepare(XxModel sourceModel, XxMaterial native, XxSurface surface)
    {
        var materialKey = new MaterialKey(sourceModel.Name, native.Name, surface.TwoSided, surface.Flags, surface.AlphaCutoff, surface.Stencil);
        if (_prepared.ContainsKey(materialKey))
            return;

        int separator = native.Name.IndexOf("_M_", StringComparison.Ordinal);
        string part = separator >= 0 ? native.Name[(separator + MaterialSeparatorLength)..] : native.Name;
        var palette = SelectPalette(part);
        int skinColumn = SkinColumn(sourceModel.Name, native.Name);
        if (skinColumn >= 0)
            palette = null;

        string textureName = native.Texture;
        var meshOverride = colors.Overrides?.FindTexture(textureName);
        byte[]? raw = meshOverride?.Bytes ?? sourceModel.Textures.GetValueOrDefault(textureName);
        textureName = meshOverride?.Name ?? textureName;
        string? selectedTexture = part switch
        {
            _ when skinColumn >= 0 => colors.Parts.Skins[skinColumn].Texture,
            "meL" or "meR" => colors.IrisTexture,
            "mehi" or "mehi_00" => colors.HighlightTexture,
            _ => null,
        };
        AssetFile? external = part switch
        {
            "meL" => colors.ExternalTextures.LeftEye,
            "meR" => colors.ExternalTextures.RightEye,
            "mehi" or "mehi_00" => colors.ExternalTextures.Highlight,
            _ => null
        };
        if (external is not null && meshOverride is null)
        {
            textureName = external.Name;
            raw = external.Bytes;
        }
        else if (selectedTexture is not null && meshOverride is null)
        {
            string archive = skinColumn >= 0 ? LowTextureArchive : "jg2e03_00_00";
            var replacement = colors.Overrides?.FindTexture(selectedTexture) ?? colors.Overrides?.ReadArchive(archive, selectedTexture);
            byte[]? selected = replacement?.Bytes ?? (colors.Overrides is null ? Assets.Instance.ReadGlobalTexture(selectedTexture) ?? Assets.Instance.ReadMember(archive, selectedTexture) : null);
            if (selected is not null || skinColumn >= 0)
            {
                textureName = replacement?.Name ?? selectedTexture;
                raw = selected;
            }
        }

        var image = raw is null || palette?.Flat == true ? null : CharacterTextureFormat.DecodeImage(textureName, raw);
        try
        {
            if (image is not null && skinColumn >= 0)
            {
                float tanStrength = SkinTanStrength(skinColumn, meshOverride is null ? selectedTexture : null);
                CharacterModel.ComposeLowSkin(image, colors.Skin, tanStrength);
            }
            else if (image is not null && palette is { } tint)
            {
                Modulate(image, tint);
                if (part is "meL" or "meR")
                {
                    // Native iris alpha carries palette coverage, not surface transparency.
                    image.Convert(Image.Format.Rgb8);
                }
            }

            image?.FixAlphaEdges();
            image?.GenerateMipmaps();
            var albedo = image is not null ? Colors.White : palette is { } flat ? TintWithFill(flat) : native.Color;
            _prepared.Add(materialKey, new(textureName, image, albedo, part.StartsWith("mehi", StringComparison.Ordinal)));
        }
        catch
        {
            image?.Dispose();
            throw;
        }
    }

    internal Material Get(XxModel sourceModel, XxMaterial native, XxSurface surface)
    {
        var materialKey = new MaterialKey(sourceModel.Name, native.Name, surface.TwoSided, surface.Flags, surface.AlphaCutoff, surface.Stencil);
        if (_materials.TryGetValue(materialKey, out var cached))
            return cached;

        var prepared = _prepared[materialKey];
        _prepared.Remove(materialKey);
        using var image = prepared.TextureImage;
        bool alphaBlend = prepared.EyeHighlight || ((surface.Flags >> BlendModeShift) & BlendModeMask) == AlphaBlendMode;
        bool alphaTest = (surface.Flags & AlphaTestFlag) != 0;
        var material = new StandardMaterial3D
        {
            ResourceName = native.Name,
            AlbedoTexture = image is null ? null : ImageTexture.CreateFromImage(image),
            AlbedoColor = prepared.AlbedoColor,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            CullMode = surface.TwoSided ? BaseMaterial3D.CullModeEnum.Disabled : BaseMaterial3D.CullModeEnum.Front,
            TextureFilter = native.Name == "L00_M_line" ? BaseMaterial3D.TextureFilterEnum.Linear
                : BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
            BlendMode = prepared.EyeHighlight ? BaseMaterial3D.BlendModeEnum.Add : BaseMaterial3D.BlendModeEnum.Mix,
            DepthDrawMode = alphaBlend ? BaseMaterial3D.DepthDrawModeEnum.Disabled : BaseMaterial3D.DepthDrawModeEnum.OpaqueOnly,
            Transparency = alphaBlend ? BaseMaterial3D.TransparencyEnum.Alpha :
                alphaTest ? BaseMaterial3D.TransparencyEnum.AlphaScissor : BaseMaterial3D.TransparencyEnum.Disabled,
            AlphaScissorThreshold = surface.AlphaCutoff / (float)byte.MaxValue,
        };
        if (material.AlbedoTexture is { } texture)
        {
            texture.ResourceName = prepared.TextureName;
        }

        CharacterStencil.Apply(material, surface.Stencil);
        _materials.Add(materialKey, material);

        return material;
    }

    public void Dispose()
    {
        foreach (var material in _prepared.Values)
            material.TextureImage?.Dispose();

        _prepared.Clear();
        _materials.Clear();
    }

    private int SkinColumn(string model, string material)
    {
        var table = colors.Parts.Skins;
        bool face = model == _faceModel;
        int firstSkinColumn = face ? LowSkinColumns - 1 : 0;
        int skinColumnEnd = face ? LowSkinColumns : LowSkinColumns - 1;
        for (int skinColumnIndex = firstSkinColumn; skinColumnIndex < skinColumnEnd; skinColumnIndex++)
        {
            if (table[skinColumnIndex].Material.Equals(material, StringComparison.Ordinal))
                return skinColumnIndex;
        }

        return -1;
    }

    private float SkinTanStrength(int skinColumn, string? selectedTexture)
    {
        // AA2 writes the untanned arm pass last when skin entries share a generated texture.
        bool usesArmSkin = skinColumn == ArmSkinColumn || (selectedTexture is not null && selectedTexture == armSkinTexture);

        return usesArmSkin ? 0 : colors.TanOpacity;
    }

    internal void SetFaceModel(string name)
    {
        _faceModel = name;
    }

    private Palette? SelectPalette(string part)
    {
        var clothFill = new Vector3(18, 23, 25);
        var skinFill = new Vector3(0, 12, 12);
        var primaryClothFill = new Vector3(18, 17, 20);
        var sockFill = new Vector3(13, 16, 19);

        return part switch
        {
            "body_00" => new(colors.Skin, skinFill, Flat: true),
            "body_01" => new(colors.Skin, skinFill),
            "kami_00" => new(colors.Hair, Vector3.Zero),
            "mayu_00" => new(colors.Brow, Vector3.Zero),
            "megane_00" => new(colors.Glasses, Vector3.Zero),
            "meL" => new(colors.LeftEye, Vector3.Zero),
            "meR" => new(colors.RightEye, Vector3.Zero),
            "huku_00" => new(colors.Outfit[0], primaryClothFill),
            "huku_01" => new(colors.Outfit[1], clothFill),
            "huku_02" => new(colors.Outfit[2], clothFill),
            "huku_03" => new(colors.Outfit[3], clothFill),
            "Lo_00" => new(colors.Outfit[4], clothFill),
            "Lo_01" => new(colors.Outfit[5], clothFill),
            "sitagi_00" or "sitagi_01" or "sitagi_02" => new(colors.Outfit[6], clothFill),
            "ko_00" or "kh_00" or "kr_00" or "kc_00" or "kp_00" or "kp_01" or "kutusita_00"
                => new(colors.Outfit[7], sockFill),
            "kutuU_00" or "kutuK_00" or "kutuS_00" or "kutuP_00" => new(colors.Outfit[_shoeChannel], clothFill),
            _ => null,
        };
    }

    private static void Modulate(Image image, Palette palette)
    {
        image.ClearMipmaps();
        image.Convert(Image.Format.Rgba8);
        var pixels = image.GetData();
        for (int pixelByteOffset = 0; pixelByteOffset < pixels.Length; pixelByteOffset += 4)
        {
            for (int channel = 0; channel < 3; channel++)
            {
                float modulated = pixels[pixelByteOffset + channel] * palette.Tint[channel] + palette.Fill[channel];
                int rounded = Mathf.RoundToInt(modulated);
                pixels[pixelByteOffset + channel] = (byte)Mathf.Clamp(rounded, 0, 255);
            }
        }

        int imageWidth = image.GetWidth();
        int imageHeight = image.GetHeight();
        image.SetData(
            imageWidth,
            imageHeight,
            false,
            Image.Format.Rgba8,
            pixels);
    }

    private static Color TintWithFill(Palette palette)
    {
        float redWithFill = palette.Tint.R + palette.Fill.X / 255;
        float clampedRed = Mathf.Min(redWithFill, 1);
        float greenWithFill = palette.Tint.G + palette.Fill.Y / 255;
        float clampedGreen = Mathf.Min(greenWithFill, 1);
        float blueWithFill = palette.Tint.B + palette.Fill.Z / 255;
        float clampedBlue = Mathf.Min(blueWithFill, 1);

        return new(
        clampedRed,
        clampedGreen,
        clampedBlue);
    }
}
