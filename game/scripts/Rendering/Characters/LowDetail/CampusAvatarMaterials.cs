using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Models;
using AAReborn.Formats.Original.Textures;
using AAReborn.Rendering.Characters.Shared.Materials;
using AAReborn.Rendering.Characters.Shared.Native;
using AAReborn.Rendering.Rooms;
using Godot;

namespace AAReborn.Rendering.Characters.LowDetail;

internal sealed class CampusAvatarMaterials(CampusAvatarMaterials.CardPalette colors, WardrobeOutfit outfit, bool outdoorShoes, string? armSkinTexture) : IDisposable
{
    private const int MaterialSeparatorLength = 3;
    private const int BlendModeShift = 2;
    private const int BlendModeMask = 7;
    private const int AlphaBlendMode = 3;
    private const byte AlphaTestFlag = 0x40;
    private const int LowSkinColumns = 3;
    private const int ArmSkinColumn = 1;
    private const int HosierySkinSize = 16;
    private const int RgbaBytes = 4;
    private const int RgbChannels = 3;
    private const string LowTextureArchive = "jg2p03_00_00";
    private const int SharedMaterialLimit = 1024;
    private static readonly Dictionary<SharedMaterialKey, WeakReference<Material>> SharedMaterials = [];
    private readonly Dictionary<MaterialKey, Material> _materials = [];
    private readonly Dictionary<MaterialKey, PreparedMaterial> _prepared = [];

    private readonly GarmentPart _shoePart = outdoorShoes ? GarmentPart.OutdoorShoes : GarmentPart.IndoorShoes;
    private string _faceModel = "";
    private Image? _hosierySkin;

    public void Dispose()
    {
        _hosierySkin?.Dispose();
        _hosierySkin = null;

        foreach (PreparedMaterial material in _prepared.Values)
            material.TextureImage?.Dispose();

        _prepared.Clear();
        _materials.Clear();
    }

    internal void Prepare(XxModel model, XxFrame frame)
    {
        foreach (XxSurface surface in frame.Surfaces)
        {
            if (surface.MaterialIndex >= 0)
                Prepare(model, frame, surface);
        }
    }

    private void Prepare(XxModel sourceModel, XxFrame frame, XxSurface surface)
    {
        ref readonly XxMaterial native = ref sourceModel.Materials[surface.MaterialIndex];
        var materialKey = new MaterialKey(sourceModel.Name, native.Name, frame, surface);

        if (_prepared.ContainsKey(materialKey))
            return;

        int separator = native.Name.IndexOf("_M_", StringComparison.Ordinal);
        string part = separator >= 0 ? native.Name[(separator + MaterialSeparatorLength)..] : native.Name;
        Palette? palette = SelectPalette(part);
        int skinColumn = SkinColumn(sourceModel.Name, native.Name);

        if (skinColumn >= 0)
            palette = null;

        OriginalCampusAvatarTables.WardrobeCompositePart? composite = skinColumn >= 0 ? null : FindWardrobeComposite(native.Name);

        string textureName = native.Texture;
        AssetFile? meshOverride = colors.Overrides?.FindTexture(textureName);
        byte[]? raw = meshOverride?.Bytes ?? sourceModel.Textures.GetValueOrDefault(textureName);
        textureName = meshOverride?.Name ?? textureName;

        string? selectedTexture = part switch
        {
            _ when skinColumn >= 0 => colors.Parts.Skins[skinColumn].Texture,
            _ when composite is not null => composite.Texture,
            "meL" or "meR" => colors.IrisTexture,
            "mehi" or "mehi_00" => colors.HighlightTexture,
            _ => null
        };

        AssetFile? external = part switch
        {
            "meL" => colors.ExternalTextures?.LeftEye,
            "meR" => colors.ExternalTextures?.RightEye,
            "mehi" or "mehi_00" => colors.ExternalTextures?.Highlight,
            _ => null
        };

        if (external is not null && meshOverride is null)
        {
            textureName = external.Name;
            raw = external.Bytes;
        }
        else if (selectedTexture is not null && (meshOverride is null || composite is not null))
        {
            string archive = skinColumn >= 0 || composite is not null ? LowTextureArchive : "jg2e03_00_00";
            TextureSource selected = ReadTexture(archive, selectedTexture);

            if (selected.Bytes is not null || skinColumn >= 0)
            {
                textureName = selected.Name;
                raw = selected.Bytes;
            }
            else
            {
                composite = null;
            }
        }

        CharacterModel.EmbeddedTexture? shared = raw is not null && skinColumn < 0 && composite is null && palette is null ? CharacterModel.EmbeddedTexture.Identify(textureName, raw, true) : null;
        bool highlight = part.StartsWith("mehi", StringComparison.Ordinal);

        if (shared?.Find() is { } cached)
        {
            _prepared.Add(materialKey, new PreparedMaterial(textureName, null, Colors.White, highlight, shared, cached));

            return;
        }

        Image? image = raw is null || palette?.Flat == true ? null : TextureFormat.DecodeImage(textureName, raw, true);

        try
        {
            if (image is not null && skinColumn >= 0)
            {
                float tanStrength = SkinTanStrength(skinColumn, meshOverride is null ? selectedTexture : null);
                CharacterModel.ComposeLowSkin(image, colors.Skin, colors.Tan, tanStrength);
            }
            else if (image is not null && (composite is null || !ComposeWardrobe(image, composite.Mode)) && palette is { } tint)
            {
                Modulate(image, tint);

                if (part is "meL" or "meR")
                    // Native iris alpha carries palette coverage, not surface transparency.
                    image.Convert(Image.Format.Rgb8);
            }

            image?.FixAlphaEdges();
            image?.GenerateMipmaps();
            Color albedo = image is not null ? Colors.White : palette is { } flat ? TintWithFill(flat) : native.Color;
            _prepared.Add(materialKey, new PreparedMaterial(textureName, image, albedo, highlight, shared, null));
        }
        catch
        {
            image?.Dispose();

            throw;
        }
    }

    internal Material Get(XxModel sourceModel, XxFrame frame, XxSurface surface)
    {
        string materialName = sourceModel.Materials[surface.MaterialIndex].Name;
        var materialKey = new MaterialKey(sourceModel.Name, materialName, frame, surface);

        if (_materials.TryGetValue(materialKey, out Material? cached))
            return cached;

        if (!_prepared.Remove(materialKey, out PreparedMaterial? prepared))
            throw new InvalidOperationException($"Material '{materialName}' was not prepared.");

        using Image? image = prepared.TextureImage;
        SharedMaterialKey? shared = prepared.Shared is { } identity && (image is not null || prepared.Cached is not null) ? new SharedMaterialKey(materialKey, identity) : null;

        if (shared is { } key)
            lock (SharedMaterials)
            {
                if (SharedMaterials.TryGetValue(key, out WeakReference<Material>? entry) && entry.TryGetTarget(out Material? existing) && GodotObject.IsInstanceValid(existing))
                {
                    _materials.Add(materialKey, existing);

                    return existing;
                }
            }

        bool alphaBlend = prepared.EyeHighlight || ((surface.Flags >> BlendModeShift) & BlendModeMask) == AlphaBlendMode;
        bool alphaTest = (surface.Flags & AlphaTestFlag) != 0;

        Texture2D? texture = image is null ? prepared.Cached : Upload(prepared, image);
        float cutoff = surface.AlphaCutoff / (float)byte.MaxValue;
        Material material;

        if (materialKey.Prop && !alphaBlend && surface.Stencil.Operation(false) != XxStencilOperation.Read)
            material = CampusRoomGeometry.OpaqueMaterial(texture, prepared.AlbedoColor, surface.TwoSided, alphaTest ? cutoff : 0);
        else
            material = new StandardMaterial3D
            {
                AlbedoTexture = texture,
                AlbedoColor = prepared.AlbedoColor,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = surface.TwoSided ? BaseMaterial3D.CullModeEnum.Disabled : BaseMaterial3D.CullModeEnum.Front,
                TextureFilter = materialName == "L00_M_line" ? BaseMaterial3D.TextureFilterEnum.Linear : BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
                BlendMode = prepared.EyeHighlight ? BaseMaterial3D.BlendModeEnum.Add : BaseMaterial3D.BlendModeEnum.Mix,
                DepthDrawMode = alphaBlend ? BaseMaterial3D.DepthDrawModeEnum.Disabled : BaseMaterial3D.DepthDrawModeEnum.OpaqueOnly,
                Transparency = alphaBlend ? BaseMaterial3D.TransparencyEnum.Alpha : alphaTest ? BaseMaterial3D.TransparencyEnum.AlphaScissor : BaseMaterial3D.TransparencyEnum.Disabled,
                AlphaScissorThreshold = cutoff
            };

        material.ResourceName = materialName;
        CharacterMaterialPasses.Apply(material, surface.Stencil);
        _materials.Add(materialKey, material);

        if (shared is { } sharedKey)
        {
            // BaseMaterial3D initializes its shader on first use, before locking its RID.
            if (material is BaseMaterial3D)
                _ = material.GetRid();

            lock (SharedMaterials)
            {
                if (SharedMaterials.Count >= SharedMaterialLimit)
                    SharedMaterials.Clear();

                SharedMaterials[sharedKey] = new WeakReference<Material>(material);
            }
        }

        return material;
    }

    private static ImageTexture Upload(PreparedMaterial prepared, Image image)
    {
        if (prepared.Shared?.Find() is { } cached)
            return cached;

        var texture = ImageTexture.CreateFromImage(image);
        texture.ResourceName = prepared.TextureName;

        return prepared.Shared?.Store(texture) ?? texture;
    }

    private int SkinColumn(string model, string material)
    {
        OriginalCampusAvatarTables.SkinPart[] table = colors.Parts.Skins;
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

    private OriginalCampusAvatarTables.WardrobeCompositePart? FindWardrobeComposite(string material)
    {
        foreach (OriginalCampusAvatarTables.WardrobeCompositePart part in colors.Parts.WardrobeComposites)
        {
            if (part.Material == material && part.Texture != "0" && (part.Mode == OriginalCampusAvatarTables.WardrobeCompositeMode.Hosiery || outfit.Socks == OriginalLegSelection.IntegratedSockSelection))
                return part;
        }

        return null;
    }

    private TextureSource ReadTexture(string archive, string name)
    {
        if (colors.Overrides is { } overrides)
        {
            AssetFile? replacement = overrides.FindTexture(name) ?? overrides.ReadArchive(archive, name);

            return new TextureSource(replacement?.Name ?? name, replacement?.Bytes);
        }

        return new TextureSource(name, Assets.Instance.ReadGlobalTexture(name) ?? Assets.Instance.ReadMember(archive, name));
    }

    private Image? CreateHosierySkin(Vector2I size)
    {
        if (_hosierySkin is not null)
        {
            var result = (Image)_hosierySkin.Duplicate();

            if (result.GetSize() != size)
                result.Resize(size.X, size.Y);

            return result;
        }

        TextureSource source = ReadTexture(LowTextureArchive, colors.Parts.Skins[0].Texture);

        if (source.Bytes is null || TextureFormat.DecodeImage(source.Name, source.Bytes, true) is not { } skin)
            return null;

        // TechLowpolyPanst samples a 16×16 render of the body skin and tan, independently of the arm pass.
        skin.ClearMipmaps();

        if (skin.GetWidth() != HosierySkinSize || skin.GetHeight() != HosierySkinSize)
            skin.Resize(HosierySkinSize, HosierySkinSize);

        CharacterModel.ComposeLowSkin(skin, colors.Skin, colors.Tan, colors.TanOpacity);
        _hosierySkin = (Image)skin.Duplicate();

        if (skin.GetSize() != size)
            skin.Resize(size.X, size.Y);

        return skin;
    }

    private bool ComposeWardrobe(Image image, OriginalCampusAvatarTables.WardrobeCompositeMode mode)
    {
        Vector2I size = image.GetSize();
        bool usesSkin = mode == OriginalCampusAvatarTables.WardrobeCompositeMode.Hosiery;
        using Image? skin = usesSkin ? CreateHosierySkin(size) : null;

        if (usesSkin && skin is null)
            return false;

        Color hosiery = WardrobeColor(GarmentPart.Socks);
        Color hosieryShade = Colors.White - CharacterModel.LowPaletteShadow(hosiery);
        Color underwear = WardrobeColor(GarmentPart.Underwear);
        Color underwearShade = usesSkin ? default : Colors.White - CharacterModel.LowPaletteShadow(underwear);
        image.ClearMipmaps();
        image.Convert(Image.Format.Rgba8);
        using var mapped = new NativeRendering.ImagePixels(image, skin);
        Span<byte> pixels = mapped.Pixels;
        ReadOnlySpan<byte> skinPixels = mapped.Mask;

        for (var pixel = 0; pixel < pixels.Length; pixel += RgbaBytes)
        {
            float shade = 1 - pixels[pixel + RgbChannels] / (float)byte.MaxValue;

            for (var channel = 0; channel < RgbChannels; channel++)
            {
                int index = pixel + channel;
                float detail = pixels[index] / (float)byte.MaxValue;
                float stockingColor = Mathf.Clamp(detail + hosiery[channel] - hosieryShade[channel] * shade, 0, 1);
                float background = !usesSkin ? Mathf.Clamp(detail + underwear[channel] - underwearShade[channel] * shade, 0, 1) : skinPixels[index] / (float)byte.MaxValue;
                pixels[index] = (byte)Mathf.RoundToInt(Mathf.Lerp(background, stockingColor, hosiery.A) * byte.MaxValue);
            }

            pixels[pixel + RgbChannels] = byte.MaxValue;
        }

        return true;
    }

    private Color WardrobeColor(GarmentPart part) => CharacterModel.ReadWardrobeColor(outfit.Palette[(int)part]);

    private Palette? SelectPalette(string part)
    {
        var clothFill = new Vector3(18, 23, 25);
        var skinFill = new Vector3(0, 12, 12);
        var primaryClothFill = new Vector3(18, 17, 20);
        var sockFill = new Vector3(13, 16, 19);

        return part switch
        {
            "body_00" => new Palette(colors.Skin, skinFill, true),
            "body_01" => new Palette(colors.Skin, skinFill),
            "kami_00" => new Palette(colors.Hair, Vector3.Zero),
            "mayu_00" => new Palette(colors.Brow, Vector3.Zero),
            "megane_00" => new Palette(colors.Glasses, Vector3.Zero),
            "meL" => new Palette(colors.LeftEye, Vector3.Zero),
            "meR" => new Palette(colors.RightEye, Vector3.Zero),
            "huku_00" => new Palette(WardrobeColor(GarmentPart.Primary), primaryClothFill),
            "huku_01" => new Palette(WardrobeColor(GarmentPart.Secondary), clothFill),
            "huku_02" => new Palette(WardrobeColor(GarmentPart.Tertiary), clothFill),
            "huku_03" => new Palette(WardrobeColor(GarmentPart.Quaternary), clothFill),
            "Lo_00" => new Palette(WardrobeColor(GarmentPart.Skirt), clothFill),
            "Lo_01" => new Palette(WardrobeColor(GarmentPart.SecondarySkirt), clothFill),
            "sitagi_00" or "sitagi_01" or "sitagi_02" => new Palette(WardrobeColor(GarmentPart.Underwear), clothFill),
            "ko_00" or "kh_00" or "kr_00" or "kc_00" or "kp_00" or "kp_01" or "kutusita_00" => new Palette(WardrobeColor(GarmentPart.Socks), sockFill),
            "kutuU_00" or "kutuK_00" or "kutuS_00" or "kutuP_00" => new Palette(WardrobeColor(_shoePart), clothFill),
            _ => null
        };
    }

    private static void Modulate(Image image, Palette palette)
    {
        image.ClearMipmaps();
        image.Convert(Image.Format.Rgba8);
        using var mapped = new NativeRendering.ImagePixels(image);
        Span<byte> pixels = mapped.Pixels;

        const int channelRange = byte.MaxValue + 1;
        Span<byte> lookup = stackalloc byte[RgbChannels * channelRange];

        for (var channel = 0; channel < RgbChannels; channel++)
        {
            float tint = palette.Tint[channel];
            float fill = palette.Fill[channel];

            for (var intensity = 0; intensity < channelRange; intensity++)
                lookup[channel * channelRange + intensity] = (byte)Mathf.Clamp(Mathf.RoundToInt(intensity * tint + fill), 0, byte.MaxValue);
        }

        for (var offset = 0; offset < pixels.Length; offset += RgbaBytes)
        {
            pixels[offset] = lookup[pixels[offset]];
            pixels[offset + 1] = lookup[channelRange + pixels[offset + 1]];
            pixels[offset + 2] = lookup[2 * channelRange + pixels[offset + 2]];
        }
    }

    private static Color TintWithFill(Palette palette)
    {
        float redWithFill = palette.Tint.R + palette.Fill.X / 255;
        float clampedRed = Mathf.Min(redWithFill, 1);
        float greenWithFill = palette.Tint.G + palette.Fill.Y / 255;
        float clampedGreen = Mathf.Min(greenWithFill, 1);
        float blueWithFill = palette.Tint.B + palette.Fill.Z / 255;
        float clampedBlue = Mathf.Min(blueWithFill, 1);

        return new Color(clampedRed, clampedGreen, clampedBlue);
    }

    private readonly record struct Palette(Color Tint, Vector3 Fill, bool Flat = false);

    private readonly record struct MaterialKey(string Model, string Material, bool TwoSided, byte SurfaceFlags, byte Cutoff, XxMeshStencil Stencil, bool Prop)
    {
        internal MaterialKey(string model, string material, XxFrame frame, XxSurface surface) : this(model, material, surface.TwoSided, surface.Flags, surface.AlphaCutoff, surface.Stencil, CampusAvatar.IsProp(frame.Name))
        {
        }
    }

    private readonly record struct TextureSource(string Name, byte[]? Bytes);
    private readonly record struct SharedMaterialKey(MaterialKey Material, CharacterModel.EmbeddedTexture Texture);

    private sealed record PreparedMaterial(string TextureName, Image? TextureImage, Color AlbedoColor, bool EyeHighlight, CharacterModel.EmbeddedTexture? Shared, ImageTexture? Cached);

    internal sealed class CardPalette
    {
        internal readonly string IrisTexture, HighlightTexture;
        internal readonly CardModelOverrides? Overrides;
        internal readonly OriginalCampusAvatarTables.PartsTable Parts;
        internal readonly Color Skin, Tan, Hair, Brow, LeftEye, RightEye, Glasses;
        internal readonly float TanOpacity;

        internal CardPalette(ReadOnlySpan<byte> card, int gender, CardModelOverrides? overrides, OriginalCampusAvatarTables.PartsTable parts)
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
            Tan = CharacterModel.ReadAppearanceColor(overrides?.CustomTanColor ?? CardModelOverrides.DefaultTanColor);
            TanOpacity = card[OriginalCardFields.TanOpacity] / 100f;
            Parts = parts;
        }

        internal CharacterEyeTextures? ExternalTextures { get; private set; }

        internal void ReadExternalTextures(ReadOnlySpan<byte> card)
        {
            ExternalTextures = CharacterEyeTextures.Resolve(RosterCard.ReadEyeTexturePaths(card), Overrides);
        }

        internal string? ArmSkinTexture(XxModel body)
        {
            OriginalCampusAvatarTables.SkinPart arm = Parts.Skins[ArmSkinColumn];

            if (arm.Texture == "0")
                return null;

            return body.Materials.Any(HasTexturedArmMaterial) ? arm.Texture : null;

            bool HasTexturedArmMaterial(XxMaterial material) => material.Name == arm.Material && material.Texture.Length > 0;
        }
    }
}