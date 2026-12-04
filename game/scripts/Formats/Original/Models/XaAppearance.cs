using System.Text;
using Godot;

namespace AAReborn.Formats.Original.Models;

internal static class XaAppearance
{
    private const int MaximumNameBytes = 4096;
    private const int VectorBytes = 3 * sizeof(float);
    internal readonly record struct MorphIndices(ushort[] Mesh, ushort[] Morph)
    {
        internal byte Surface { get; init; }
    }
    internal readonly record struct MorphKey(long DataOffset, int VertexCount);
    internal readonly record struct BoneKey(Quaternion Rotation, Vector3 Position, Vector3 Scale);

    internal sealed record MorphTrack(string Mesh, string IndexSetName, Dictionary<int, string> References, int Mode)
    {
        internal required Dictionary<string, MorphIndices> Sets
        {
            get; init;
        }
        internal required Dictionary<string, MorphKey> Keys
        {
            get; init;
        }
    }

    internal static IEnumerable<MorphTrack> ReadMorphTracks(BinaryReader reader)
    {
        if (reader.ReadByte() == 0)
        {
            yield break;
        }

        var sets = new Dictionary<string, MorphIndices>(StringComparer.Ordinal);
        var keys = new Dictionary<string, MorphKey>(StringComparer.Ordinal);
        for (int remainingIndexSets = ReadCount(reader, 9); remainingIndexSets > 0; remainingIndexSets--)
        {
            byte surface = reader.ReadByte();
            int indexCount = ReadCount(reader, 4);
            var mesh = new ushort[indexCount];
            var morph = new ushort[indexCount];
            for (int j = 0; j < indexCount; j++)
            {
                mesh[j] = reader.ReadUInt16();
            }

            for (int j = 0; j < indexCount; j++)
            {
                morph[j] = reader.ReadUInt16();
            }
            string declaredIndexSetName = ReadName(reader);
            var indices = new MorphIndices(mesh, morph) { Surface = surface };
            sets.TryAdd(declaredIndexSetName, indices);
        }
        for (int remainingMorphKeys = ReadCount(reader, 8); remainingMorphKeys > 0; remainingMorphKeys--)
        {
            int vertexCount = ReadCount(reader, 24);
            var morphKey = new MorphKey(reader.BaseStream.Position, vertexCount);
            int morphPayloadBytes = 24 * vertexCount;
            Skip(reader, morphPayloadBytes);
            string declaredMorphKeyName = ReadName(reader);
            keys.TryAdd(declaredMorphKeyName, morphKey);
        }
        for (int remainingMorphTracks = ReadCount(reader, 16); remainingMorphTracks > 0; remainingMorphTracks--)
        {
            string mesh = ReadName(reader);
            string indexSetName = ReadName(reader);
            var references = new Dictionary<int, string>();
            for (int remainingReferences = ReadCount(reader, 10); remainingReferences > 0; remainingReferences--)
            {
                reader.ReadByte();
                int frame = reader.ReadInt32();
                reader.ReadByte();
                string referencedMorphName = ReadName(reader);
                references.TryAdd(frame, referencedMorphName);
            }
            int mode = reader.ReadInt32();
            long cursor = reader.BaseStream.Position;
            yield return new(mesh, indexSetName, references, mode)
            {
                Sets = sets,
                Keys = keys
            };
            reader.BaseStream.Position = cursor;
        }
    }

    internal static Vector3 ReadMorphVector(BinaryReader reader, MorphKey key, int index, bool normal)
    {
        reader.BaseStream.Position = key.DataOffset + (index + (normal ? key.VertexCount : 0)) * VectorBytes;

        return ReadVector(reader);
    }

    internal static BinaryReader? Open(byte[] bytes)
    {
        if (bytes.Length < 10 || bytes[0] is < 1 or > 3 || bytes[1] != 0 || bytes[2] != 0 || bytes[3] != 0)
        {
            return null;
        }

        var stream = new MemoryStream(bytes, writable: false);
        var reader = new BinaryReader(stream);
        reader.BaseStream.Position = 5;
        if (reader.ReadByte() != 0)
        {
            for (int remainingNamedRecords = ReadCount(reader, 8); remainingNamedRecords > 0; remainingNamedRecords--)
            {
                Skip(reader, ReadNameLength(reader));
                int recordPayloadBytes = 72 * ReadCount(reader, 72);
                Skip(reader, recordPayloadBytes);
            }
        }

        if (reader.ReadByte() != 0)
        {
            for (int remainingBlockRecords = ReadCount(reader, 25); remainingBlockRecords > 0; remainingBlockRecords--)
            {
                Skip(reader, 4);
                Skip(reader, ReadNameLength(reader));
                Skip(reader, 8);
                int blocks = ReadCount(reader, 5);
                int blockPayloadBytes = 5 + 5 * blocks;
                Skip(reader, blockPayloadBytes);
            }
        }

        return reader;
    }

    internal static int? ReadVersion3ClipTableOffset(byte[] bytes)
    {
        using var reader = Open(bytes);
        if (reader is null || bytes[0] != 3)
            return null;

        // The reader advances over the morph section as the tracks are enumerated.
        foreach (var _ in ReadMorphTracks(reader))
        {
        }

        return ReadAnimationHeader(reader, 3) ? (int)reader.BaseStream.Position : null;
    }

    private static bool ReadAnimationHeader(BinaryReader reader, int version)
    {
        if (version >= 2 && reader.ReadByte() != 0)
        {
            for (int remainingExtensionBlocks = ReadCount(reader, 4); remainingExtensionBlocks > 0; remainingExtensionBlocks--)
            {
                int extensionPayloadBytes = ReadCount(reader, 172) * 172;
                Skip(reader, extensionPayloadBytes);
            }
        }

        return reader.ReadByte() != 0;
    }

    internal static Dictionary<string, Dictionary<int, BoneKey>> ReadTracks(BinaryReader reader, Func<string, bool> includesName)
    {
        var tracks = new Dictionary<string, Dictionary<int, BoneKey>>(StringComparer.Ordinal);
        long resumeOffset = reader.BaseStream.Position;
        reader.BaseStream.Position = 0;
        int version = reader.ReadByte();
        reader.BaseStream.Position = resumeOffset;
        if (!ReadAnimationHeader(reader, version))
        {
            return tracks;
        }
        int versionedTableBytes = (version == 3 ? 1024 : 512) * 108;
        Skip(reader, versionedTableBytes);
        for (int remainingTracks = ReadCount(reader, 12); remainingTracks > 0; remainingTracks--)
        {
            string name = ReadName(reader);
            int keyCount = ReadCount(reader, 52);
            Skip(reader, 4);
            if (!includesName(name) || tracks.ContainsKey(name))
            {
                int skippedTrackBytes = keyCount * 52;
                Skip(reader, skippedTrackBytes);
                continue;
            }
            var track = new Dictionary<int, BoneKey>();
            for (int keyIndex = 0; keyIndex < keyCount; keyIndex++)
            {
                int keyCoordinate = reader.ReadInt32();
                float rotationX = reader.ReadSingle();
                float rotationY = reader.ReadSingle();
                float rotationZ = reader.ReadSingle();
                float rotationW = reader.ReadSingle();
                var rotation = new Quaternion(
                    rotationX,
                    rotationY,
                    rotationZ,
                    rotationW);
                Skip(reader, 8);
                Quaternion normalizedRotation = rotation.Normalized();
                Vector3 localPosition = ReadVector(reader);
                Vector3 localScale = ReadVector(reader);
                var boneKey = new BoneKey(normalizedRotation, localPosition, localScale);
                track.TryAdd(keyCoordinate, boneKey);
            }
            tracks.Add(name, track);
        }

        return tracks;
    }

    private static Vector3 ReadVector(BinaryReader reader)
    {
        float x = reader.ReadSingle();
        float y = reader.ReadSingle();
        float z = reader.ReadSingle();

        return new(x, y, z);
    }

    private static string ReadName(BinaryReader reader)
    {
        int nameByteCount = ReadNameLength(reader);
        byte[] nameBytes = reader.ReadBytes(nameByteCount);
        for (int i = 0; i < nameByteCount; i++)
        {
            nameBytes[i] ^= byte.MaxValue;
        }

        return Encoding.ASCII.GetString(nameBytes.AsSpan().TrimEnd((byte)0));
    }

    private static int ReadNameLength(BinaryReader reader)
    {
        int nameByteCount = ReadCount(reader, 1);
        return nameByteCount <= MaximumNameBytes ? nameByteCount : throw new InvalidDataException("The character animation name is too long.");
    }

    private static int ReadCount(BinaryReader reader, int minimumItemBytes)
    {
        int count = reader.ReadInt32();
        if (count < 0 || count > (reader.BaseStream.Length - reader.BaseStream.Position) / minimumItemBytes)
        {
            throw new InvalidDataException("Invalid character animation count.");
        }

        return count;
    }

    private static void Skip(BinaryReader reader, int byteCount)
    {
        if (byteCount > reader.BaseStream.Length - reader.BaseStream.Position)
        {
            throw new EndOfStreamException();
        }

        reader.BaseStream.Position += byteCount;
    }
}
