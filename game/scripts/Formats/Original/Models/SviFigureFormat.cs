using System.Text;
using Godot;

namespace AAReborn.Formats.Original.Models;

internal static class SviFigureFormat
{
    private const int CarrierVersion = 100;
    private const int MinimumSectionBytes = 20;
    private const int Vector3Bytes = 3 * sizeof(float);
    private const int Vector2Bytes = 2 * sizeof(float);
    private const int MinimumBoneBytes = 72;
    private const int MaximumNameBytes = 1024;

    internal sealed record Section(string Name, int Surface, ushort[] Indices)
    {
        public Vector3[]? Positions
        {
            get; init;
        }
        public Vector3[]? Weights
        {
            get; init;
        }
        public uint[]? BoneIndices
        {
            get; init;
        }
        public XxBone[]? Bones
        {
            get; init;
        }
        public Vector3[]? Normals
        {
            get; init;
        }
        public Vector2[]? Uvs
        {
            get; init;
        }
    }

    internal static IEnumerable<Section> ReadSections(byte[] carrier)
    {
        using var stream = new MemoryStream(carrier, writable: false);
        using var reader = new BinaryReader(stream);
        if (reader.ReadInt32() != CarrierVersion)
            throw new InvalidDataException("Unsupported SVIEX version.");

        int sectionCount = ReadCount(reader, MinimumSectionBytes);
        for (int sectionIndex = 0; sectionIndex < sectionCount; sectionIndex++)
            yield return ReadSection(reader);
    }

    private static Section ReadSection(BinaryReader reader)
    {
        if (reader.ReadInt32() != CarrierVersion)
            throw new InvalidDataException("Unsupported SVI version.");

        string name = ReadName(reader);
        int surface = reader.ReadInt32();
        var indices = ReadArray(reader, sizeof(ushort), input => input.ReadUInt16());
        int mappedVertexCount = indices.Length;
        var positions = ReadFlag(reader) ? ReadArray(reader, mappedVertexCount, Vector3Bytes, ReadVector3) : null;
        Vector3[]? weights = null;
        uint[]? boneIndices = null;
        XxBone[]? bones = null;
        if (ReadFlag(reader))
        {
            weights = ReadArray(reader, mappedVertexCount, Vector3Bytes, ReadVector3);
            boneIndices = ReadArray(reader, mappedVertexCount, sizeof(uint), input => input.ReadUInt32());
            bones = ReadArray(reader, MinimumBoneBytes, ReadBone);
        }

        var normals = ReadFlag(reader) ? ReadArray(reader, mappedVertexCount, Vector3Bytes, ReadVector3) : null;
        var uvs = ReadFlag(reader) ? ReadArray(reader, mappedVertexCount, Vector2Bytes, ReadVector2) : null;
        if (ReadFlag(reader))
            throw new InvalidDataException("Unsupported SVI vertex data.");

        return new Section(name, surface, indices)
        {
            Positions = positions,
            Weights = weights,
            BoneIndices = boneIndices,
            Bones = bones,
            Normals = normals,
            Uvs = uvs
        };
    }

    private static bool ReadFlag(BinaryReader reader)
    {
        byte presenceFlag = reader.ReadByte();
        if (presenceFlag > 1)
            throw new InvalidDataException("Invalid SVI vertex data flag.");

        return presenceFlag != 0;
    }

    private static T[] ReadArray<T>(BinaryReader reader, int elementByteSize, Func<BinaryReader, T> read)
    {
        return ReadArray(reader, reader.ReadInt32(), elementByteSize, read);
    }

    private static T[] ReadArray<T>(BinaryReader reader, int elementCount, int elementByteSize, Func<BinaryReader, T> read)
    {
        CheckCount(reader, elementCount, elementByteSize);
        var elements = new T[elementCount];
        for (int elementIndex = 0; elementIndex < elementCount; elementIndex++)
            elements[elementIndex] = read(reader);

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
            throw new InvalidDataException("Invalid SVI array length.");
    }

    private static string ReadName(BinaryReader reader)
    {
        int nameByteCount = ReadCount(reader, 1);
        if (nameByteCount > MaximumNameBytes)
            throw new InvalidDataException("An SVI name exceeds the supported length.");

        byte[] nameBytes = reader.ReadBytes(nameByteCount);
        for (int byteIndex = 0; byteIndex < nameByteCount; byteIndex++)
            nameBytes[byteIndex] ^= byte.MaxValue;

        return Encoding.ASCII.GetString(nameBytes.AsSpan().TrimEnd((byte)0));
    }

    private static XxBone ReadBone(BinaryReader reader)
    {
        string name = ReadName(reader);
        int vertexBoneSlot = reader.ReadInt32();
        var basisX = ReadMatrixRow(reader);
        var basisY = ReadMatrixRow(reader);
        var basisZ = ReadMatrixRow(reader);
        var origin = ReadMatrixRow(reader);

        return new XxBone(name, new Transform3D(basisX, basisY, basisZ, origin))
        {
            VertexBoneIndex = vertexBoneSlot
        };
    }

    private static Vector3 ReadMatrixRow(BinaryReader reader)
    {
        var vector = ReadVector3(reader);
        reader.ReadSingle();

        return vector;
    }

    private static Vector3 ReadVector3(BinaryReader reader)
    {
        return new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
    }

    private static Vector2 ReadVector2(BinaryReader reader)
    {
        return new(reader.ReadSingle(), reader.ReadSingle());
    }
}
