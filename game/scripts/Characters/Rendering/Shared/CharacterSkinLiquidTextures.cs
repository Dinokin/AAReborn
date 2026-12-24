using System.Buffers;
using System.Globalization;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Textures;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed partial class CharacterSkinLiquidTextures : Node
{
    private const string TextureArchive = "jg2e03_00_00";
    private const int RgbaBytes = 4;
    private readonly List<Binding> _bindings = [];
    private readonly Dictionary<string, Layer> _layers = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Name, int Width, int Height), byte[]> _scaledLayers = [];
    private CardModelOverrides? _overrides;
    private bool _pending;
    private CharacterSkinLiquidState _state = null!;
    private OriginalSkinTextures _table = null!;
    private uint _version;

    internal void Configure(CharacterSkinLiquidState skinLiquidState, OriginalSkinTextures table, CardModelOverrides? overrides)
    {
        _state = skinLiquidState;
        _version = skinLiquidState.Version;
        _table = table;
        _overrides = overrides;
    }

    internal void Rebind(CharacterSkinLiquidState state)
    {
        if (ReferenceEquals(_state, state))
            return;

        _state = state;
        Refresh(null);
        Flush();
    }

    public override void _EnterTree()
    {
        _state.Changed += Refresh;

        // Modules can change decals after a detached preview has composed its textures.
        if (_version != _state.Version)
            Refresh(null);
    }

    public override void _ExitTree()
    {
        _state.Changed -= Refresh;

        if (_pending)
            Flush();
    }

    private Binding? FindBinding(string part, ImageTexture source, Treatment treatment)
    {
        foreach (Binding binding in _bindings)
        {
            if (binding.Part == part && binding.SourceTexture == source && binding.Treatment == treatment)
                return binding;
        }

        return null;
    }

    internal ImageTexture Texture(string part, ImageTexture sourceTexture, Treatment treatment, CharacterSkinLiquidTextures? previous = null)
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

        if (FindBinding(part, sourceTexture, treatment) is { } existing)
            return existing.Target;

        // The outgoing body stays live until commit. Only reuse a fully composed texture for the same decal state.
        if (previous is not null && previous._state == _state && previous._version == _version && previous.FindBinding(part, sourceTexture, treatment) is { Dirty: false } ready)
        {
            _bindings.Add(ready with
            {
            });

            return ready.Target;
        }

        using Image image = sourceTexture.GetImage();
        image.ClearMipmaps();
        image.Convert(Image.Format.Rgba8);
        var original = new Layer(image.GetSize(), image.GetData());
        using Image composed = Compose(original, part, treatment);
        var composedTexture = ImageTexture.CreateFromImage(composed);
        composedTexture.ResourceName = sourceTexture.ResourceName;
        var binding = new Binding(part, sourceTexture, original, composedTexture, treatment);
        _bindings.Add(binding);

        return composedTexture;
    }

    private void Refresh(CharacterLiquidRegion? region)
    {
        _version = _state.Version;

        foreach (Binding binding in _bindings)
        {
            if (region.HasValue &&
                binding.Part switch
                {
                    "body_00" => region == CharacterLiquidRegion.Head,
                    "kao" => region != CharacterLiquidRegion.Head,
                    "ude_00" or "tikubi_00" => region != CharacterLiquidRegion.UpperFront,
                    _ => throw new InvalidOperationException("Unknown original skin liquid material.")
                })
                continue;

            binding.Dirty = true;

            if (!_pending)
            {
                _pending = true;
                RenderingServer.FramePreDraw += Flush;
            }
        }
    }

    private void Flush()
    {
        RenderingServer.FramePreDraw -= Flush;
        _pending = false;

        foreach (Binding binding in _bindings)
        {
            if (!binding.Dirty)
                continue;

            binding.Dirty = false;
            using Image image = Compose(binding.Base, binding.Part, binding.Treatment);
            binding.Target.Update(image);
        }
    }

    private Image Compose(Layer original, string part, Treatment treatment)
    {
        byte[] scratch = ArrayPool<byte>.Shared.Rent(original.Pixels.Length);

        try
        {
            Span<byte> pixels = scratch.AsSpan(0, original.Pixels.Length);
            original.Pixels.CopyTo(pixels);

            return Compose(original.Size, pixels, part, treatment);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(scratch);
        }
    }

    private Image Compose(Vector2I size, Span<byte> pixels, string part, Treatment treatment)
    {
        int width = size.X;
        int height = size.Y;

        switch (part)
        {
            case "body_00":
                int bodyAtlasSize = _table.AtlasSize("body_00");

                for (var family = 0; family < (int)CharacterLiquidRegion.Head; family++)
                {
                    var region = (CharacterLiquidRegion)family;
                    Blend(pixels, width, height, (TextureFamily)family, _state[region], bodyAtlasSize, treatment, false);
                }

                break;
            case "ude_00":
                Blend(pixels, width, height, TextureFamily.Arms, _state[CharacterLiquidRegion.UpperFront], _table.AtlasSize("ude_00"), treatment, false);

                break;
            case "kao":
                Blend(pixels, width, height, TextureFamily.Face, _state[CharacterLiquidRegion.Head], _table.AtlasSize("kao"), treatment, false);

                break;
            case "tikubi_00":
                for (var alphaByteOffset = 3; alphaByteOffset < pixels.Length; alphaByteOffset += RgbaBytes)
                    pixels[alphaByteOffset] = Byte(pixels[alphaByteOffset] / (float)byte.MaxValue * treatment.Opacity);

                Blend(pixels, width, height, TextureFamily.Detail, _state[CharacterLiquidRegion.UpperFront], _table.AtlasSize("tikubi_00"), treatment, true);

                break;
            default:
                throw new InvalidOperationException("Unknown original skin liquid material.");
        }

        var composedImage = Image.CreateFromData(width, height, false, Image.Format.Rgba8, pixels);
        composedImage.GenerateMipmaps();

        return composedImage;
    }

    private void Blend(Span<byte> pixels, int width, int height, TextureFamily familyIndex, byte tier, int atlasSize, Treatment treatment, bool detail)
    {
        if (tier == 0)
            return;

        OriginalSkinTextures.LiquidFamily family = _table.Liquid((int)familyIndex);

        if (family.Name == "0" || atlasSize == 0)
            return;

        string name = family.Name.Replace("%02d", tier.ToString("D2", CultureInfo.InvariantCulture), StringComparison.Ordinal);

        if (!_layers.TryGetValue(name, out Layer? originalLayer))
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

            using Image? overlayImage = file is null ? null : CharacterTextureFormat.DecodeImage(file);

            if (overlayImage is null)
                throw new InvalidDataException("An original skin liquid texture could not be decoded.");

            overlayImage.ClearMipmaps();
            overlayImage.Convert(Image.Format.Rgba8);
            originalLayer = new Layer(overlayImage.GetSize(), overlayImage.GetData());
            _layers.Add(name, originalLayer);
        }

        int targetWidth = family.Width * width / atlasSize;
        int targetHeight = family.Height * height / atlasSize;
        int offsetX = family.AtlasOffsetX * width / atlasSize;
        int offsetY = family.AtlasOffsetY * height / atlasSize;
        (string name, int targetWidth, int targetHeight) geometry = (name, targetWidth, targetHeight);

        if (!_scaledLayers.TryGetValue(geometry, out byte[]? overlay))
        {
            if (targetWidth == originalLayer.Size.X && targetHeight == originalLayer.Size.Y)
            {
                overlay = originalLayer.Pixels;
            }
            else
            {
                using var layer = Image.CreateFromData(originalLayer.Size.X, originalLayer.Size.Y, false, Image.Format.Rgba8, originalLayer.Pixels);
                layer.Resize(targetWidth, targetHeight);
                overlay = layer.GetData();
            }

            _scaledLayers.Add(geometry, overlay);
        }

        for (var overlayY = 0; overlayY < targetHeight; overlayY++)
        {
            for (var overlayX = 0; overlayX < targetWidth; overlayX++)
            {
                int from = (overlayY * targetWidth + overlayX) * RgbaBytes;
                int to = ((overlayY + offsetY) * width + overlayX + offsetX) * RgbaBytes;
                float alpha = overlay[from + 3] / (float)byte.MaxValue;
                float red = overlay[from] / (float)byte.MaxValue;

                for (var channel = 0; channel < 3; channel++)
                {
                    float liquid = detail ? overlay[from + channel] / (float)byte.MaxValue : Mathf.Lerp(treatment.Shadow[channel], treatment.Skin[channel] + alpha * (1 - treatment.Skin[channel]), red);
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

    private static byte Byte(float normalizedChannel) => (byte)Mathf.RoundToInt(Mathf.Clamp(normalizedChannel, 0, 1) * byte.MaxValue);

    private enum TextureFamily
    {
        UpperFront = 0,
        UpperBack = 1,
        LowerFront = 2,
        LowerBack = 3,
        Face = 4,
        Arms = 5,
        Detail = 6
    }

    internal readonly record struct Treatment(Color Skin, Color Shadow, float Opacity);

    private sealed record Layer(Vector2I Size, byte[] Pixels);

    private sealed record Binding(string Part, ImageTexture SourceTexture, Layer Base, ImageTexture Target, Treatment Treatment)
    {
        internal bool Dirty;
    }
}