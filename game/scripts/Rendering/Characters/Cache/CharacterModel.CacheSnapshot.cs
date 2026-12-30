using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    private static XxModel? ReadOptionalModel(BinaryReader reader) => reader.ReadBoolean() ? ReadCachedModel(reader) : null;

    private static void WriteOptionalModel(BinaryWriter writer, XxModel? model)
    {
        writer.Write(model is not null);

        if (model is not null)
            WriteCachedModel(writer, model);
    }

    private sealed record CachedBase(XxModel Skeleton, XxModel Legs, XxModel Face, PreparedFace Morph)
    {
        internal XxModel? Tongue { get; init; }
        internal XxModel? Glasses { get; init; }
        internal BpsModel? Colliders { get; init; }
        internal byte[]? Chest { get; init; }
        internal required Dictionary<HairKey, HairPart?> Hair { get; init; }

        internal void Write(BinaryWriter writer)
        {
            WriteCachedModel(writer, Skeleton);
            WriteCachedModel(writer, Legs);
            WriteCachedModel(writer, Face);
            WriteCachedFace(writer, Morph);
            WriteOptionalModel(writer, Tongue);
            WriteOptionalModel(writer, Glasses);
            WriteCachedPhysics(writer, Colliders);
            WriteOptionalBytes(writer, Chest);
            writer.Write(Hair.Count);

            foreach ((HairKey key, HairPart? part) in Hair)
            {
                writer.Write(key.Part);
                writer.Write(key.Slot);
                writer.Write(key.Flip);
                writer.Write(part.HasValue);

                if (part is not { } hair)
                    continue;

                WriteCachedModel(writer, hair.Model);
                WriteOptionalBytes(writer, hair.Motion);
                WriteCachedPhysics(writer, hair.Physics);
            }
        }

        internal static CachedBase Read(BinaryReader reader) => new(ReadCachedModel(reader), ReadCachedModel(reader), ReadCachedModel(reader), ReadCachedFace(reader))
        {
            Tongue = ReadOptionalModel(reader),
            Glasses = ReadOptionalModel(reader),
            Colliders = ReadCachedPhysics(reader),
            Chest = ReadOptionalBytes(reader),
            Hair = ReadHairParts(reader)
        };

        private static Dictionary<HairKey, HairPart?> ReadHairParts(BinaryReader reader)
        {
            int count = ReadPartCount(reader);
            var parts = new Dictionary<HairKey, HairPart?>(count);

            for (var index = 0; index < count; index++)
            {
                var key = new HairKey(reader.ReadInt32(), reader.ReadInt32(), reader.ReadByte());
                parts.Add(key, reader.ReadBoolean() ? new HairPart(ReadCachedModel(reader), ReadOptionalBytes(reader), ReadCachedPhysics(reader)) : null);
            }

            return parts;
        }

        private static void WriteOptionalBytes(BinaryWriter writer, byte[]? bytes)
        {
            writer.Write(bytes is not null);

            if (bytes is not null)
                WriteCachedArray(writer, bytes);
        }

        private static byte[]? ReadOptionalBytes(BinaryReader reader) => reader.ReadBoolean() ? ReadCachedArray<byte>(reader) : null;
    }

    private sealed class CharacterSnapshot
    {
        internal readonly Dictionary<XxModel, Dictionary<XxFrame, PreparedFrame>> Meshes = new(ReferenceEqualityComparer.Instance);
        internal PreparedTextures.Snapshot Textures = null!;

        private List<XxModel>? _models;
        internal CachedBase? Appearance { get; init; }
        internal PreparedBody? Body { get; init; }
        internal XxModel? Skirt { get; init; }
        private ReadOnlySpan<XxModel> Models => CollectionsMarshal.AsSpan(_models ??= CollectModels());

        private List<XxModel> CollectModels()
        {
            if (Appearance is not { } appearance)
                return Skirt is null
                    ? [Body!.Model]
                    :
                    [
                        Body!.Model,
                        Skirt
                    ];

            var models = new List<XxModel>(5 + appearance.Hair.Count)
            {
                appearance.Skeleton,
                appearance.Legs,
                appearance.Face
            };

            if (appearance.Tongue is not null)
                models.Add(appearance.Tongue);

            if (appearance.Glasses is not null)
                models.Add(appearance.Glasses);

            foreach (HairPart? part in appearance.Hair.Values)
            {
                if (part is { } hair)
                    models.Add(hair.Model);
            }

            return models;
        }

        private XxFrame Root(XxModel model) => ReferenceEquals(model, Appearance?.Face) ? Appearance.Morph.Root : model.Root;

        internal void Write(BinaryWriter writer)
        {
            if (Appearance is not null)
            {
                Appearance.Write(writer);
            }
            else
            {
                writer.Write(Body!.Source.Slot);
                writer.Write(Body.Source.Name);
                WriteCachedModel(writer, Body.Model);
                WriteOptionalModel(writer, Skirt);
            }

            // Stable model, frame and surface order replaces the renderer's reference keys.
            foreach (XxModel model in Models)
            {
                if (!Meshes.TryGetValue(model, out Dictionary<XxFrame, PreparedFrame>? frames))
                {
                    writer.Write(false);

                    continue;
                }

                writer.Write(true);

                foreach (XxFrame frame in Frames(Root(model)))
                {
                    writer.Write(frames.TryGetValue(frame, out PreparedFrame? prepared));

                    if (prepared is null)
                        continue;

                    writer.Write(prepared.Slots.Count);

                    foreach ((int bone, int slot) in prepared.Slots)
                    {
                        writer.Write(bone);
                        writer.Write(slot);
                    }

                    foreach (XxSurface surface in frame.Surfaces)
                    {
                        bool present = prepared.Surfaces.TryGetValue(surface.Vertices, out SurfaceArrays channels);
                        writer.Write(present);

                        if (present)
                            WriteCachedSurfaces(writer, channels);
                    }
                }
            }

            Textures.Write(writer);
        }

        internal static CharacterSnapshot Read(BinaryReader reader, BodyModelKey? body, CampusResources? resources)
        {
            CharacterSnapshot snapshot;

            if (body is { } key)
            {
                var source = new BodyAsset(reader.ReadInt32(), reader.ReadString(), null);

                snapshot = new CharacterSnapshot
                {
                    Body = new PreparedBody(key, source, ReadCachedModel(reader)),
                    Skirt = ReadOptionalModel(reader)
                };
            }
            else
            {
                snapshot = new CharacterSnapshot
                {
                    Appearance = CachedBase.Read(reader)
                };
            }

            ReadOnlySpan<XxModel> models = snapshot.Models;

            foreach (XxModel model in models)
            {
                resources?.Share(model);

                if (!reader.ReadBoolean())
                    continue;

                var frames = new Dictionary<XxFrame, PreparedFrame>(ReferenceEqualityComparer.Instance);
                snapshot.Meshes.Add(model, frames);

                foreach (XxFrame frame in Frames(snapshot.Root(model)))
                {
                    if (!reader.ReadBoolean())
                        continue;

                    int count = ReadPartCount(reader);
                    var slots = new Dictionary<int, int>(count);

                    for (var index = 0; index < count; index++)
                        slots.Add(reader.ReadInt32(), reader.ReadInt32());

                    var surfaces = new Dictionary<XxVertex[], SurfaceArrays>(frame.Surfaces.Length, ReferenceEqualityComparer.Instance);

                    foreach (XxSurface surface in frame.Surfaces)
                    {
                        if (!reader.ReadBoolean())
                            continue;

                        SurfaceArrays channels = ReadCachedSurfaces(reader);

                        if (channels.Positions.Length != surface.Vertices.Length)
                            throw new InvalidDataException("Mismatched prepared mesh.");

                        surfaces.TryAdd(surface.Vertices, channels);
                    }

                    frames.Add(frame, new PreparedFrame(slots, surfaces));
                }
            }

            snapshot.Textures = PreparedTextures.Snapshot.Read(reader, models);

            return snapshot;
        }

        internal static CharacterSnapshot Capture(PreparedEncounterModels source, bool outfit)
        {
            if (outfit)
                return new CharacterSnapshot
                {
                    Body = source.Body,
                    Skirt = source.Skirt
                };

            PreparedFace morph = source.MorphedFace!;

            // The writer only needs the original XA bytes. Compiled tracks can outlive the actor in the queue.
            if (morph.Animation is not null)
                morph = morph with
                {
                    Animation = null,
                    Pose = morph.Pose with
                    {
                        Motion = null
                    }
                };

            return new CharacterSnapshot
            {
                Appearance = new CachedBase(source.Skeleton, source.Legs, source.Face, morph)
                {
                    Tongue = source.Tongue,
                    Glasses = source.Glasses,
                    Colliders = source.Colliders,
                    Chest = source.ChestPreset,
                    Hair = source.Hair
                }
            };
        }

        internal long CaptureBuffers(PreparedEncounterModels source)
        {
            // Account for retained arrays even when the live actor currently shares them.
            const int FrameAllowance = 512;
            const int PartAllowance = 64 * 1024;
            const int PhysicsRecordAllowance = 512;
            Textures = new PreparedTextures.Snapshot(source.Textures, Models, Body is not null);
            long bytes = PartAllowance + Textures.ByteCount;

            foreach (XxModel model in Models)
            {
                foreach (byte[] texture in model.Textures.Values)
                    bytes += texture.Length;

                bytes += GeometryBytes(model.Root);

                if (source.Meshes(model) is not { } frames)
                    continue;

                Meshes.Add(model, frames);

                foreach (PreparedFrame frame in frames.Values)
                {
                    foreach (SurfaceArrays channels in frame.Surfaces.Values)
                        bytes += (long)(channels.Positions.Length + channels.Normals.Length + channels.ClosedPositions.Length + channels.ClosedNormals.Length) * Unsafe.SizeOf<Vector3>() + (long)channels.Uvs.Length * Unsafe.SizeOf<Vector2>() + (long)(channels.SkinIndices.Length + channels.SkinWeights.Length) * sizeof(int);
                }
            }

            if (Appearance is { } appearance)
            {
                bytes += GeometryBytes(appearance.Morph.Root) + (appearance.Morph.Expression?.Length ?? 0) + (appearance.Chest?.Length ?? 0);

                foreach (XxVertex[] blink in appearance.Morph.Pose.Blink.Values)
                    bytes += (long)blink.Length * Unsafe.SizeOf<XxVertex>();

                bytes += PhysicsBytes(appearance.Colliders);

                foreach (HairPart? hair in appearance.Hair.Values)
                    bytes += (hair?.Motion?.Length ?? 0) + PhysicsBytes(hair?.Physics);
            }

            return bytes;

            static long PhysicsBytes(BpsModel? physics) => physics is null ? 0 : (long)(physics.Bodies.Length + physics.Joints.Length) * PhysicsRecordAllowance;

            static long GeometryBytes(XxFrame frame)
            {
                long length = FrameAllowance;

                foreach (XxSurface surface in frame.Surfaces)
                    length += (long)surface.Vertices.Length * Unsafe.SizeOf<XxVertex>() + (long)surface.Indices.Length * sizeof(int);

                foreach (XxFrame child in frame.Children)
                    length += GeometryBytes(child);

                return length;
            }
        }
    }
}