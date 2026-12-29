using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Models;
using AAReborn.Formats.Original.Textures;
using Godot;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    internal sealed partial class PreparedTextures
    {
        private const int SharedLimit = 4096;
        private const int MaximumBytes = 16 * 1024 * 1024;
        private static readonly Lock SharedGate = new();
        private static readonly Dictionary<EmbeddedTexture, WeakReference<TextureData>> Shared = [];
        private readonly Lock _gate = new();
        private readonly Dictionary<byte[], TextureData> _textures = new(ReferenceEqualityComparer.Instance);
        private Dictionary<string, TextureData>? _bodyTextures;
        private int _bytes;
        private bool _closed;
        private Dictionary<ArchiveTextureKey, TextureData>? _garments;
        private Dictionary<PatternKey, TextureData>? _patterns;
        private Dictionary<string, PreparedSkin>? _skin;

        internal void PrepareSkin(PreparedEncounterModels models, SkinSource source, int faceSlot, CancellationToken cancellation)
        {
            PreparedBody body = models.Body!;
            int height = body.Key.Male ? body.Key.Height : 0;
            HashSet<string>? unavailable = null;
            Prepare(body.Model);

            if (models.ActiveSkinParts is null)
            {
                Prepare(models.Face);
                Prepare(models.Legs);
            }

            void Prepare(XxModel model)
            {
                foreach (XxMaterial material in model.Materials)
                {
                    if (_bytes >= MaximumBytes)
                        return;

                    cancellation.ThrowIfCancellationRequested();
                    int separator = material.Name.IndexOf("_M_", StringComparison.Ordinal);
                    string part = separator >= 0 ? material.Name[(separator + 3)..] : material.Name;

                    if (part is "tikubi_00" or "Kmoza_00" || models.ActiveSkinParts?.Contains(part) == true || _skin?.ContainsKey(part) == true || unavailable?.Contains(part) == true)
                        continue;

                    if (source.Table.Texture(part, part == "kao" ? faceSlot : height, 0, 0) is not { } name)
                        continue;

                    if (Appearance.ComposeSkinTexture(name, part, source, MaximumBytes - _bytes) is not { } image)
                    {
                        (unavailable ??= new HashSet<string>(StringComparer.Ordinal)).Add(part);

                        continue;
                    }

                    long size = image.GetDataSize();

                    lock (_gate)
                    {
                        if (_closed || size > MaximumBytes - _bytes)
                        {
                            image.Dispose();

                            if (_closed)
                                return;

                            continue;
                        }

                        (_skin ??= new Dictionary<string, PreparedSkin>(StringComparer.OrdinalIgnoreCase)).Add(part, new PreparedSkin(name, image, (int)size));
                        _bytes += (int)size;
                    }
                }
            }
        }

        internal PreparedSkin? FindSkin(string part, string name)
        {
            lock (_gate)
            {
                return _skin?.TryGetValue(part, out PreparedSkin? skin) == true && skin.Name == name ? skin : null;
            }
        }

        internal Image? OpenSkin(PreparedSkin skin)
        {
            if (skin.Pixels is { } pixels)
                lock (_gate)
                {
                    // Clear may dispose the original between lookup and upload.
                    if (!_closed)
                        return (Image)pixels.Duplicate();
                }

            return skin.Cached?.Open();
        }

        internal void PrepareGarments(PreparedEncounterModels models, WardrobeOutfit outfit, CardModelOverrides? overrides, CancellationToken cancellation)
        {
            PreparedBody body = models.Body!;
            string prefix = body.Key.Male ? "s00" : "a00";
            var channels = 0;
            Prepare(body.Model);
            Prepare(models.Legs);

            if (models.Skirt is not null)
                Prepare(models.Skirt);

            void Prepare(XxModel model)
            {
                foreach (XxMaterial material in model.Materials)
                {
                    if (_bytes >= MaximumBytes)
                        return;

                    cancellation.ThrowIfCancellationRequested();
                    int separator = material.Name.IndexOf("_M_", StringComparison.Ordinal);
                    ReadOnlySpan<char> part = material.Name.AsSpan(separator < 0 ? 0 : separator + 3);
                    int channel = OutfitColor(part);

                    if (channel < 0 || channel >= (int)GarmentPart.IndoorShoes || (channels & (1 << channel)) != 0)
                        continue;

                    channels |= 1 << channel;

                    if (!body.Key.Male && part is "Lo_00" or "sitagi_00")
                    {
                        bool skirt = part.SequenceEqual("Lo_00");

                        if (PreparePattern(new PatternKey(body.Source.Slot, skirt, skirt ? outfit.SkirtPattern : outfit.UnderwearPattern)))
                            continue;
                    }

                    string decal = Appearance.GarmentDecal(channel, body.Source.Slot, body.Key.Male ? null : outfit.Socks, outfit.IndoorShoes);

                    if (decal.Length == 0)
                        continue;

                    var key = new ArchiveTextureKey(ClothingTextures, $"{prefix}_{decal}.tga", Palette.Garment, ReadWardrobeColor(outfit.Palette[channel]));

                    if (Appearance.ReadTextureFile(key.Pack, key.Name, overrides) is not { } file)
                        continue;

                    if (TextureFormat.TgaSize(file.Name, file.Bytes) is { } size && !Appearance.FitsRgbaMipmaps(size, MaximumBytes - _bytes))
                        continue;

                    using Image? image = TextureFormat.DecodeImage(file.Name, file.Bytes, true);

                    if (image is null || image.IsEmpty() || image.GetDataSize() > MaximumBytes - _bytes)
                        continue;

                    Appearance.Compose(image, key.Palette, key.Tint);
                    image.GenerateMipmaps();

                    if (image.GetDataSize() > MaximumBytes - _bytes)
                        continue;

                    var texture = new TextureData(key.Name, image.GetSize(), image.GetFormat(), image.HasMipmaps(), image.GetData());

                    lock (_gate)
                    {
                        if (_closed)
                            return;

                        (_garments ??= []).Add(key, texture);
                        _bytes += texture.Pixels.Length;
                    }
                }
            }
        }

        private bool PreparePattern(PatternKey key)
        {
            WardrobePattern style = key.Style;

            if (style.Id is <= 0 or > Appearance.MaximumPatternId || Assets.Instance.ReadClothingPattern(key.Slot, style.Id, key.Skirt) is not { } file)
                return false;

            using Image? image = TextureFormat.DecodeImage(file.Name, file.Bytes, true);

            if (image is null || (long)image.GetWidth() * image.GetHeight() * RgbaBytes > MaximumBytes - _bytes)
                return false;

            byte[] pixels = Appearance.PatternPixels(image, style.Hue, style.Lightness, false);
            var texture = new TextureData(file.Name, image.GetSize(), Image.Format.Rgba8, false, pixels);

            lock (_gate)
            {
                if (_closed)
                    return false;

                (_patterns ??= []).Add(key, texture);
                _bytes += pixels.Length;
            }

            return true;
        }

        internal Image? OpenPattern(PatternKey key)
        {
            TextureData? texture;

            lock (_gate)
            {
                texture = _patterns?.GetValueOrDefault(key);
            }

            return texture?.Open();
        }

        internal TextureData? Garment(string name, Color tint)
        {
            lock (_gate)
            {
                return _garments?.GetValueOrDefault(new ArchiveTextureKey(ClothingTextures, name, Palette.Garment, tint));
            }
        }

        internal void PrepareBody(XxModel model, ReadOnlySpan<byte> fields, CardModelOverrides? overrides, CancellationToken cancellation)
        {
            // Only resolve the archive layers used by the incoming model. Tinted layers need the live palette.
            foreach (XxMaterial material in model.Materials)
            {
                if (_bytes >= MaximumBytes)
                    return;

                cancellation.ThrowIfCancellationRequested();
                int separator = material.Name.IndexOf("_M_", StringComparison.Ordinal);
                ReadOnlySpan<char> part = material.Name.AsSpan(separator < 0 ? 0 : separator + 3);

                string? name = part switch
                {
                    "tikubi_00" => OriginalSkinTextures.Read(false, overrides).Texture("tikubi_00", 0, fields[OriginalCardFields.NippleType], fields[OriginalCardFields.NippleColor]),
                    "Kmoza_00" => BodyHairName("a00", fields[OriginalCardFields.PubicShape]),
                    "Smoza_00" when material.Texture.StartsWith("AS00_03_00_", StringComparison.OrdinalIgnoreCase) => MosaicStem(fields[CardMosaicOffset]) + "_00.tga",
                    _ => null
                };

                if (string.IsNullOrEmpty(name) || _bodyTextures?.ContainsKey(name) == true || Appearance.ReadTextureFile(MakerTextures, name, overrides) is not { } file)
                    continue;

                if (Decode(file.Name, file.Bytes, MaximumBytes - _bytes) is not { } texture)
                    continue;

                _bodyTextures ??= new Dictionary<string, TextureData>(StringComparer.Ordinal);
                _bodyTextures.Add(name, texture);
                _bytes += texture.Pixels.Length;
            }
        }

        internal TextureData? BodyTexture(string name) => _bodyTextures?.GetValueOrDefault(name);

        internal void Prepare(XxModel model, CancellationToken cancellation)
        {
            foreach (XxMaterial material in model.Materials)
            {
                cancellation.ThrowIfCancellationRequested();
                string name = material.Texture;

                if (string.IsNullOrEmpty(name) || !model.Textures.TryGetValue(name, out byte[]? bytes))
                    continue;

                lock (_gate)
                {
                    if (_closed || _bytes >= MaximumBytes)
                        return;

                    if (_textures.ContainsKey(bytes))
                        continue;
                }

                TextureData? texture = Decode(name, bytes, MaximumBytes - _bytes);
                cancellation.ThrowIfCancellationRequested();

                if (texture is null)
                    continue;

                lock (_gate)
                {
                    if (_closed)
                        return;

                    if (texture.Pixels.Length <= MaximumBytes - _bytes && _textures.TryAdd(bytes, texture))
                        _bytes += texture.Pixels.Length;
                }
            }
        }

        private static TextureData? Decode(string name, byte[] bytes, int remaining)
        {
            var key = EmbeddedTexture.Identify(name, bytes, true);
            WeakReference<TextureData> slot;

            lock (SharedGate)
            {
                if (!Shared.TryGetValue(key, out slot!))
                {
                    if (Shared.Count >= SharedLimit)
                        Shared.Clear();

                    slot = new WeakReference<TextureData>(null!);
                    Shared.Add(key, slot);
                }
            }

            lock (slot)
            {
                if (slot.TryGetTarget(out TextureData? ready))
                    return ready.Pixels.Length <= remaining ? ready : null;

                using Image? image = TextureFormat.DecodeImage(name, bytes, true);

                if (image is null || image.IsEmpty() || image.GetDataSize() > remaining)
                    return null;

                image.FixAlphaEdges();
                image.GenerateMipmaps();

                if (image.GetDataSize() > remaining)
                    return null;

                var texture = new TextureData(name, image.GetSize(), image.GetFormat(), image.HasMipmaps(), image.GetData())
                {
                    Identity = key
                };

                slot.SetTarget(texture);

                return texture;
            }
        }

        internal EmbeddedTexture? Identity(string name, byte[] source)
        {
            lock (_gate)
            {
                if (_textures.TryGetValue(source, out TextureData? texture) && name.Equals(texture.Name, StringComparison.OrdinalIgnoreCase))
                    return texture.Identity with
                    {
                        NormalizeDds = false
                    };

                return null;
            }
        }

        internal Image? Open(string name, byte[] source)
        {
            TextureData? texture;

            lock (_gate)
            {
                if (!_textures.TryGetValue(source, out texture) || !name.Equals(texture.Name, StringComparison.OrdinalIgnoreCase))
                    return null;
            }

            return texture.Open();
        }

        internal void Clear()
        {
            lock (_gate)
            {
                _closed = true;
                _bodyTextures = null;

                if (_skin is not null)
                {
                    foreach (PreparedSkin skin in _skin.Values)
                        skin.Pixels?.Dispose();

                    _skin = null;
                }

                _garments = null;
                _patterns = null;
                _textures.Clear();
            }
        }

        internal sealed record PreparedSkin(string Name, Image? Pixels, int ByteCount)
        {
            internal TextureData? Cached { get; set; }
        }

        internal sealed record TextureData(string Name, Vector2I Size, Image.Format Format, bool Mipmaps, byte[] Pixels)
        {
            internal EmbeddedTexture Identity { get; set; }

            internal void PrepareIdentity()
            {
                if (Identity.Name is null)
                    Identity = EmbeddedTexture.Identify($"{Size.X}/{Size.Y}/{(int)Format}/{Mipmaps}", Pixels, false);
            }

            internal CampusResources.TextureSource CampusKey(Palette palette, Color tint)
            {
                PrepareIdentity();

                return new CampusResources.TextureSource(Name, Identity, palette, tint);
            }

            internal EmbeddedTexture? UploadKey(string resourceName)
            {
                // An uncached garment has no digest. Avoid hashing the full image on the upload path.
                if (Identity.Name is null)
                    return null;

                return Identity with
                {
                    ResourceName = resourceName
                };
            }

            internal Image Open() => Image.CreateFromData(Size.X, Size.Y, Mipmaps, Format, Pixels);
        }
    }
}