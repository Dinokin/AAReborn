using System.Globalization;
using System.Text;
using Godot;

internal sealed partial class CharacterSkinLiquidTextures : Node
{
    private const string TextureArchive = "jg2e03_00_00";
    private const int FamilyCount = 7;
    private const int RgbaBytes = 4;
    private const int BodyAtlasSize = 1024;
    private const int ArmAtlasSize = 512;
    private const int DetailAtlasSize = 256;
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
    private sealed record Family(string Name, Vector2I Size, Vector2I Offset);
    private sealed record Binding(string Part, ImageTexture Source, Image Base, ImageTexture Target, Color Skin, Color Shadow, float Opacity);
    private readonly List<Binding> _bindings = [];
    private readonly Dictionary<string, Image> _layers = new(StringComparer.Ordinal);
    private Family[]? _families;
    private CharacterSkinLiquidState _state = null!;

    internal void Configure(CharacterSkinLiquidState state)
    {
        _state = state;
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
        ImageTexture source,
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
                return source;
        }
        var existing = _bindings.Find(
            binding => binding.Part == part && binding.Source == source && binding.Skin == skin && binding.Shadow == shadow && binding.Opacity == opacity);
        if (existing is not null)
        {
            return existing.Target;
        }

        var image = source.GetImage();
        image.ClearMipmaps();
        image.Convert(Image.Format.Rgba8);
        using var composed = Compose(
            image,
            part,
            skin,
            shadow,
            opacity);
        var target = ImageTexture.CreateFromImage(composed);
        target.ResourceName = source.ResourceName;
        var binding = new Binding(
            part,
            source,
            image,
            target,
            skin,
            shadow,
            opacity);
        _bindings.Add(binding);

        return target;
    }

    private void Refresh()
    {
        foreach (var binding in _bindings)
        {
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
                for (int family = 0; family < (int)CharacterLiquidRegion.Head; family++)
                {
                    var region = (CharacterLiquidRegion)family;
                    Blend(
                        pixels,
                        width,
                        height,
                        (TextureFamily)family,
                        _state[region],
                        BodyAtlasSize,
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
                    ArmAtlasSize,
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
                    DetailAtlasSize,
                    skin,
                    shadow,
                    false);
                break;
            case "tikubi_00":
                for (int i = 3; i < pixels.Length; i += RgbaBytes)
                {
                    pixels[i] = Byte(pixels[i] / (float)byte.MaxValue * opacity);
                }
                Blend(
                    pixels,
                    width,
                    height,
                    TextureFamily.Detail,
                    _state[CharacterLiquidRegion.UpperFront],
                    DetailAtlasSize,
                    skin,
                    shadow,
                    true);
                break;
            default:
                throw new InvalidOperationException("Unknown original skin liquid material.");
        }
        var result = Image.CreateFromData(
            width,
            height,
            false,
            Image.Format.Rgba8,
            pixels);
        result.GenerateMipmaps();

        return result;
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

        _families ??= ReadFamilies();
        var family = _families[(int)familyIndex];
        string name = family.Name.Replace("%02d", tier.ToString("D2", CultureInfo.InvariantCulture), StringComparison.Ordinal);
        if (!_layers.TryGetValue(name, out var source))
        {
            var bytes = Assets.Instance.ReadMember(TextureArchive, name) ??
                throw new FileNotFoundException("An original skin liquid texture is missing.", name);
            source = new Image();
            if (source.LoadTgaFromBuffer(bytes) != Error.Ok)
            {
                throw new InvalidDataException("An original skin liquid texture could not be decoded.");
            }
            source.Convert(Image.Format.Rgba8);
            _layers.Add(name, source);
        }

        int targetWidth = family.Size.X * width / atlasSize;
        int targetHeight = family.Size.Y * height / atlasSize;
        int offsetX = family.Offset.X * width / atlasSize;
        int offsetY = family.Offset.Y * height / atlasSize;
        using var layer = (Image)source.Duplicate();
        layer.Resize(targetWidth, targetHeight, Image.Interpolation.Bilinear);
        var overlay = layer.GetData();
        for (int y = 0; y < targetHeight; y++)
        {
            for (int x = 0; x < targetWidth; x++)
            {
                int from = (y * targetWidth + x) * RgbaBytes;
                int to = ((y + offsetY) * width + x + offsetX) * RgbaBytes;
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

    private static byte Byte(float value)
    {
        return (byte)Mathf.RoundToInt(Mathf.Clamp(value, 0, 1) * byte.MaxValue);
    }

    private static Family[] ReadFamilies()
    {
        var bytes = Assets.Instance.ReadMember("jg2e00_00_00", "jg2p_00_01_00_02.lst") ??
            throw new FileNotFoundException("The original skin liquid table is missing.");
        var rows = Encoding.ASCII.GetString(bytes).Split('\n');
        var fields = rows.Select(
            row => row.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToArray();
        var families = new Family[FamilyCount];
        for (int i = 0; i < FamilyCount; i++)
        {
            int row = i < 4 ? 6 : 7;
            int offsetRow = row + 2;
            int column = (i < 4 ? i : i - 4) * 2 + 1;
            int width = int.Parse(fields[row][column], CultureInfo.InvariantCulture);
            int height = int.Parse(fields[row][column + 1], CultureInfo.InvariantCulture);
            int x = int.Parse(fields[offsetRow][column], CultureInfo.InvariantCulture);
            int y = int.Parse(fields[offsetRow][column + 1], CultureInfo.InvariantCulture);
            families[i] = new Family(fields[10][i + 1], new Vector2I(width, height), new Vector2I(x, y));
        }

        return families;
    }
}
