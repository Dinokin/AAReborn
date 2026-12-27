using System.IO.Hashing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    internal sealed class CampusResources
    {
        internal readonly ConditionalWeakTable<byte[], BpsModel> Physics = new();
        internal readonly ConditionalWeakTable<RosterMember, PreparedEncounterModels> WardrobeSources = new();
        private readonly ConditionalWeakTable<XxVertex[], Geometry> _geometry = new();
        private readonly Buffers<byte> _images = new();
        private readonly Buffers<int> _indices = new();
        private readonly ConditionalWeakTable<byte[], XxModel> _skeletons = new();
        private readonly Dictionary<TextureSource, WeakReference<ImageTexture>> _textures = [];
        private readonly Buffers<XxVertex> _vertices = new();

        internal XxModel StockSkeleton(string name)
        {
            AssetFile? file = ReadModelAsset(Maker, name, null, null);

            if (file is not null && _skeletons.TryGetValue(file.Bytes, out XxModel? shared) && shared.Name == name)
                return shared;

            XxModel skeleton = ParseModelAsset(name, file, null);
            _skeletons.TryAdd(file!.Bytes, skeleton);

            return skeleton;
        }

        // Fit and AAU overrides can edit arrays in place. Share only the final read-only buffers.
        internal void Share(XxModel model)
        {
            foreach ((string name, byte[] bytes) in model.Textures)
                model.Textures[name] = _images.Share(bytes);

            foreach (XxFrame frame in Frames(model.Root))
            {
                for (var index = 0; index < frame.Surfaces.Length; index++)
                {
                    XxSurface surface = frame.Surfaces[index];
                    XxVertex[] vertices = _vertices.Share(surface.Vertices);
                    int[] indices = _indices.Share(surface.Indices);

                    if (vertices != surface.Vertices || indices != surface.Indices)
                        frame.Surfaces[index] = surface with
                        {
                            Vertices = vertices,
                            Indices = indices
                        };
                }
            }
        }

        internal ArrayMesh? Find(XxSurface surface, Dictionary<int, int> slots, int fallback)
        {
            if (surface.Disabled || surface.MaterialIndex < 0 || !_geometry.TryGetValue(surface.Vertices, out Geometry? geometry) || geometry.Indices != surface.Indices || geometry.Fallback != fallback || !SameSkinSlots(slots, geometry.Slots))
                return null;

            return geometry.Mesh;
        }

        internal ArrayMesh Store(XxSurface surface, Dictionary<int, int> slots, int fallback, ArrayMesh mesh)
        {
            // Another worker may have finished the same surface during the upload.
            if (_geometry.TryAdd(surface.Vertices, new Geometry(surface.Indices, slots, fallback, mesh)) || Find(surface, slots, fallback) is not { } shared)
                return mesh;

            mesh.Dispose();

            return shared;
        }

        internal ImageTexture? Find(TextureSource source)
        {
            lock (_textures)
            {
                if (_textures.TryGetValue(source, out WeakReference<ImageTexture>? entry) && entry.TryGetTarget(out ImageTexture? texture) && GodotObject.IsInstanceValid(texture))
                    return texture;
            }

            return null;
        }

        internal ImageTexture Store(TextureSource source, ImageTexture texture)
        {
            lock (_textures)
            {
                if (_textures.TryGetValue(source, out WeakReference<ImageTexture>? entry) && entry.TryGetTarget(out ImageTexture? shared) && GodotObject.IsInstanceValid(shared))
                {
                    texture.Dispose();

                    return shared;
                }

                _textures[source] = new WeakReference<ImageTexture>(texture);
            }

            return texture;
        }

        internal readonly record struct TextureSource(string Name, EmbeddedTexture Source, Palette Palette, Color Tint)
        {
            internal EmbeddedTexture? TanMask { get; init; }
            internal uint TanColor { get; init; }
            internal float Opacity { get; init; }
            internal bool ComposedSkin { get; init; }
        }

        private sealed record Geometry(int[] Indices, Dictionary<int, int> Slots, int Fallback, ArrayMesh Mesh);

        private sealed class Buffers<T> where T : unmanaged
        {
            private const int MinimumBytes = 1024;
            private readonly Dictionary<ulong, WeakReference<T[]>> _buffers = [];

            internal T[] Share(T[] source)
            {
                Span<byte> bytes = MemoryMarshal.AsBytes(source.AsSpan());

                if (bytes.Length < MinimumBytes)
                    return source;

                ulong hash = XxHash3.HashToUInt64(bytes);
                T[]? shared;

                lock (_buffers)
                {
                    ref WeakReference<T[]>? entry = ref CollectionsMarshal.GetValueRefOrAddDefault(_buffers, hash, out _);

                    if (entry is null)
                    {
                        entry = new WeakReference<T[]>(source);

                        return source;
                    }

                    if (!entry.TryGetTarget(out shared))
                    {
                        entry.SetTarget(source);

                        return source;
                    }
                }

                return bytes.SequenceEqual(MemoryMarshal.AsBytes(shared.AsSpan())) ? shared : source;
            }
        }
    }
}