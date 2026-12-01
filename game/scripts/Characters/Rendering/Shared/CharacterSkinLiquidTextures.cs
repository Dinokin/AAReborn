using AAReborn.Formats.Original.Textures;
using AAReborn.Content.Original;
using System.Globalization;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed partial class CharacterSkinLiquidTextures : Node
{
    private const string TextureArchive = "jg2e03_00_00";
    private const int RgbaBytes = 4;
    private enum TextureFamily
    {
        UpperFront = 0,
        UpperBack = 1,
        LowerFront = 2,
        LowerBack = 3,
        Face = 4,
        Arms = 5,
        Detail = 6,
    }
    private sealed record Binding(string Part, ImageTexture SourceTexture, Image Base, ImageTexture Target, Color Skin, Color Shadow, float Opacity);
    private readonly List<Binding> _bindings = [];
    private readonly Dictionary<string, Image> _layers = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Name, int Width, int Height), byte[]> _scaledLayers = [];
    private OriginalSkinTextures _table = null!;
    private CardModelOverrides? _overrides;
    private CharacterSkinLiquidState _state = null!;

    internal void Configure(CharacterSkinLiquidState skinLiquidState, OriginalSkinTextures table, CardModelOverrides? overrides)
    {
        _state = skinLiquidState;
        _table = table;
        _overrides = overrides;
    }

    public override void _EnterTree()
    {
        _state.Changed += Refresh;
    }

    public override void _ExitTree()
    {
        _state.Changed -= Refresh;
    }

    internal ImageTexture Texture(
        string part,
        ImageTexture sourceTexture,
        Color skin,
        Color shadow,
        float opacity = 1)
    {
        switch (part)
        {
            case "body_00":
            case "ude_00":
            case "kao":
            case "tikubi_00":
                break;
            default:
                return sourceTexture;
        }
        var existing = _bindings.Find(
            binding => binding.Part == part && binding.SourceTexture == sourceTexture && binding.Skin == skin && binding.Shadow == shadow && binding.Opacity == opacity);
        if (existing is not null)
        {
            return existing.Target;
        }

        var image = sourceTexture.GetImage();
        image.ClearMipmaps();
        image.Convert(Image.Format.Rgba8);
        using var composed = Compose(
            image,
            part,
            skin,
            shadow,
            opacity);
        var composedTexture = ImageTexture.CreateFromImage(composed);
        composedTexture.ResourceName = sourceTexture.ResourceName;
        var binding = new Binding(
            part,
            sourceTexture,
            image,
            composedTexture,
            skin,
            shadow,
            opacity);
        _bindings.Add(binding);

        return composedTexture;
    }

    private void Refresh(CharacterLiquidRegion? region)
    {
        foreach (var binding in _bindings)
        {
            if (region.HasValue && binding.Part switch
            {
                "body_00" => region == CharacterLiquidRegion.Head,
                "kao" => region != CharacterLiquidRegion.Head,
                "ude_00" or "tikubi_00" => region != CharacterLiquidRegion.UpperFront,
                _ => throw new InvalidOperationException("Unknown original skin liquid material.")
            })
                continue;

            using var image = Compose(
                binding.Base,
                binding.Part,
                binding.Skin,
                binding.Shadow,
                binding.Opacity);
            binding.Target.Update(image);
        }
    }

    private Image Compose(
        Image original,
        string part,
        Color skin,
        Color shadow,
        float opacity)
    {
        var pixels = original.GetData();
        int width = original.GetWidth();
        int height = original.GetHeight();
        switch (part)
        {
            case "body_00":
                int bodyAtlasSize = _table.AtlasSize("body_00");
                for (int family = 0; family < (int)CharacterLiquidRegion.Head; family++)
                {
                    var region = (CharacterLiquidRegion)family;
                    Blend(
                        pixels,
                        width,
                        height,
                        (TextureFamily)family,
                        _state[region],
                        bodyAtlasSize,
                        skin,
                        shadow,
                        false);
                }
                break;
            case "ude_00":
                Blend(
                    pixels,
                    width,
                    height,
                    TextureFamily.Arms,
                    _state[CharacterLiquidRegion.UpperFront],
                    _table.AtlasSize("ude_00"),
                    skin,
                    shadow,
                    false);
                break;
            case "kao":
                Blend(
                    pixels,
                    width,
                    height,
                    TextureFamily.Face,
                    _state[CharacterLiquidRegion.Head],
                    _table.AtlasSize("kao"),
                    skin,
                    shadow,
                    false);
                break;
            case "tikubi_00":
                for (int alphaByteOffset = 3; alphaByteOffset < pixels.Length; alphaByteOffset += RgbaBytes)
                {
                    pixels[alphaByteOffset] = Byte(pixels[alphaByteOffset] / (float)byte.MaxValue * opacity);
                }
                Blend(
                    pixels,
                    width,
                    height,
                    TextureFamily.Detail,
                    _state[CharacterLiquidRegion.UpperFront],
                    _table.AtlasSize("tikubi_00"),
                    skin,
                    shadow,
                    true);
                break;
            default:
                throw new InvalidOperationException("Unknown original skin liquid material.");
        }
        var composedImage = Image.CreateFromData(
            width,
            height,
            false,
            Image.Format.Rgba8,
            pixels);
        composedImage.GenerateMipmaps();

        return composedImage;
    }

    private void Blend(
        byte[] pixels,
        int width,
        int height,
        TextureFamily familyIndex,
        byte tier,
        int atlasSize,
        Color skin,
        Color shadow,
        bool detail)
    {
        if (tier == 0)
        {
            return;
        }

        var family = _table.Liquid((int)familyIndex);
        if (family.Name == "0" || atlasSize == 0)
            return;

        string name = family.Name.Replace("%02d", tier.ToString("D2", CultureInfo.InvariantCulture), StringComparison.Ordinal);
        if (!_layers.TryGetValue(name, out var overlayImage))
        {
            AssetFile? file;
            if (_overrides is null)
            {
                byte[]? overlayBytes = Assets.Instance.ReadMember(TextureArchive, name);
                file = overlayBytes is null ? null : new AssetFile(name, overlayBytes);
            }
            else
            {
                file = _overrides.ReadArchive(TextureArchive, name);
            }
            overlayImage = file is null ? null : CharacterTextureFormat.DecodeImage(file);
            if (overlayImage is null)
                throw new InvalidDataException("An original skin liquid texture could not be decoded.");
            overlayImage.Convert(Image.Format.Rgba8);
            _layers.Add(name, overlayImage);
        }

        int targetWidth = family.Width * width / atlasSize;
        int targetHeight = family.Height * height / atlasSize;
        int offsetX = family.AtlasOffsetX * width / atlasSize;
        int offsetY = family.AtlasOffsetY * height / atlasSize;
        var geometry = (name, targetWidth, targetHeight);
        if (!_scaledLayers.TryGetValue(geometry, out var overlay))
        {
            if (targetWidth == overlayImage.GetWidth() && targetHeight == overlayImage.GetHeight())
            {
                overlay = overlayImage.GetData();
            }
            else
            {
                using var layer = (Image)overlayImage.Duplicate();
                layer.Resize(targetWidth, targetHeight, Image.Interpolation.Bilinear);
                overlay = layer.GetData();
            }
            _scaledLayers.Add(geometry, overlay);
        }
        for (int overlayY = 0; overlayY < targetHeight; overlayY++)
        {
            for (int overlayX = 0; overlayX < targetWidth; overlayX++)
            {
                int from = (overlayY * targetWidth + overlayX) * RgbaBytes;
                int to = ((overlayY + offsetY) * width + overlayX + offsetX) * RgbaBytes;
                float alpha = overlay[from + 3] / (float)byte.MaxValue;
                float red = overlay[from] / (float)byte.MaxValue;
                for (int channel = 0; channel < 3; channel++)
                {
                    float liquid = detail ? overlay[from + channel] / (float)byte.MaxValue
                        : Mathf.Lerp(shadow[channel], skin[channel] + alpha * (1 - skin[channel]), red);
                    float original = pixels[to + channel] / (float)byte.MaxValue;
                    pixels[to + channel] = Byte(Mathf.Lerp(original, liquid, alpha));
                }
                if (detail)
                {
                    float originalAlpha = pixels[to + 3] / (float)byte.MaxValue;
                    pixels[to + 3] = Byte(originalAlpha + alpha);
                }
            }
        }
    }

    private static byte Byte(float normalizedChannel)
    {
        return (byte)Mathf.RoundToInt(Mathf.Clamp(normalizedChannel, 0, 1) * byte.MaxValue);
    }

}
