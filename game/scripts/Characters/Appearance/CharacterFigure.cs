using System.Text;
using Godot;

internal static class CharacterFigure
{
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

    public static XxModel Apply(XxModel model, byte[]? carrier)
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
                bindings[frame] = section.Bones;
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
                Children = Array.ConvertAll(frame.Children, Rebind),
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
        if (large is null || (size <= 50 && small is null))
        {
            return;
        }

        var upper = new Dictionary<(string, int), Section>();
        foreach (var section in ReadSections(large))
        {
            upper.TryAdd((section.Name, section.Surface), section);
        }

        var lower = size <= 50 ? ReadSections(small!) : upper.Values;
        float weight = size <= 50 ? size * 0.02f : 1;
        var frames = new Dictionary<string, XxFrame>(StringComparer.Ordinal);
        Register(model.Root);
        foreach (var from in lower)
        {
            if (!upper.TryGetValue((from.Name, from.Surface), out var to) ||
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
        if (reader.ReadInt32() != 100)
        {
            throw new InvalidDataException("Unsupported SVIEX version.");
        }

        int count = ReadCount(reader, 20);
        for (int i = 0; i < count; i++)
        {
            if (reader.ReadInt32() != 100)
            {
                throw new InvalidDataException("Unsupported SVI version.");
            }

            string name = ReadName(reader);
            int surface = reader.ReadInt32();
            var indices = ReadArray(
                reader,
                2,
                r => r.ReadUInt16());
            int length = indices.Length;
            var positions = ReadFlag(reader) ? ReadArray(
                reader,
                length,
                12,
                ReadVector) : null;
            Vector3[]? weights = null;
            uint[]? boneIndices = null;
            XxBone[]? bones = null;
            if (ReadFlag(reader))
            {
                weights = ReadArray(
                    reader,
                    length,
                    12,
                    ReadVector);
                boneIndices = ReadArray(
                    reader,
                    length,
                    4,
                    r => r.ReadUInt32());
                bones = ReadArray(reader, 72, ReadBone);
            }
            var normals = ReadFlag(reader) ? ReadArray(
                reader,
                length,
                12,
                ReadVector) : null;
            var uvs = ReadFlag(reader) ? ReadArray(
                reader,
                length,
                8,
                r => new Vector2(r.ReadSingle(), r.ReadSingle())) : null;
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
        return reader.ReadByte() switch
        {
            0 => false,
            1 => true,
            _ => throw new InvalidDataException("Invalid SVI vertex data flag."),
        };
    }

    private static T[] ReadArray<T>(BinaryReader reader, int size, Func<BinaryReader, T> read)
    {
        return ReadArray(
            reader,
            ReadCount(reader, size),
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
        if (length > 1024)
        {
            throw new InvalidDataException("An SVI name exceeds the supported length.");
        }

        byte[] bytes = reader.ReadBytes(length);
        for (int i = 0; i < length; i++)
        {
            bytes[i] ^= 0xff;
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

        return new XxBone(name, new Transform3D(
            x,
            y,
            z,
            origin))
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
        return new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
    }
}
