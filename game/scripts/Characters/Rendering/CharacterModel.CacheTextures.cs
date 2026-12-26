using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Characters.Rendering;

internal static partial class CharacterModel
{
    internal sealed partial class PreparedTextures
    {
        internal sealed class Snapshot
        {
            private readonly List<EmbeddedBinding> _bindings = [];
            private readonly List<KeyValuePair<string, TextureData>> _body = [];
            private readonly List<KeyValuePair<Color, TextureData>> _garments = [];
            private readonly List<KeyValuePair<PatternKey, TextureData>> _patterns = [];
            private readonly List<KeyValuePair<string, TextureData>> _skin = [];

            private Snapshot()
            {
            }

            internal Snapshot(PreparedTextures source, ReadOnlySpan<XxModel> models, bool outfit)
            {
                if (source._textures.Count > 0)
                {
                    var slots = new Dictionary<byte[], int>(source._textures.Count, ReferenceEqualityComparer.Instance);

                    for (var index = 0; index < models.Length; index++)
                    {
                        foreach ((string name, byte[] bytes) in models[index].Textures)
                        {
                            if (!source._textures.TryGetValue(bytes, out TextureData? texture))
                                continue;

                            ref int slot = ref CollectionsMarshal.GetValueRefOrAddDefault(slots, texture.Pixels, out bool exists);

                            if (!exists)
                            {
                                slot = _bindings.Count;
                                ByteCount += texture.Pixels.Length;
                            }

                            _bindings.Add(new EmbeddedBinding(index, name, slot, texture)
                            {
                                Source = bytes
                            });
                        }
                    }
                }

                if (!outfit)
                {
                    if (source._skin is not null)
                        // Reserve the managed copy before GetData allocates it alongside the live image.
                        foreach (PreparedSkin skin in source._skin.Values)
                            ByteCount += skin.Cached?.Pixels.Length ?? 2 * skin.ByteCount;

                    return;
                }

                if (source._bodyTextures is not null)
                    foreach (KeyValuePair<string, TextureData> entry in source._bodyTextures)
                    {
                        _body.Add(entry);
                        ByteCount += entry.Value.Pixels.Length;
                    }

                if (source._garments is not null)
                    foreach ((ArchiveTextureKey key, TextureData texture) in source._garments)
                    {
                        _garments.Add(new KeyValuePair<Color, TextureData>(key.Tint, texture));
                        ByteCount += texture.Pixels.Length;
                    }

                if (source._patterns is not null)
                    foreach (KeyValuePair<PatternKey, TextureData> entry in source._patterns)
                    {
                        _patterns.Add(entry);
                        ByteCount += entry.Value.Pixels.Length;
                    }
            }

            internal long ByteCount { get; private set; }

            internal void Freeze(PreparedTextures source, bool outfit)
            {
                if (outfit)
                {
                    foreach (KeyValuePair<Color, TextureData> entry in _garments)
                        entry.Value.PrepareIdentity();

                    return;
                }

                if (source._skin is null)
                    return;

                _skin.EnsureCapacity(source._skin.Count);

                foreach ((string part, PreparedSkin skin) in source._skin)
                {
                    if (skin.Cached is null)
                    {
                        Image image = skin.Pixels!;
                        skin.Cached = new TextureData(skin.Name, image.GetSize(), image.GetFormat(), image.HasMipmaps(), image.GetData());
                    }

                    skin.Cached.PrepareIdentity();
                    _skin.Add(new KeyValuePair<string, TextureData>(part, skin.Cached));
                }
            }

            internal void Write(BinaryWriter writer)
            {
                writer.Write(_bindings.Count);

                for (var index = 0; index < _bindings.Count; index++)
                {
                    EmbeddedBinding binding = _bindings[index];
                    writer.Write(binding.Model);
                    writer.Write(binding.Name);
                    writer.Write(binding.Slot);

                    if (binding.Slot == index)
                        WriteTexture(binding.Texture);
                }

                writer.Write(_skin.Count);

                foreach ((string part, TextureData texture) in _skin)
                {
                    writer.Write(part);
                    WriteTexture(texture);
                }

                writer.Write(_body.Count);

                foreach ((string name, TextureData texture) in _body)
                {
                    writer.Write(name);
                    WriteTexture(texture);
                }

                writer.Write(_garments.Count);

                foreach ((Color tint, TextureData texture) in _garments)
                {
                    WriteCachedStruct(writer, tint);
                    WriteTexture(texture);
                }

                writer.Write(_patterns.Count);

                foreach ((PatternKey key, TextureData texture) in _patterns)
                {
                    writer.Write(key.Slot);
                    writer.Write(key.Skirt);
                    WriteCachedStruct(writer, key.Style);
                    WriteTexture(texture, false);
                }

                void WriteTexture(TextureData texture, bool includeIdentity = true)
                {
                    writer.Write(texture.Name);

                    if (includeIdentity)
                    {
                        writer.Write(texture.Identity.Name);
                        WriteCachedStruct(writer, texture.Identity.Digest);
                        writer.Write(texture.Identity.NormalizeDds);
                    }

                    WriteCachedStruct(writer, texture.Size);
                    writer.Write((byte)texture.Format);
                    writer.Write(texture.Mipmaps);
                    writer.Write(texture.Pixels.Length);

                    if (texture.Format is >= Image.Format.Dxt1 and <= Image.Format.Astc8X8Hdr or Image.Format.Astc6X6 or Image.Format.Astc6X6Hdr)
                        WriteCacheImage(writer, texture.Pixels);
                    else
                        writer.Write(texture.Pixels);
                }
            }

            internal static Snapshot Read(BinaryReader reader, ReadOnlySpan<XxModel> models)
            {
                var snapshot = new Snapshot();
                int bindingCount = ReadPartCount(reader);
                snapshot._bindings.EnsureCapacity(bindingCount);

                for (var index = 0; index < bindingCount; index++)
                {
                    int model = reader.ReadInt32();
                    string name = reader.ReadString();
                    int slot = reader.ReadInt32();

                    if ((uint)model >= models.Length || (uint)slot > index || !models[model].Textures.TryGetValue(name, out byte[]? bytes))
                        throw new InvalidDataException("Invalid cached texture binding.");

                    TextureData texture = slot == index ? ReadTexture() : snapshot._bindings[slot].Texture;

                    snapshot._bindings.Add(new EmbeddedBinding(model, name, slot, texture)
                    {
                        Source = bytes
                    });
                }

                for (int remaining = ReadPartCount(reader); remaining > 0; remaining--)
                    snapshot._skin.Add(new KeyValuePair<string, TextureData>(reader.ReadString(), ReadTexture()));

                for (int remaining = ReadPartCount(reader); remaining > 0; remaining--)
                    snapshot._body.Add(new KeyValuePair<string, TextureData>(reader.ReadString(), ReadTexture()));

                for (int remaining = ReadPartCount(reader); remaining > 0; remaining--)
                    snapshot._garments.Add(new KeyValuePair<Color, TextureData>(ReadCachedStruct<Color>(reader), ReadTexture()));

                for (int remaining = ReadPartCount(reader); remaining > 0; remaining--)
                {
                    var key = new PatternKey(reader.ReadInt32(), reader.ReadBoolean(), ReadCachedStruct<WardrobePattern>(reader));
                    snapshot._patterns.Add(new KeyValuePair<PatternKey, TextureData>(key, ReadTexture(false)));
                }

                return snapshot;

                TextureData ReadTexture(bool includeIdentity = true)
                {
                    string name = reader.ReadString();
                    EmbeddedTexture identity = includeIdentity ? new EmbeddedTexture(reader.ReadString(), ReadCachedStruct<Vector256<byte>>(reader), reader.ReadBoolean()) : default;
                    Vector2I size = ReadCachedStruct<Vector2I>(reader);
                    var format = (Image.Format)reader.ReadByte();
                    bool mipmaps = reader.ReadBoolean();
                    int length = reader.ReadInt32();

                    if (length <= 0 || length > MaximumBytes - snapshot.ByteCount || size.X <= 0 || size.X > Image.MaxWidth || size.Y <= 0 || size.Y > Image.MaxHeight || format >= Image.Format.Max)
                        throw new InvalidDataException("Invalid cached image dimensions or format.");

                    snapshot.ByteCount += length;
                    byte[] pixels = GC.AllocateUninitializedArray<byte>(length);
                    reader.BaseStream.ReadExactly(pixels);

                    return new TextureData(name, size, format, mipmaps, pixels)
                    {
                        Identity = identity
                    };
                }
            }

            internal void Apply(PreparedTextures target)
            {
                // The base and outfit may have been prepared under different remaining budgets.
                foreach ((string part, TextureData texture) in _skin)
                {
                    if (texture.Pixels.Length > MaximumBytes - target._bytes)
                        continue;

                    (target._skin ??= new Dictionary<string, PreparedSkin>(StringComparer.OrdinalIgnoreCase)).Add(part, new PreparedSkin(texture.Name, null, texture.Pixels.Length)
                    {
                        Cached = texture
                    });

                    target._bytes += texture.Pixels.Length;
                }

                foreach ((string name, TextureData texture) in _body)
                {
                    if (texture.Pixels.Length <= MaximumBytes - target._bytes && (target._bodyTextures ??= new Dictionary<string, TextureData>(StringComparer.Ordinal)).TryAdd(name, texture))
                        target._bytes += texture.Pixels.Length;
                }

                foreach ((Color tint, TextureData texture) in _garments)
                {
                    var key = new ArchiveTextureKey(ClothingTextures, texture.Name, Palette.Garment, tint);

                    if (texture.Pixels.Length <= MaximumBytes - target._bytes && (target._garments ??= []).TryAdd(key, texture))
                        target._bytes += texture.Pixels.Length;
                }

                foreach ((PatternKey key, TextureData texture) in _patterns)
                {
                    if (texture.Pixels.Length <= MaximumBytes - target._bytes && (target._patterns ??= []).TryAdd(key, texture))
                        target._bytes += texture.Pixels.Length;
                }

                for (var index = 0; index < _bindings.Count; index++)
                {
                    EmbeddedBinding binding = _bindings[index];

                    if (binding.Slot != index)
                    {
                        if (target._textures.TryGetValue(_bindings[binding.Slot].Source, out TextureData? shared))
                            target._textures.TryAdd(binding.Source, shared);
                    }
                    else if (binding.Texture.Pixels.Length <= MaximumBytes - target._bytes && target._textures.TryAdd(binding.Source, binding.Texture))
                    {
                        target._bytes += binding.Texture.Pixels.Length;
                    }
                }
            }

            private readonly record struct EmbeddedBinding(int Model, string Name, int Slot, TextureData Texture)
            {
                internal required byte[] Source { get; init; }
            }
        }
    }
}