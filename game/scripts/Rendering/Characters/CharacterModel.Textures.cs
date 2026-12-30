using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Security.Cryptography;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.Original.Textures;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;
using CharacterSkinLiquidTextures = AAReborn.Rendering.Characters.Shared.Materials.CharacterSkinLiquidTextures;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    private const string MakerTextures = "jg2e03_00_00";
    private const string ClothingTextures = "jg2p03_00_00";
    private const int ShoeSelectionCount = 5;
    private const int MaximumSockSelection = 5;

    private static string BodyHairName(string prefix, byte shape) => FormattableString.Invariant($"{prefix}_02_00_00_{shape:D2}.tga");

    private static string MosaicStem(int slot) => FormattableString.Invariant($"AS00_03_00_{slot:D2}");

    internal readonly record struct EmbeddedTexture(string Name, Vector256<byte> Digest, bool NormalizeDds)
    {
        private const int Limit = 4096;

        private static readonly ConditionalWeakTable<byte[], byte[]> Digests = new();
        private static readonly Lock TextureGate = new();
        private static readonly Dictionary<EmbeddedTexture, WeakReference<ImageTexture>> Textures = [];

        internal string? ResourceName { get; init; }

        internal static EmbeddedTexture Identify(string name, byte[] bytes, bool normalizeDds)
        {
            // Source arrays are immutable, but a redirected texture can have several names and decode modes.
            byte[] digest = Digests.GetValue(bytes, static source => SHA256.HashData(source));

            return new EmbeddedTexture(name.Replace('\\', '/').ToUpperInvariant(), MemoryMarshal.Read<Vector256<byte>>(digest), normalizeDds);
        }

        internal ImageTexture? Find()
        {
            lock (TextureGate)
            {
                return FindLocked();
            }
        }

        private ImageTexture? FindLocked()
        {
            if (Textures.TryGetValue(this, out WeakReference<ImageTexture>? entry) && entry.TryGetTarget(out ImageTexture? texture) && GodotObject.IsInstanceValid(texture))
                return texture;

            return null;
        }

        internal ImageTexture Store(ImageTexture texture)
        {
            lock (TextureGate)
            {
                if (FindLocked() is { } shared)
                {
                    texture.Dispose();

                    return shared;
                }

                if (Textures.Count >= Limit)
                    Textures.Clear();

                Textures[this] = new WeakReference<ImageTexture>(texture);
            }

            return texture;
        }
    }

    internal readonly record struct ArchiveTextureKey(string Pack, string Name, Palette Palette, Color Tint);
    internal readonly record struct GeneratedSkin(string Name, SkinPaletteKey Palette, ImageTexture Texture);
    internal readonly record struct SkinPaletteKey(Color Tint, byte TanSlot, float TanOpacity, uint TanColor);

    internal sealed class EncounterTextures
    {
        private byte[]? _card;
        private int _generation;
        private AauMemberAppearance? _style;

        internal EncounterTextures()
        {
            Archive = [];
            Skin = new Dictionary<string, GeneratedSkin>(StringComparer.OrdinalIgnoreCase);
        }

        internal EncounterTextures(EncounterTextures source, bool skinOnly)
        {
            _card = source._card;
            _style = source._style;
            _generation = source._generation;
            Archive = skinOnly ? [] : new Dictionary<ArchiveTextureKey, ImageTexture>(source.Archive);
            Skin = new Dictionary<string, GeneratedSkin>(source.Skin, source.Skin.Comparer);
        }

        internal RenderedMeshes? Building { get; set; }
        internal Dictionary<ArchiveTextureKey, ImageTexture> Archive { get; }
        internal Dictionary<string, GeneratedSkin> Skin { get; }

        internal bool Matches(byte[]? card, AauMemberAppearance? style) => ReferenceEquals(_card, card) && ReferenceEquals(_style, style) && _generation == Assets.Instance.ClassCacheGeneration;

        internal void Bind(byte[] card, AauMemberAppearance? style)
        {
            if (Matches(card, style))
                return;

            Archive.Clear();
            Skin.Clear();
            _card = card;
            _style = style;
            _generation = Assets.Instance.ClassCacheGeneration;
        }
    }

    internal readonly record struct SkinSource(Color Tint, byte TanSlot, float TanOpacity, OriginalSkinTextures Table, CardModelOverrides? Overrides);

    internal readonly record struct Pattern(ImageTexture Decal, ImageTexture? Ramp);
    internal readonly record struct AppliedPattern(int Generation, PatternKey Key, Pattern? Texture);

    internal readonly record struct PatternKey(int Slot, bool Skirt, WardrobePattern Style);

    private sealed partial class Appearance
    {
        internal const int MaximumPatternId = 999;
        private const int LipShadeFirstColumn = 108;
        private const int LipShadeLastColumn = 148;
        private const float LipShadeBlend = 0.7f;

        private static readonly int[] SockRampSlots =
        [
            0,
            1,
            3,
            2,
            4
        ];

        // The source buffer is immutable. Keep only its last completed upload without extending either lifetime.
        private static readonly ConditionalWeakTable<byte[], CompletedTexture> CompletedTextures = new();

        private ImageTexture? MosaicTexture(int slot)
        {
            string stem = MosaicStem(slot);

            return ArchiveTexture(MakerTextures, stem + "_00.tga", Palette.None, Colors.White) ?? StockMosaicTexture(stem);
        }

        private ImageTexture? StockMosaicTexture(string stem)
        {
            return MosaicAnimation?.Select(stem, ReadFrame) ?? ArchiveTexture(MakerTextures, stem + "_00.bmp", Palette.None, Colors.White);

            Image? ReadFrame(int phase)
            {
                string member = FormattableString.Invariant($"{stem}_{phase:D2}.bmp");

                if (ReadTextureFile(MakerTextures, member, _overrides) is not { } file)
                    return null;

                Image? image = TextureFormat.DecodeImage(file.Name, file.Bytes, true);
                image?.FixAlphaEdges();
                image?.GenerateMipmaps();

                return image;
            }
        }

        private ImageTexture? ModelTexture(string name, Dictionary<string, byte[]> textures)
        {
            if (_overrides?.FindTexture(name) is { } replacement && Decode(replacement.Name, replacement.Bytes) is { } custom)
                return custom;

            return textures.TryGetValue(name, out byte[]? embedded) ? Decode(name, embedded) : null;
        }

        private string? GarmentRamp(int channel)
        {
            FormattableString name;

            switch (channel)
            {
                case >= (int)GarmentPart.Primary and <= (int)GarmentPart.Quaternary:
                    name = $"40_{Style:D2}_{channel:D2}";

                    break;
                case (int)GarmentPart.Skirt:
                case (int)GarmentPart.SecondarySkirt:
                    name = $"50_{Style:D2}_{channel - (int)GarmentPart.Skirt:D2}";

                    break;
                case (int)GarmentPart.Underwear:
                    name = $"80_{Style:D2}_00";

                    break;
                case (int)GarmentPart.Socks when _prefix == "s00":
                    return "60_00_00";
                case (int)GarmentPart.Socks when _sock is >= 1 and <= MaximumSockSelection:
                    int sockSlot = SockRampSlots[_sock - 1];
                    name = $"60_{sockSlot:D2}_00";

                    break;
                case (int)GarmentPart.IndoorShoes or (int)GarmentPart.OutdoorShoes when _shoe is >= 1 and < ShoeSelectionCount:
                    name = $"70_{_shoe - 1:D2}_{channel - (int)GarmentPart.IndoorShoes:D2}";

                    break;
                default:
                    return null;
            }

            return FormattableString.Invariant(name);
        }

        internal static string GarmentDecal(int channel, int style, int? socks, int shoes)
        {
            FormattableString name;

            switch (channel)
            {
                case <= (int)GarmentPart.Quaternary:
                    name = $"40_00_{style:D2}_{channel:D2}";

                    break;
                case (int)GarmentPart.Skirt:
                case (int)GarmentPart.SecondarySkirt:
                    name = $"50_{style:D2}_00_{channel - (int)GarmentPart.Skirt:D2}";

                    break;
                case (int)GarmentPart.Underwear:
                    name = $"80_00_{style:D2}_00";

                    break;
                case (int)GarmentPart.Socks when socks is null:
                    return "60_00_00_00";
                case (int)GarmentPart.Socks when socks is >= 1 and <= MaximumSockSelection:
                    int sockSlot = SockRampSlots[socks.Value - 1];
                    name = $"60_00_{sockSlot:D2}_00";

                    break;
                case (int)GarmentPart.IndoorShoes or (int)GarmentPart.OutdoorShoes when shoes is >= 1 and < ShoeSelectionCount:
                    name = $"70_00_{shoes - 1:D2}_{channel - (int)GarmentPart.IndoorShoes:D2}";

                    break;
                default:
                    return "";
            }

            return FormattableString.Invariant(name);
        }

        private Pattern? ClothingPattern(int garment)
        {
            bool skirt = (GarmentPart)garment == GarmentPart.Skirt;
            WardrobePattern style = skirt ? _skirt : _underwear;

            var key = new PatternKey(Style, skirt, style);
            int generation = Assets.Instance.ClassCacheGeneration;
            Patterns ??= [];

            if (Patterns.TryGetValue(garment, out AppliedPattern cachedPattern))
            {
                if (cachedPattern.Generation != generation || cachedPattern.Key.Slot != Style)
                    cachedPattern = default;
                else if (cachedPattern.Key.Style == style)
                    return cachedPattern.Texture;
            }

            Pattern? pattern = null;

            if (style.Id is > 0 and <= MaximumPatternId)
            {
                ImageTexture? decal = style.Id == cachedPattern.Key.Style.Id && style.Hue == cachedPattern.Key.Style.Hue && style.Lightness == cachedPattern.Key.Style.Lightness ? cachedPattern.Texture?.Decal : null;

                if (decal is null)
                {
                    using Image? prepared = PredecodedTextures?.OpenPattern(key);

                    if (prepared is not null)
                    {
                        decal = ImageTexture.CreateFromImage(prepared);
                    }
                    else if (Assets.Instance.ReadClothingPattern(Style, style.Id, skirt) is { } file)
                    {
                        using Image? image = TextureFormat.DecodeImage(file.Name, file.Bytes, true);

                        if (image is not null)
                            decal = RecolorPattern(image, style.Hue, style.Lightness, false);
                    }

                    if (decal is not null)
                        decal.ResourceName = $"{(skirt ? "skirt" : "sitagi")}{Style:D2}/{style.Id:D3}";
                }

                if (decal is not null)
                {
                    ImageTexture? ramp = style.ShadowHue == cachedPattern.Key.Style.ShadowHue && style.ShadowLightness == cachedPattern.Key.Style.ShadowLightness ? cachedPattern.Texture?.Ramp : null;

                    if (ramp is null && Assets.Instance.ReadSharedMember("jg2p03_00_00", "aa01_01_01_01.tga") is { } template)
                    {
                        using var rampImage = new Image();

                        if (rampImage.LoadTgaFromBuffer(template) == Error.Ok)
                            ramp = RecolorPattern(rampImage, style.ShadowHue, style.ShadowLightness, true);
                    }

                    pattern = new Pattern(decal, ramp);
                }
            }

            Patterns[garment] = new AppliedPattern(generation, key, pattern);

            return pattern;
        }

        private ImageTexture? ArchiveTexture(string pack, string name, Palette palette, Color tint)
        {
            if (_garmentUpdates is not null && palette != Palette.None)
            {
                var mutableKey = $"{pack}/{name}/{palette}";
                bool hasCachedTexture = _garmentTextures.TryGetValue(mutableKey, out (AssetFile? AssetSource, Color Tint, ImageTexture? Texture) cached);

                if (hasCachedTexture && cached.Tint == tint)
                    return cached.Texture;

                AssetFile? textureAsset = hasCachedTexture ? cached.AssetSource : ReadTextureFile(pack, name, _overrides);
                ImageTexture? tintedTexture = textureAsset is null ? null : DecodeResolved(textureAsset, palette, tint, name);

                _garmentTextures[mutableKey] = (textureAsset, tint, tintedTexture);

                return tintedTexture;
            }

            if (EncounterTextures is { } shared)
            {
                var key = new ArchiveTextureKey(pack, name, palette, tint);

                if (!shared.Archive.TryGetValue(key, out ImageTexture? reused))
                {
                    reused = LoadArchiveTexture(pack, name, palette, tint);

                    if (reused is not null)
                        shared.Archive.Add(key, reused);
                }

                return reused;
            }

            _textures ??= new Dictionary<string, ImageTexture?>(StringComparer.OrdinalIgnoreCase);
            var textureCacheKey = $"{pack}/{name}/{(int)palette}/{tint.ToHtml()}";

            if (!_textures.TryGetValue(textureCacheKey, out ImageTexture? texture))
            {
                texture = LoadArchiveTexture(pack, name, palette, tint);
                _textures.Add(textureCacheKey, texture);
            }

            return texture;
        }

        private ImageTexture? LoadArchiveTexture(string pack, string name, Palette palette, Color tint)
        {
            PreparedTextures.TextureData? prepared = palette switch
            {
                Palette.None when pack == MakerTextures => PredecodedTextures?.BodyTexture(name),
                Palette.Garment when pack == ClothingTextures => PredecodedTextures?.Garment(name, tint),
                _ => null
            };

            if (prepared is not null)
            {
                CampusResources.TextureSource key = default;
                EmbeddedTexture? upload = null;

                if (Campus is not null)
                {
                    key = prepared.CampusKey(palette, tint);

                    if (Campus.Find(key) is { } shared)
                        return shared;
                }
                else
                {
                    upload = prepared.UploadKey(name);

                    if (upload?.Find() is { } shared)
                        return shared;
                }

                using Image pixels = prepared.Open();
                var texture = ImageTexture.CreateFromImage(pixels);
                texture.ResourceName = name;

                return Campus?.Store(key, texture) ?? upload?.Store(texture) ?? texture;
            }

            AssetFile? file = ReadTextureFile(pack, name, _overrides);

            return file is null ? null : DecodeResolved(file, palette, tint, name);
        }

        private ImageTexture? DecodeResolved(AssetFile file, Palette palette, Color tint, string? resourceName = null)
        {
            if (resourceName is null || Campus is null)
                return Decode(file.Bytes, new TextureVariant(file.Name, resourceName, palette, tint), false);

            var key = new CampusResources.TextureSource(resourceName, EmbeddedTexture.Identify(file.Name, file.Bytes, true), palette, tint);

            if (Campus.Find(key) is { } shared)
                return shared;

            ImageTexture? texture = UploadTexture(file.Name, file.Bytes, palette, tint);

            if (texture is null)
                return null;

            texture.ResourceName = resourceName;

            return Campus.Store(key, texture);
        }

        internal static AssetFile? ReadTextureFile(string pack, string name, CardModelOverrides? overrides) => overrides?.FindTexture(name) ?? ReadArchiveTextureFile(pack, name, overrides);

        private static AssetFile? ReadArchiveTextureFile(string pack, string name, CardModelOverrides? overrides)
        {
            byte[]? textureBytes;

            if (overrides is not null)
            {
                AssetFile? file = overrides.ReadArchive(pack, name, true);

                if (file is not null)
                    return file;

                if (ReportedMissingRedirect(overrides, pack, name))
                    return null;

                textureBytes = null;
            }
            else
            {
                textureBytes = Assets.Instance.ReadGlobalTexture(name) ?? Assets.Instance.ReadSharedMember(pack, name, true);
            }

            textureBytes ??= pack == "jg2p03_00_00" ? Assets.Instance.ReadSharedRegisteredMember("jg2p03_", name, true) : null;

            if (textureBytes is null && pack == MakerTextures && (name.Contains("_14_00_00_", StringComparison.Ordinal) || name.Contains("_12_00_00_", StringComparison.Ordinal)))
                textureBytes = Assets.Instance.ReadSharedRegisteredMember("jg2e03_", name, true);

            if (textureBytes is null)
                Assets.Instance.ReportMissingAsset(name, pack);

            return textureBytes is null ? null : new AssetFile(name, textureBytes);
        }

        private CharacterSkinLiquidTextures.Source? SkinTexture(string name, string part)
        {
            _generatedSkin ??= EncounterTextures?.Skin ?? new Dictionary<string, GeneratedSkin>(StringComparer.OrdinalIgnoreCase);
            var palette = new SkinPaletteKey(_skin, _tanSlot, _tanOpacity, _overrides?.CustomTanColor ?? CardModelOverrides.DefaultTanColor);

            if (_generatedSkin.TryGetValue(part, out GeneratedSkin cached) && cached.Palette == palette && name == cached.Name)
                return new CharacterSkinLiquidTextures.Source(cached.Texture);

            var source = new SkinSource(_skin, _tanSlot, _tanOpacity, SkinTextures, _overrides);
            CharacterSkinLiquidTextures.Source? generated = BuildSkinTexture(name, part, source);

            if (generated is { } skin)
                _generatedSkin[part] = new GeneratedSkin(name, palette, skin.Texture);

            return generated;
        }

        private CharacterSkinLiquidTextures.Source? BuildSkinTexture(string name, string part, SkinSource source)
        {
            CampusResources.TextureSource key = default;
            EmbeddedTexture? upload = null;

            if (PredecodedTextures?.FindSkin(part, name) is { } prepared)
            {
                if (prepared.Cached is { } cached && SkinLiquid is not { Poser: true })
                {
                    ImageTexture? shared;

                    if (Campus is not null)
                    {
                        key = cached.CampusKey(Palette.Skin, source.Tint);
                        shared = Campus.Find(key);
                    }
                    else
                    {
                        // Only the pristine upload is immutable. Poser edits its source texture in place.
                        upload = cached.UploadKey(name);
                        shared = upload?.Find();
                    }

                    if (shared is not null)
                        return new CharacterSkinLiquidTextures.Source(shared, SkinLiquid is null ? null : PredecodedTextures.OpenSkin(prepared));
                }

                if (PredecodedTextures.OpenSkin(prepared) is { } pixels)
                    return Upload(pixels, prepared.Cached is null || SkinLiquid is { Poser: true } ? null : Campus);
            }

            SkinLayers layers = ReadSkinLayers(name, part, source);

            if (layers.Base is null)
                return null;

            if (Campus is not null)
            {
                key = new CampusResources.TextureSource(name, EmbeddedTexture.Identify(layers.Base.Name, layers.Base.Bytes, true), Palette.Skin, source.Tint)
                {
                    ComposedSkin = true,
                    TanMask = layers.Tan is null ? null : EmbeddedTexture.Identify(layers.Tan.Name, layers.Tan.Bytes, true),
                    TanColor = source.Overrides?.CustomTanColor ?? CardModelOverrides.DefaultTanColor,
                    Opacity = source.TanOpacity
                };

                if (Campus.Find(key) is { } shared)
                    return new CharacterSkinLiquidTextures.Source(shared);
            }

            return ComposeSkinTexture(name, layers, source) is { } image ? Upload(image, Campus) : null;

            CharacterSkinLiquidTextures.Source Upload(Image pixels, CampusResources? campus)
            {
                try
                {
                    var texture = ImageTexture.CreateFromImage(pixels);
                    texture.ResourceName = name;
                    ImageTexture stored = campus?.Store(key, texture) ?? upload?.Store(texture) ?? texture;

                    if (stored == texture)
                        return new CharacterSkinLiquidTextures.Source(texture, pixels);

                    pixels.Dispose();

                    return new CharacterSkinLiquidTextures.Source(stored);
                }
                catch
                {
                    pixels.Dispose();

                    throw;
                }
            }
        }

        private static SkinLayers ReadSkinLayers(string name, string part, SkinSource source, int? remainingBytes = null)
        {
            AssetFile? file = ReadArchiveTextureFile(MakerTextures, name, source.Overrides);

            if (file is null)
                return default;

            // Skip both the large TGA decode and mask read if preparation cannot keep the result.
            if (remainingBytes is { } budget && TextureFormat.TgaSize(file.Name, file.Bytes) is { } size && !FitsRgbaMipmaps(size, budget))
                return default;

            string? tanName = source.Table.Tan(part, source.TanSlot);

            return new SkinLayers(file, tanName is null ? null : ReadArchiveTextureFile(MakerTextures, tanName, source.Overrides));
        }

        internal static Image? ComposeSkinTexture(string name, string part, SkinSource source, int remainingBytes) => ComposeSkinTexture(name, ReadSkinLayers(name, part, source, remainingBytes), source, remainingBytes);

        private static Image? ComposeSkinTexture(string name, SkinLayers layers, SkinSource source, int? remainingBytes = null)
        {
            Image? image = layers.Base is null ? null : TextureFormat.DecodeImage(layers.Base.Name, layers.Base.Bytes, true);

            if (image is null)
                return null;

            try
            {
                // Every skin path produces RGBA8 with mipmaps. Avoid blending a full atlas only to discard it.
                if (remainingBytes is { } budget && !FitsRgbaMipmaps(image.GetSize(), budget))
                {
                    image.Dispose();

                    return null;
                }

                // AA2Unlimited hirestex.lua uses the source dimensions for the generated skin.
                using (Image? mask = layers.Tan is null ? null : TextureFormat.DecodeImage(layers.Tan.Name, layers.Tan.Bytes, true))
                {
                    if (mask is null)
                    {
                        image.ClearMipmaps();
                        ComposeUnmaskedSkin(image, source.Tint);
                    }
                    else if (source.TanOpacity == 0)
                    {
                        Compose(image, Palette.Skin, source.Tint);
                    }
                    else
                    {
                        uint tanColor = source.Overrides?.CustomTanColor ?? CardModelOverrides.DefaultTanColor;
                        Color tan = ReadAppearanceColor(tanColor);
                        ComposeTan(image, mask, tan, source);
                    }
                }

                if (name.Equals("s00_10_00_00_00.tga", StringComparison.OrdinalIgnoreCase) && Convert.ToHexString(MD5.HashData(layers.Base!.Bytes)) == "35DFF3399BA3995947206931D1D76053")
                    SoftenLowerLipShade(image);

                image.GenerateMipmaps();

                return image;
            }
            catch
            {
                image.Dispose();

                throw;
            }
        }

        internal static bool FitsRgbaMipmaps(Vector2I size, int remainingBytes)
        {
            long pixels = remainingBytes / RgbaBytes;

            while (true)
            {
                pixels -= (long)size.X * size.Y;

                if (pixels < 0)
                    return false;

                if (size == Vector2I.One)
                    return true;

                size.X = Math.Max(1, size.X >> 1);
                size.Y = Math.Max(1, size.Y >> 1);
            }
        }

        private ImageTexture? Decode(string name, byte[] textureBytes) => Decode(textureBytes, new TextureVariant(name, null, Palette.None, default), true);

        private ImageTexture? Decode(byte[] textureBytes, in TextureVariant variant, bool embedded)
        {
            if (CompletedTextures.TryGetValue(textureBytes, out CompletedTexture? completed) && completed.Variant == variant && completed.Texture.TryGetTarget(out ImageTexture? ready) && GodotObject.IsInstanceValid(ready))
                return ready;

            EmbeddedTexture? key = embedded ? PredecodedTextures?.Identity(variant.SourceName, textureBytes) ?? EmbeddedTexture.Identify(variant.SourceName, textureBytes, false) : null;
            ImageTexture? texture = key?.Find();

            if (texture is null)
            {
                texture = UploadTexture(variant.SourceName, textureBytes, variant.Palette, variant.Tint);

                if (texture is null)
                    return null;

                if (variant.ResourceName is not null)
                    texture.ResourceName = variant.ResourceName;

                texture = key?.Store(texture) ?? texture;
            }

            CompletedTextures.AddOrUpdate(textureBytes, new CompletedTexture(variant, new WeakReference<ImageTexture>(texture)));

            return texture;
        }

        private ImageTexture? UploadTexture(string name, byte[] textureBytes, Palette palette, Color tint)
        {
            using Image? prepared = palette == Palette.None ? PredecodedTextures?.Open(name, textureBytes) : null;

            if (prepared is not null)
                return ImageTexture.CreateFromImage(prepared);

            using Image? image = TextureFormat.DecodeImage(name, textureBytes, true);

            if (image is null)
                return null;

            if (palette != Palette.None)
                Compose(image, palette, tint);

            if (palette == Palette.Skin && name == "s00_10_00_00_00.tga")
            {
                byte[] checksum = MD5.HashData(textureBytes);

                if (Convert.ToHexString(checksum) == "35DFF3399BA3995947206931D1D76053")
                    SoftenLowerLipShade(image);
            }

            // Composed palettes have uniform alpha, so there are no edges to repair.
            if (palette == Palette.None)
                image.FixAlphaEdges();

            // The toon ramp sampler only reads the base level.
            if (palette != Palette.Ramp)
                image.GenerateMipmaps();

            return ImageTexture.CreateFromImage(image);
        }

        private static void SoftenLowerLipShade(Image image)
        {
            // The stock 256px male atlas has a dark band below the mouth seam at rows 206–213.
            // Blend toward the skin above and below it so the seam and card skin color stay intact.
            const int skinAbove = 205;
            const int skinBelow = 214;
            const int firstByte = LipShadeFirstColumn * RgbaBytes;
            const int rowBytes = (LipShadeLastColumn - LipShadeFirstColumn) * RgbaBytes;
            int stride = image.GetWidth() * RgbaBytes;
            using var mapped = new NativeRendering.ImagePixels(image);
            ReadOnlySpan<byte> above = mapped.Pixels.Slice(skinAbove * stride + firstByte, rowBytes);
            ReadOnlySpan<byte> below = mapped.Pixels.Slice(skinBelow * stride + firstByte, rowBytes);

            for (int pixelY = skinAbove + 1; pixelY < skinBelow; pixelY++)
            {
                float verticalBlendWeight = (pixelY - skinAbove) / (float)(skinBelow - skinAbove);
                Span<byte> row = mapped.Pixels.Slice(pixelY * stride + firstByte, rowBytes);

                for (var channel = 0; channel < row.Length; channel++)
                {
                    float skin = Mathf.Lerp(above[channel] / (float)byte.MaxValue, below[channel] / (float)byte.MaxValue, verticalBlendWeight);
                    float softened = Mathf.Lerp(row[channel] / (float)byte.MaxValue, skin, LipShadeBlend);
                    row[channel] = (byte)(softened * byte.MaxValue + 0.5f);
                }
            }
        }

        private readonly record struct TextureVariant(string SourceName, string? ResourceName, Palette Palette, Color Tint);
        private sealed record CompletedTexture(TextureVariant Variant, WeakReference<ImageTexture> Texture);

        private readonly record struct SkinLayers(AssetFile? Base, AssetFile? Tan);
    }
}