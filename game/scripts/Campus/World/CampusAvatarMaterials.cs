using System.Buffers.Binary;
using Godot;

internal sealed class CampusAvatarMaterials
{
    private readonly record struct Palette(Color Tint, Vector3 Fill, bool Flat = false);

    private readonly Color _skin;
    private readonly Color _hair;
    private readonly Color _brow;
    private readonly Color _leftEye;
    private readonly Color _rightEye;
    private readonly Color _glasses;
    private readonly Color[] _outfit = new Color[10];
    private readonly string _irisTexture;
    private readonly int _shoeChannel;
    private readonly CardModelOverrides? _overrides;
    private readonly Dictionary<(string Model, string Material, bool TwoSided, byte Flags, byte Cutoff), Material> _materials = [];

    internal CampusAvatarMaterials(
        ReadOnlySpan<byte> card,
        ReadOnlySpan<byte> outfit,
        bool male,
        bool outdoorShoes,
        CardModelOverrides? overrides)
    {
        _skin = ReadColor(card, 0x438);
        _hair = ReadColor(card, 0x686);
        _brow = ReadColor(card, 0x660);
        _leftEye = ReadColor(card, 0x664);
        _rightEye = ReadColor(card, 0x668);
        _glasses = ReadColor(card, 0x676);
        _irisTexture = FormattableString.Invariant($"{(male ? 's' : 'a')}00_12_00_00_{card[0x452]:D2}.bmp");
        _shoeChannel = outdoorShoes ? 9 : 8;
        _overrides = overrides;
        for (int index = 0; index < _outfit.Length; index++)
        {
            _outfit[index] = ReadColor(outfit, 8 + 4 * index);
        }
    }

    internal Material Get(XxModel source, XxMaterial native, XxSurface surface)
    {
        var key = (source.Name, native.Name, surface.TwoSided, surface.Flags, surface.AlphaCutoff);
        if (_materials.TryGetValue(key, out var cached))
        {
            return cached;
        }

        int separator = native.Name.IndexOf("_M_", StringComparison.Ordinal);
        string part = separator >= 0 ? native.Name[(separator + 3)..] : native.Name;
        var palette = SelectPalette(part);
        string textureName = native.Texture;
        byte[]? raw = _overrides?.FindTexture(textureName) ?? source.Textures.GetValueOrDefault(textureName);
        if (part is "meL" or "meR" && _overrides?.FindTexture(textureName) is null &&
            Assets.Instance.ReadMember("jg2e03_00_00", _irisTexture) is { } iris)
        {
            textureName = _irisTexture;
            raw = iris;
        }

        using var image = raw is null || palette?.Flat == true ? null : Decode(textureName, raw);
        if (image is not null && palette is { } colors)
        {
            Modulate(image, colors);
        }

        image?.FixAlphaEdges();
        image?.GenerateMipmaps();
        bool eyeHighlight = part.StartsWith("mehi", StringComparison.Ordinal);
        bool alphaBlend = eyeHighlight || ((surface.Flags >> 2) & 7) == 3;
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
            AlphaScissorThreshold = surface.AlphaCutoff > 0 ? surface.AlphaCutoff / 255f : 0.5f,
        };
        if (material.AlbedoTexture is { } texture)
        {
            texture.ResourceName = textureName;
        }

        _materials.Add(key, material);

        return material;
    }

    private Palette? SelectPalette(string part)
    {
        var clothFill = new Vector3(18, 23, 25);
        var skinFill = new Vector3(0, 12, 12);

        return part switch
        {
            "body_00" => new(_skin, skinFill, Flat: true),
            "body_01" => new(_skin, skinFill),
            "kami_00" => new(_hair, Vector3.Zero),
            "mayu_00" => new(_brow, Vector3.Zero),
            "megane_00" => new(_glasses, Vector3.Zero),
            "meL" => new(_leftEye, Vector3.Zero),
            "meR" => new(_rightEye, Vector3.Zero),
            "huku_00" => new(_outfit[0], new Vector3(18, 17, 20)),
            "huku_01" => new(_outfit[1], clothFill),
            "huku_02" => new(_outfit[2], clothFill),
            "huku_03" => new(_outfit[3], clothFill),
            "Lo_00" => new(_outfit[4], clothFill),
            "Lo_01" => new(_outfit[5], clothFill),
            "sitagi_00" or "sitagi_01" or "sitagi_02" => new(_outfit[6], clothFill),
            "ko_00" or "kh_00" or "kr_00" or "kc_00" or "kp_00" or "kp_01" or "kutusita_00"
                => new(_outfit[7], new Vector3(13, 16, 19)),
            "kutuU_00" or "kutuK_00" or "kutuS_00" or "kutuP_00" => new(_outfit[_shoeChannel], clothFill),
            _ => null,
        };
    }

    private static Image? Decode(string name, byte[] bytes)
    {
        var image = new Image();
        if (name.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase) && bytes.Length >= 54 &&
            bytes[0] == 0 && bytes[1] == 0)
        {
            bytes = (byte[])bytes.Clone();
            bytes[0] = (byte)'B';
            bytes[1] = (byte)'M';
        }
        var status = Path.GetExtension(name).ToLowerInvariant() switch
        {
            ".bmp" => CharacterBitmap.Load(image, bytes),
            ".tga" => image.LoadTgaFromBuffer(bytes),
            ".dds" => image.LoadDdsFromBuffer(bytes),
            ".png" => image.LoadPngFromBuffer(bytes),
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
        for (int offset = 0; offset < pixels.Length; offset += 4)
        {
            for (int channel = 0; channel < 3; channel++)
            {
                pixels[offset + channel] = (byte)Mathf.Clamp(Mathf.RoundToInt(
                    pixels[offset + channel] * palette.Tint[channel] + palette.Fill[channel]), 0, 255);
            }
        }

        image.SetData(
            image.GetWidth(),
            image.GetHeight(),
            false,
            Image.Format.Rgba8,
            pixels);
    }

    private static Color TintWithFill(Palette palette)
    {
        return new(
        Mathf.Min(palette.Tint.R + palette.Fill.X / 255, 1),
        Mathf.Min(palette.Tint.G + palette.Fill.Y / 255, 1),
        Mathf.Min(palette.Tint.B + palette.Fill.Z / 255, 1));
    }

    private static Color ReadColor(ReadOnlySpan<byte> bytes, int offset)
    {
        uint argb = BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..]);

        return new Color((argb << 8) | 0xffu);
    }
}
