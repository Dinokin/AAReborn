using System.Buffers.Binary;
using System.Text;
using Godot;

internal sealed class CampusAvatarMaterials
{
    private const int SkinColorOffset = 0x438;
    private const int HairColorOffset = 0x686;
    private const int BrowColorOffset = 0x660;
    private const int LeftEyeColorOffset = 0x664;
    private const int RightEyeColorOffset = 0x668;
    private const int GlassesColorOffset = 0x676;
    private const int IrisTextureOffset = 0x452;
    private const int HighlightTextureOffset = 0x453;
    private const int OutfitColorCount = 10;
    private const int OutfitColorsOffset = 8;
    private const int IndoorShoeChannel = 8;
    private const int OutdoorShoeChannel = 9;
    private const int MaterialSeparatorLength = 3;
    private const int BlendModeShift = 2;
    private const int BlendModeMask = 7;
    private const int AlphaBlendMode = 3;
    private const int BitmapMinimumHeaderLength = 54;
    private const float DefaultAlphaCutoff = 0.5f;
    private const int TanOpacityOffset = 0x446;
    private const int LowSkinColumns = 3;
    private const string LowTextureArchive = "jg2p03_00_00";
    private readonly record struct Palette(Color Tint, Vector3 Fill, bool Flat = false);

    private readonly Color _skin;
    private readonly Color _hair;
    private readonly Color _brow;
    private readonly Color _leftEye;
    private readonly Color _rightEye;
    private readonly Color _glasses;
    private readonly Color[] _outfit = new Color[OutfitColorCount];
    private readonly string _irisTexture;
    private readonly string _highlightTexture;
    private readonly int _shoeChannel;
    private readonly CardModelOverrides? _overrides;
    private readonly CharacterExternalTextures _externalTextures;
    private readonly bool _male;
    private readonly float _tanOpacity;
    private string[][]? _skinTable;
    private string _faceModel = "";
    private readonly Dictionary<(string Model, string Material, bool TwoSided, byte SurfaceFlags, byte Cutoff), Material> _materials = [];

    internal CampusAvatarMaterials(
        ReadOnlySpan<byte> card,
        ReadOnlySpan<byte> outfit,
        bool male,
        bool outdoorShoes,
        CardModelOverrides? overrides)
    {
        _skin = ReadColor(card, SkinColorOffset);
        _hair = ReadColor(card, HairColorOffset);
        _brow = ReadColor(card, BrowColorOffset);
        _leftEye = ReadColor(card, LeftEyeColorOffset);
        _rightEye = ReadColor(card, RightEyeColorOffset);
        _glasses = ReadColor(card, GlassesColorOffset);
        FormattableString irisName = $"{(male ? 's' : 'a')}00_12_00_00_{card[IrisTextureOffset]:D2}.bmp";
        _irisTexture = FormattableString.Invariant(irisName);
        FormattableString highlightName = $"{(male ? 's' : 'a')}00_13_00_00_{card[HighlightTextureOffset]:D2}.bmp";
        _highlightTexture = FormattableString.Invariant(highlightName);
        _shoeChannel = outdoorShoes ? OutdoorShoeChannel : IndoorShoeChannel;
        _overrides = overrides;
        _externalTextures = CharacterExternalTextures.Read(card, overrides);
        _male = male;
        _tanOpacity = card[TanOpacityOffset] / 100f;
        for (int outfitColorIndex = 0; outfitColorIndex < _outfit.Length; outfitColorIndex++)
        {
            int colorOffset = OutfitColorsOffset + sizeof(uint) * outfitColorIndex;
            _outfit[outfitColorIndex] = ReadColor(outfit, colorOffset);
        }
    }

    internal Material Get(XxModel sourceModel, XxMaterial native, XxSurface surface)
    {
        var materialCacheKey = (sourceModel.Name, native.Name, surface.TwoSided, surface.Flags, surface.AlphaCutoff);
        if (_materials.TryGetValue(materialCacheKey, out var cached))
        {
            return cached;
        }

        int separator = native.Name.IndexOf("_M_", StringComparison.Ordinal);
        string part = separator >= 0 ? native.Name[(separator + MaterialSeparatorLength)..] : native.Name;
        var palette = SelectPalette(part);
        int skinColumn = SkinColumn(sourceModel.Name, native.Name);
        if (skinColumn >= 0)
            palette = null;

        string textureName = native.Texture;
        var meshOverride = _overrides?.FindTexture(textureName);
        byte[]? raw = meshOverride?.Bytes ?? sourceModel.Textures.GetValueOrDefault(textureName);
        textureName = meshOverride?.Name ?? textureName;
        string? selectedTexture = part switch
        {
            _ when skinColumn >= 0 => _skinTable![1][skinColumn + 1],
            "meL" or "meR" => _irisTexture,
            "mehi" or "mehi_00" => _highlightTexture,
            _ => null,
        };
        AssetFile? external = part switch
        {
            "meL" => _externalTextures.LeftEye,
            "meR" => _externalTextures.RightEye,
            "mehi" or "mehi_00" => _externalTextures.Highlight,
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
            var replacement = _overrides?.FindTexture(selectedTexture) ?? _overrides?.ReadArchive(archive, selectedTexture);
            byte[]? selected = replacement?.Bytes ?? (_overrides is null ? Assets.Instance.ReadGlobalTexture(selectedTexture) ?? Assets.Instance.ReadMember(archive, selectedTexture) : null);
            if (selected is not null || skinColumn >= 0)
            {
                textureName = replacement?.Name ?? selectedTexture;
                raw = selected;
            }
        }

        using var image = raw is null || palette?.Flat == true ? null : Decode(textureName, raw);
        if (image is not null && skinColumn >= 0)
        {
            float tanStrength = skinColumn == 1 ? 0 : _tanOpacity;
            CharacterModel.ComposeLowSkin(image, _skin, tanStrength);
        }
        else if (image is not null && palette is { } colors)
        {
            Modulate(image, colors);
            if (part is "meL" or "meR")
            {
                // Native iris alpha carries palette coverage, not surface transparency.
                image.Convert(Image.Format.Rgb8);
            }
        }

        image?.FixAlphaEdges();
        image?.GenerateMipmaps();
        bool eyeHighlight = part.StartsWith("mehi", StringComparison.Ordinal);
        bool alphaBlend = eyeHighlight || ((surface.Flags >> BlendModeShift) & BlendModeMask) == AlphaBlendMode;
        bool cutout = image?.DetectAlpha() is Image.AlphaMode.Blend or Image.AlphaMode.Bit;
        var material = new StandardMaterial3D
        {
            ResourceName = native.Name,
            AlbedoTexture = image is null ? null : ImageTexture.CreateFromImage(image),
            AlbedoColor = image is not null ? Colors.White : palette is { } flat ? TintWithFill(flat) : native.Color,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            CullMode = surface.TwoSided ? BaseMaterial3D.CullModeEnum.Disabled : BaseMaterial3D.CullModeEnum.Front,
            TextureFilter = native.Name == "L00_M_line" ? BaseMaterial3D.TextureFilterEnum.Linear
                : BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
            BlendMode = eyeHighlight ? BaseMaterial3D.BlendModeEnum.Add : BaseMaterial3D.BlendModeEnum.Mix,
            DepthDrawMode = alphaBlend ? BaseMaterial3D.DepthDrawModeEnum.Disabled : BaseMaterial3D.DepthDrawModeEnum.OpaqueOnly,
            Transparency = alphaBlend ? BaseMaterial3D.TransparencyEnum.Alpha :
                cutout ? BaseMaterial3D.TransparencyEnum.AlphaScissor : BaseMaterial3D.TransparencyEnum.Disabled,
            AlphaScissorThreshold = surface.AlphaCutoff > 0 ? surface.AlphaCutoff / 255f : DefaultAlphaCutoff,
        };
        if (material.AlbedoTexture is { } texture)
        {
            texture.ResourceName = textureName;
        }

        _materials.Add(materialCacheKey, material);

        return material;
    }

    private int SkinColumn(string model, string material)
    {
        if (_skinTable is null)
        {
            string name = _male ? "jg2pl_00_00_00_03.lst" : "jg2pl_00_01_00_03.lst";
            byte[]? skinTableBytes = _overrides is null ? Assets.Instance.ReadMember("jg2p00_00_00", name) : _overrides.ReadArchive("jg2p00_00_00", name)?.Bytes;
            if (skinTableBytes is null)
                throw new FileNotFoundException("The campus skin table is missing.", name);

            var lines = Encoding.ASCII.GetString(skinTableBytes).Split('\n');
            if (lines.Length < 2)
                throw new InvalidDataException("The campus skin table is incomplete.");

            _skinTable = new string[2][];
            for (int tableRowIndex = 0; tableRowIndex < _skinTable.Length; tableRowIndex++)
            {
                _skinTable[tableRowIndex] = lines[tableRowIndex].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (_skinTable[tableRowIndex].Length <= LowSkinColumns)
                    throw new InvalidDataException("The campus skin table has an incomplete skin row.");
            }
        }
        bool face = model == _faceModel;
        int firstSkinColumn = face ? LowSkinColumns - 1 : 0;
        int skinColumnEnd = face ? LowSkinColumns : LowSkinColumns - 1;
        for (int skinColumnIndex = firstSkinColumn; skinColumnIndex < skinColumnEnd; skinColumnIndex++)
        {
            if (_skinTable[0][skinColumnIndex + 1].Equals(material, StringComparison.Ordinal))
                return skinColumnIndex;
        }

        return -1;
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
            "body_00" => new(_skin, skinFill, Flat: true),
            "body_01" => new(_skin, skinFill),
            "kami_00" => new(_hair, Vector3.Zero),
            "mayu_00" => new(_brow, Vector3.Zero),
            "megane_00" => new(_glasses, Vector3.Zero),
            "meL" => new(_leftEye, Vector3.Zero),
            "meR" => new(_rightEye, Vector3.Zero),
            "huku_00" => new(_outfit[0], primaryClothFill),
            "huku_01" => new(_outfit[1], clothFill),
            "huku_02" => new(_outfit[2], clothFill),
            "huku_03" => new(_outfit[3], clothFill),
            "Lo_00" => new(_outfit[4], clothFill),
            "Lo_01" => new(_outfit[5], clothFill),
            "sitagi_00" or "sitagi_01" or "sitagi_02" => new(_outfit[6], clothFill),
            "ko_00" or "kh_00" or "kr_00" or "kc_00" or "kp_00" or "kp_01" or "kutusita_00"
                => new(_outfit[7], sockFill),
            "kutuU_00" or "kutuK_00" or "kutuS_00" or "kutuP_00" => new(_outfit[_shoeChannel], clothFill),
            _ => null,
        };
    }

    private static Image? Decode(string name, byte[] textureBytes)
    {
        var image = new Image();
        string extension = CharacterTextureFormat.Extension(name, textureBytes);
        if (extension == ".bmp" && textureBytes.Length >= BitmapMinimumHeaderLength &&
            textureBytes[0] == 0 && textureBytes[1] == 0)
        {
            textureBytes = (byte[])textureBytes.Clone();
            textureBytes[0] = (byte)'B';
            textureBytes[1] = (byte)'M';
        }
        var status = extension switch
        {
            ".bmp" => CharacterBitmap.Load(image, textureBytes),
            ".tga" => image.LoadTgaFromBuffer(textureBytes),
            ".dds" => image.LoadDdsFromBuffer(textureBytes),
            ".png" => image.LoadPngFromBuffer(textureBytes),
            _ => Error.FileUnrecognized,
        };
        if (status == Error.Ok)
        {
            return image;
        }

        image.Dispose();

        return null;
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

        global::Godot.Image modulatedImage = image;
        int imageWidth = image.GetWidth();
        int imageHeight = image.GetHeight();
        modulatedImage.SetData(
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

    private static Color ReadColor(ReadOnlySpan<byte> colorBytes, int colorByteOffset)
    {
        var colorFieldBytes = colorBytes[colorByteOffset..];
        uint argb = BinaryPrimitives.ReadUInt32LittleEndian(colorFieldBytes);

        uint opaqueRgba = (argb << 8) | 0xffu;

        return new Color(opaqueRgba);
    }
}
