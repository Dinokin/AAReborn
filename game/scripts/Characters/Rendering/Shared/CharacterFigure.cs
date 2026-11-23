using System.Text;
using Godot;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Characters.Rendering.Shared;

internal static class CharacterFigure
{
    private const int CarrierVersion = 100;
    private const int MinimumSectionBytes = 20;
    private const int Vector3Bytes = 3 * sizeof(float);
    private const int Vector2Bytes = 2 * sizeof(float);
    private const int MinimumBoneBytes = 72;
    private const int MaximumNameBytes = 1024;
    private const int ChestSizeMidpoint = 50;
    private const float ChestHalfReciprocal = 0.02f;
    private sealed record Section(
        string Name,
        int Surface,
        ushort[] Indices,
        Vector3[]? Positions,
        Vector3[]? Weights,
        uint[]? BoneIndices,
        XxBone[]? Bones,
        Vector3[]? Normals,
        Vector2[]? Uvs);

    public static XxModel Apply(XxModel model, byte[]? carrier, CardModelOverrides? overrides = null)
    {
        if (carrier is null)
        {
            return model;
        }

        var frames = new Dictionary<string, XxFrame>(StringComparer.Ordinal);
        var bindings = new Dictionary<XxFrame, XxBone[]>(ReferenceEqualityComparer.Instance);
        Register(model.Root);
        foreach (var section in ReadSections(carrier))
        {
            if (!frames.TryGetValue(section.Name, out var frame) || Vertices(frame, section) is not { } vertices)
            {
                continue;
            }

            for (int sectionVertexIndex = 0; sectionVertexIndex < section.Indices.Length; sectionVertexIndex++)
            {
                int meshVertexIndex = section.Indices[sectionVertexIndex];
                var vertex = vertices[meshVertexIndex];
                vertices[meshVertexIndex] = vertex with
                {
                    Position = section.Positions?[sectionVertexIndex] ?? vertex.Position,
                    Normal = section.Normals?[sectionVertexIndex] ?? vertex.Normal,
                    Uv = section.Uvs?[sectionVertexIndex] ?? vertex.Uv,
                    Weights = section.Weights?[sectionVertexIndex] ?? vertex.Weights,
                    BoneIndices = section.BoneIndices?[sectionVertexIndex] ?? vertex.BoneIndices,
                };
            }
            if (section.Bones is not null)
            {
                bindings[frame] = overrides?.ApplyBoneTransforms(section.Bones, model.Name) ?? section.Bones;
            }
        }

        return model with
        {
            Root = Rebind(model.Root)
        };

        void Register(XxFrame frame)
        {
            frames.TryAdd(frame.Name, frame);
            foreach (var childFrame in frame.Children)
            {
                Register(childFrame);
            }
        }

        XxFrame Rebind(XxFrame frame)
        {
            var rebound = frame with
            {
                Bones = bindings.GetValueOrDefault(frame, frame.Bones),
                Children = Array.ConvertAll(
                    frame.Children,
                    Rebind),
            };
            if (AauSliderTransform.ForFrame(frame) is { } slider)
                AauSliderTransform.BindFrame(rebound, slider);

            return rebound;
        }
    }

    public static void ApplyChestSurface(
        XxModel model,
        byte[]? small,
        byte[]? large,
        int chestSize,
        bool blendNormals = true)
    {
        if (large is null || (chestSize <= ChestSizeMidpoint && small is null))
        {
            return;
        }

        var upper = new Dictionary<(string, int), Section>();
        foreach (var section in ReadSections(large))
        {
            var sectionKey = (section.Name, section.Surface);
            upper.TryAdd(sectionKey, section);
        }

        var lower = chestSize <= ChestSizeMidpoint ? ReadSections(small!) : upper.Values;
        float chestInterpolationWeight = chestSize <= ChestSizeMidpoint ? chestSize * ChestHalfReciprocal : 1;
        var frames = new Dictionary<string, XxFrame>(StringComparer.Ordinal);
        Register(model.Root);
        foreach (var from in lower)
        {
            var sectionKey = (from.Name, from.Surface);
            if (!upper.TryGetValue(sectionKey, out var to) ||
                !from.Indices.AsSpan().SequenceEqual(to.Indices) ||
                !frames.TryGetValue(from.Name, out var frame) || Vertices(frame, from) is not { } vertices)
            {
                continue;
            }

            for (int sectionVertexIndex = 0; sectionVertexIndex < from.Indices.Length; sectionVertexIndex++)
            {
                int meshVertexIndex = from.Indices[sectionVertexIndex];
                var vertex = vertices[meshVertexIndex];
                vertices[meshVertexIndex] = vertex with
                {
                    Normal = blendNormals && from.Normals is not null && to.Normals is not null
                        ? from.Normals[sectionVertexIndex].Lerp(to.Normals[sectionVertexIndex], chestInterpolationWeight) : vertex.Normal,
                    Uv = from.Uvs is not null && to.Uvs is not null
                        ? from.Uvs[sectionVertexIndex].Lerp(to.Uvs[sectionVertexIndex], chestInterpolationWeight) : vertex.Uv,
                };
            }
        }

        void Register(XxFrame frame)
        {
            frames.TryAdd(frame.Name, frame);
            foreach (var childFrame in frame.Children)
            {
                Register(childFrame);
            }
        }
    }

    private static XxVertex[]? Vertices(XxFrame frame, Section section)
    {
        // Card overrides can change a surface's topology.
        if ((uint)section.Surface >= frame.Surfaces.Length)
        {
            return null;
        }

        var vertices = frame.Surfaces[section.Surface].Vertices;

        return section.Indices.Length == vertices.Length && section.Indices.All(
            meshVertexIndex => meshVertexIndex < vertices.Length)
            ? vertices : null;
    }

    private static IEnumerable<Section> ReadSections(byte[] carrier)
    {
        using var stream = new MemoryStream(carrier, writable: false);
        using var reader = new BinaryReader(stream);
        if (reader.ReadInt32() != CarrierVersion)
        {
            throw new InvalidDataException("Unsupported SVIEX version.");
        }

        int sectionCount = ReadCount(reader, MinimumSectionBytes);
        for (int sectionIndex = 0; sectionIndex < sectionCount; sectionIndex++)
        {
            if (reader.ReadInt32() != CarrierVersion)
            {
                throw new InvalidDataException("Unsupported SVI version.");
            }

            string name = ReadName(reader);
            int surface = reader.ReadInt32();
            var indices = ReadArray(
                reader,
                sizeof(ushort),
                input => input.ReadUInt16());
            int mappedVertexCount = indices.Length;
            var positions = ReadFlag(reader) ? ReadArray(
                reader,
                mappedVertexCount,
                Vector3Bytes,
                ReadVector) : null;
            Vector3[]? weights = null;
            uint[]? boneIndices = null;
            XxBone[]? bones = null;
            if (ReadFlag(reader))
            {
                weights = ReadArray(
                    reader,
                    mappedVertexCount,
                    Vector3Bytes,
                    ReadVector);
                boneIndices = ReadArray(
                    reader,
                    mappedVertexCount,
                    sizeof(uint),
                    input => input.ReadUInt32());
                bones = ReadArray(
                    reader,
                    MinimumBoneBytes,
                    ReadBone);
            }
            var normals = ReadFlag(reader) ? ReadArray(
                reader,
                mappedVertexCount,
                Vector3Bytes,
                ReadVector) : null;
            var uvs = ReadFlag(reader) ? ReadArray(
                reader,
                mappedVertexCount,
                Vector2Bytes,
                input =>
                {
                    float u = input.ReadSingle();
                    float v = input.ReadSingle();

                    return new Vector2(u, v);
                }) : null;
            if (ReadFlag(reader))
            {
                throw new InvalidDataException("Unsupported SVI vertex data.");
            }

            yield return new Section(
                name,
                surface,
                indices,
                positions,
                weights,
                boneIndices,
                bones,
                normals,
                uvs);
        }
    }

    private static bool ReadFlag(BinaryReader reader)
    {
        byte presenceFlag = reader.ReadByte();
        if (presenceFlag > 1)
        {
            throw new InvalidDataException("Invalid SVI vertex data flag.");
        }

        return presenceFlag != 0;
    }

    private static T[] ReadArray<T>(BinaryReader reader, int elementByteSize, Func<BinaryReader, T> read)
    {
        global::System.IO.BinaryReader arrayReader = reader;
        int elementCount = ReadCount(reader, elementByteSize);

        return ReadArray(
            arrayReader,
            elementCount,
            elementByteSize,
            read);
    }

    private static T[] ReadArray<T>(
        BinaryReader reader,
        int elementCount,
        int elementByteSize,
        Func<BinaryReader, T> read)
    {
        CheckCount(reader, elementCount, elementByteSize);
        var elements = new T[elementCount];
        for (int elementIndex = 0; elementIndex < elementCount; elementIndex++)
        {
            elements[elementIndex] = read(reader);
        }

        return elements;
    }

    private static int ReadCount(BinaryReader reader, int elementByteSize)
    {
        int elementCount = reader.ReadInt32();
        CheckCount(reader, elementCount, elementByteSize);

        return elementCount;
    }

    private static void CheckCount(BinaryReader reader, int elementCount, int elementByteSize)
    {
        if (elementCount < 0 || elementCount > (reader.BaseStream.Length - reader.BaseStream.Position) / elementByteSize)
        {
            throw new InvalidDataException("Invalid SVI array length.");
        }
    }

    private static string ReadName(BinaryReader reader)
    {
        int nameByteCount = ReadCount(reader, 1);
        if (nameByteCount > MaximumNameBytes)
        {
            throw new InvalidDataException("An SVI name exceeds the supported length.");
        }

        byte[] nameBytes = reader.ReadBytes(nameByteCount);
        for (int byteIndex = 0; byteIndex < nameByteCount; byteIndex++)
        {
            nameBytes[byteIndex] ^= byte.MaxValue;
        }

        return Encoding.ASCII.GetString(nameBytes).TrimEnd('\0');
    }

    private static XxBone ReadBone(BinaryReader reader)
    {
        string name = ReadName(reader);
        int vertexBoneSlot = reader.ReadInt32();
        var basisX = ReadMatrixRow(reader);
        var basisY = ReadMatrixRow(reader);
        var basisZ = ReadMatrixRow(reader);
        var origin = ReadMatrixRow(reader);

        var transform = new Transform3D(
            basisX,
            basisY,
            basisZ,
            origin);

        return new XxBone(name, transform)
        {
            VertexBoneIndex = vertexBoneSlot
        };
    }

    private static Vector3 ReadMatrixRow(BinaryReader reader)
    {
        var vector = ReadVector(reader);
        reader.ReadSingle();

        return vector;
    }

    private static Vector3 ReadVector(BinaryReader reader)
    {
        float x = reader.ReadSingle();
        float y = reader.ReadSingle();
        float z = reader.ReadSingle();

        return new(x, y, z);
    }
}
