using System.Globalization;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.Original.Textures;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Rendering.Characters.Shared.Materials;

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
    internal bool Poser { get; init; }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            foreach (Binding binding in _bindings)
                binding.Base?.Dispose();

        base.Dispose(disposing);
    }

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

    internal ImageTexture Texture(string part, Source source, Treatment treatment, CharacterSkinLiquidTextures? previous)
    {
        switch (part)
        {
            case "body_00":
            case "ude_00":
            case "kao" when !Poser:
            case "tikubi_00":
                break;
            default:
                return source.Texture;
        }

        if (FindBinding(part, source.Texture, treatment) is { } existing)
            return existing.Target;

        // Generated Poser skin is private to this character. Keep a clean copy only after the first edit.
        if (Poser && part != "tikubi_00" && source.Pixels is { } pixels && pixels.HasMipmaps() && pixels.GetFormat() == Image.Format.Rgba8)
        {
            _bindings.Add(new Binding(part, source.Texture, source.Texture, treatment));

            return source.Texture;
        }

        // The outgoing body stays live until commit. Only reuse a fully composed texture for the same decal state.
        if (previous is not null && previous._state == _state && previous._version == _version && previous.FindBinding(part, source.Texture, treatment) is { Dirty: false, Base: { } clean } ready)
        {
            _bindings.Add(ready with
            {
                Base = (Image)clean.Duplicate()
            });

            return ready.Target;
        }

        Image original = source.Pixels is null ? source.Texture.GetImage() : (Image)source.Pixels.Duplicate();

        try
        {
            ImageTexture composedTexture;

            if (part != "tikubi_00" && !_state.HasDecals && original.HasMipmaps() && original.GetFormat() == Image.Format.Rgba8)
            {
                using Image? readback = source.Pixels is null ? (Image)original.Duplicate() : null;
                composedTexture = ImageTexture.CreateFromImage(source.Pixels ?? readback!);
                original.ClearMipmaps();
            }
            else
            {
                original.ClearMipmaps();
                original.Convert(Image.Format.Rgba8);
                using Image composed = Compose(original, part, treatment);
                composedTexture = ImageTexture.CreateFromImage(composed);
            }

            composedTexture.ResourceName = source.Texture.ResourceName;

            _bindings.Add(new Binding(part, source.Texture, composedTexture, treatment)
            {
                Base = original
            });

            return composedTexture;
        }
        catch
        {
            original.Dispose();

            throw;
        }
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

            if (binding.Base is null)
            {
                binding.Base = binding.Target.GetImage();
                binding.Base.ClearMipmaps();
            }

            using Image image = Compose(binding.Base, binding.Part, binding.Treatment);
            binding.Target.Update(image);
        }
    }

    private Image Compose(Image original, string part, Treatment treatment)
    {
        // Image.Duplicate shares pixels until the writable mapping detaches the destination.
        var composed = (Image)original.Duplicate();

        try
        {
            using (var mapped = new NativeRendering.ImagePixels(composed))
            {
                Compose(composed.GetSize(), mapped.Pixels, part, treatment);
            }

            composed.GenerateMipmaps();

            return composed;
        }
        catch
        {
            composed.Dispose();

            throw;
        }
    }

    private void Compose(Vector2I size, Span<byte> pixels, string part, Treatment treatment)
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

            using Image? overlayImage = file is null ? null : TextureFormat.DecodeImage(file.Name, file.Bytes, true);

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

                if (overlay[from + 3] == 0)
                    continue;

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

    internal readonly record struct Source(ImageTexture Texture, Image? Pixels = null) : IDisposable
    {
        public void Dispose()
        {
            Pixels?.Dispose();
        }
    }

    internal readonly record struct Treatment(Color Skin, Color Shadow, float Opacity);

    private sealed record Layer(Vector2I Size, byte[] Pixels);

    private sealed record Binding(string Part, ImageTexture SourceTexture, ImageTexture Target, Treatment Treatment)
    {
        internal bool Dirty;
        internal Image? Base { get; set; }
    }
}