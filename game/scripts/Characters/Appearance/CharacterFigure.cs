using System.Text;
using Godot;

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

            for (int j = 0; j < section.Indices.Length; j++)
            {
                int index = section.Indices[j];
                var vertex = vertices[index];
                vertices[index] = vertex with
                {
                    Position = section.Positions?[j] ?? vertex.Position,
                    Normal = section.Normals?[j] ?? vertex.Normal,
                    Uv = section.Uvs?[j] ?? vertex.Uv,
                    Weights = section.Weights?[j] ?? vertex.Weights,
                    BoneIndices = section.BoneIndices?[j] ?? vertex.BoneIndices,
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
            foreach (var child in frame.Children)
            {
                Register(child);
            }
        }

        XxFrame Rebind(XxFrame frame)
        {
            return frame with
            {
                Bones = bindings.GetValueOrDefault(frame, frame.Bones),
                Children = Array.ConvertAll(
                    frame.Children,
                    Rebind),
            };
        }
    }

    public static void ApplyChestSurface(
        XxModel model,
        byte[]? small,
        byte[]? large,
        int size,
        bool blendNormals = true)
    {
        if (large is null || (size <= ChestSizeMidpoint && small is null))
        {
            return;
        }

        var upper = new Dictionary<(string, int), Section>();
        foreach (var section in ReadSections(large))
        {
            var key = (section.Name, section.Surface);
            upper.TryAdd(key, section);
        }

        var lower = size <= ChestSizeMidpoint ? ReadSections(small!) : upper.Values;
        float weight = size <= ChestSizeMidpoint ? size * ChestHalfReciprocal : 1;
        var frames = new Dictionary<string, XxFrame>(StringComparer.Ordinal);
        Register(model.Root);
        foreach (var from in lower)
        {
            var key = (from.Name, from.Surface);
            if (!upper.TryGetValue(key, out var to) ||
                !from.Indices.AsSpan().SequenceEqual(to.Indices) ||
                !frames.TryGetValue(from.Name, out var frame) || Vertices(frame, from) is not { } vertices)
            {
                continue;
            }

            for (int i = 0; i < from.Indices.Length; i++)
            {
                int index = from.Indices[i];
                var vertex = vertices[index];
                vertices[index] = vertex with
                {
                    Normal = blendNormals && from.Normals is not null && to.Normals is not null
                        ? from.Normals[i].Lerp(to.Normals[i], weight) : vertex.Normal,
                    Uv = from.Uvs is not null && to.Uvs is not null
                        ? from.Uvs[i].Lerp(to.Uvs[i], weight) : vertex.Uv,
                };
            }
        }

        void Register(XxFrame frame)
        {
            frames.TryAdd(frame.Name, frame);
            foreach (var child in frame.Children)
            {
                Register(child);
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
            index => index < vertices.Length)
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

        int count = ReadCount(reader, MinimumSectionBytes);
        for (int i = 0; i < count; i++)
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
                r => r.ReadUInt16());
            int length = indices.Length;
            var positions = ReadFlag(reader) ? ReadArray(
                reader,
                length,
                Vector3Bytes,
                ReadVector) : null;
            Vector3[]? weights = null;
            uint[]? boneIndices = null;
            XxBone[]? bones = null;
            if (ReadFlag(reader))
            {
                weights = ReadArray(
                    reader,
                    length,
                    Vector3Bytes,
                    ReadVector);
                boneIndices = ReadArray(
                    reader,
                    length,
                    sizeof(uint),
                    r => r.ReadUInt32());
                bones = ReadArray(
                    reader,
                    MinimumBoneBytes,
                    ReadBone);
            }
            var normals = ReadFlag(reader) ? ReadArray(
                reader,
                length,
                Vector3Bytes,
                ReadVector) : null;
            var uvs = ReadFlag(reader) ? ReadArray(
                reader,
                length,
                Vector2Bytes,
                r =>
                {
                    float computedX12 = r.ReadSingle();
                    float computedY10 = r.ReadSingle();

                    return new Vector2(computedX12, computedY10);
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
        byte flag = reader.ReadByte();
        if (flag > 1)
        {
            throw new InvalidDataException("Invalid SVI vertex data flag.");
        }

        return flag != 0;
    }

    private static T[] ReadArray<T>(BinaryReader reader, int size, Func<BinaryReader, T> read)
    {
        global::System.IO.BinaryReader computedReader = reader;
        int computedCount = ReadCount(reader, size);

        return ReadArray(
            computedReader,
            computedCount,
            size,
            read);
    }

    private static T[] ReadArray<T>(
        BinaryReader reader,
        int count,
        int size,
        Func<BinaryReader, T> read)
    {
        CheckCount(reader, count, size);
        var array = new T[count];
        for (int i = 0; i < count; i++)
        {
            array[i] = read(reader);
        }

        return array;
    }

    private static int ReadCount(BinaryReader reader, int size)
    {
        int count = reader.ReadInt32();
        CheckCount(reader, count, size);

        return count;
    }

    private static void CheckCount(BinaryReader reader, int count, int size)
    {
        if (count < 0 || count > (reader.BaseStream.Length - reader.BaseStream.Position) / size)
        {
            throw new InvalidDataException("Invalid SVI array length.");
        }
    }

    private static string ReadName(BinaryReader reader)
    {
        int length = ReadCount(reader, 1);
        if (length > MaximumNameBytes)
        {
            throw new InvalidDataException("An SVI name exceeds the supported length.");
        }

        byte[] bytes = reader.ReadBytes(length);
        for (int i = 0; i < length; i++)
        {
            bytes[i] ^= byte.MaxValue;
        }

        return Encoding.ASCII.GetString(bytes).TrimEnd('\0');
    }

    private static XxBone ReadBone(BinaryReader reader)
    {
        string name = ReadName(reader);
        int index = reader.ReadInt32();
        var x = ReadMatrixRow(reader);
        var y = ReadMatrixRow(reader);
        var z = ReadMatrixRow(reader);
        var origin = ReadMatrixRow(reader);

        var transform = new Transform3D(
            x,
            y,
            z,
            origin);

        return new XxBone(name, transform)
        {
            Index = index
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
        float computedX = reader.ReadSingle();
        float computedY = reader.ReadSingle();
        float computedZ = reader.ReadSingle();

        return new(computedX, computedY, computedZ);
    }
}
