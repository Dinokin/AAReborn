using System.Text;
using Godot;

// Openness fields are the line's limits; blink/voice playback supplies the current 0..9 values.
internal readonly record struct CharacterFaceExpression(
    int Eyes,
    float EyeOpenness,
    int Mouth,
    float MouthOpenness,
    bool Tears)
{
    // The dialogue table stores maximum coordinates, not the current blink/voice values.
    public int Brow
    {
        get; init;
    }
    public float MouthMinimum
    {
        get; init;
    }
    public int Gaze
    {
        get; init;
    }
    public bool NarrowEyes
    {
        get; init;
    }
    public float MouthWidthMaximum
    {
        get;
        init;
    } = 1.2f;
    public float MouthWidthMinimum
    {
        get;
        init;
    } = 0.8f;
    public float Blush
    {
        get; init;
    }
    public float BlushLines
    {
        get; init;
    }
    public int TearMode
    {
        get; init;
    }
    public bool EyeHighlights
    {
        get;
        init;
    } = true;
    internal int PreviousEyes
    {
        get;
        init;
    } = -1;
    internal int PreviousMouth
    {
        get;
        init;
    } = -1;
    internal int PreviousBrow
    {
        get;
        init;
    } = -1;
}

internal static class CharacterAppearanceMotion
{
    internal const string BrowBone = "A00_J_mayumaba";
    private readonly record struct MorphIndices(ushort[] Mesh, ushort[] Morph);
    private readonly record struct MorphKey(long Offset, int Count);
    private readonly record struct BoneKey(Quaternion Rotation, Vector3 Position, Vector3 Scale);

    private static readonly (int First, int Last, int Offset, bool Move, bool Rotate, bool Scale)[] Adjustments =
    [
        (12, 10, 0x44b, true, true, false),
        (16, 14, 0x44c, true, true, false),
        (20, 18, 0x44d, false, true, false),
        (43, 41, 0x65f, false, true, false),
        (40, 38, 0x44f, false, false, true),
        (36, 34, 0x450, false, false, true),
        (32, 30, 0x451, true, false, false),
    ];

    public static Dictionary<string, Transform3D> ApplyFace(
        IEnumerable<XxFrame> frames,
        byte[]? expression,
        byte[]? edit,
        ReadOnlySpan<byte> card,
        out Dictionary<string, XxVertex[]> blink,
        out Transform3D? closedBrow,
        CharacterFaceExpression? state = null,
        float? eyeOpenness = null,
        float? mouthOpenness = null)
    {
        blink = new Dictionary<string, XxVertex[]>(StringComparer.Ordinal);
        closedBrow = null;
        var byName = new Dictionary<string, XxFrame>(StringComparer.Ordinal);
        foreach (var frame in frames)
        {
            byName.TryAdd(frame.Name, frame);
        }

        var locals = new Dictionary<string, Transform3D>(StringComparer.Ordinal);
        if (edit is not null)
        {
            var keys = ReadKeys(edit, byName.Keys.ToHashSet(StringComparer.Ordinal));
            foreach (var (name, track) in keys)
            {
                var local = byName[name].Transform;
                foreach (var adjustment in Adjustments)
                {
                    if (!track.TryGetValue(adjustment.First, out var first) || !track.TryGetValue(adjustment.Last, out var last))
                    {
                        continue;
                    }

                    float blend = card[adjustment.Offset] * 0.01f;
                    if (adjustment.Move)
                    {
                        local.Origin = first.Position.Lerp(last.Position, blend);
                    }

                    if (adjustment.Rotate)
                    {
                        local.Basis = new Basis(first.Rotation.Slerp(last.Rotation, blend).Normalized()) *
                            Basis.FromScale(AxisLengths(local.Basis));
                    }

                    if (adjustment.Scale)
                    {
                        local.Basis = WithScale(local.Basis, first.Scale.Lerp(last.Scale, blend));
                    }
                }
                locals[name] = local;
            }
        }
        if (expression is not null)
        {
            using var reader = Open(expression);
            if (reader is not null)
            {
                ReadMorphs(
                    reader,
                    byName,
                    card[0x65e],
                    blink,
                    state,
                    eyeOpenness,
                    mouthOpenness);
                if (byName.TryGetValue(BrowBone, out var frame) &&
                    ReadTracks(reader, new HashSet<string>(StringComparer.Ordinal)
                    {
                        BrowBone
                    }).TryGetValue(BrowBone, out var track) &&
                    TrySampleTrack(track, state?.Eyes is >= 4 and <= 7
                        ? Math.Min(state?.EyeOpenness ?? 9, CharacterFaceAnimation.OpennessCap)
                        : CharacterFaceAnimation.Coordinate(eyeOpenness ?? 9, state?.EyeOpenness ?? 9), out var open))
                {
                    // The face XA evaluates this brow track with the same openness as the eyelids.
                    var local = locals.GetValueOrDefault(BrowBone, frame.Transform);
                    local.Origin = open.Position;
                    locals[BrowBone] = local;
                    if (track.TryGetValue(0, out var closed))
                    {
                        local.Origin = closed.Position;
                        closedBrow = local;
                    }
                }
            }
        }

        float width = card[0x449] * 0.01f;
        float height = card[0x44a] * 0.01f;
        var eyeScale = Basis.FromScale(new Vector3(0.85f + width * 0.25f, 0.80f + height * 0.20f, 0.50f + height * 0.55f));
        foreach (string eye in new[]
        {
            "A00_J_meL2",
            "A00_J_meR2"
        })
        {
            if (!byName.TryGetValue(eye, out var frame))
            {
                continue;
            }

            var local = locals.GetValueOrDefault(eye, frame.Transform);
            local.Basis *= eyeScale;
            locals[eye] = local;
        }

        return locals;
    }

    public static CharacterFaceAnimation? ReadFaceAnimation(
        IEnumerable<XxFrame> frames,
        byte[]? expression,
        int browStyle,
        CharacterFaceExpression state)
    {
        if (expression is null)
        {
            return null;
        }

        using var reader = Open(expression);
        if (reader is null)
        {
            return null;
        }

        var tracks = new List<CharacterFaceAnimation.MorphTrack>();
        ReadMorphs(
            reader,
            [],
            browStyle,
            collect: tracks);
        var brows = ReadTracks(reader, new(StringComparer.Ordinal)
        {
            BrowBone
        });
        var positions = brows.TryGetValue(BrowBone, out var browTrack)
            ? browTrack.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.Position) : [];

        return new CharacterFaceAnimation(
            frames,
            tracks,
            positions,
            browStyle,
            state);
    }

    public static Dictionary<string, Transform3D>? AdjustHair(IEnumerable<XxFrame> frames, byte[]? motion, byte length)
    {
        if (motion is null)
        {
            return null;
        }

        var byName = new Dictionary<string, XxFrame>(StringComparer.Ordinal);
        foreach (var frame in frames)
        {
            byName.TryAdd(frame.Name, frame);
        }

        var locals = new Dictionary<string, Transform3D>(StringComparer.Ordinal);
        var keys = ReadKeys(motion, byName.Keys.ToHashSet(StringComparer.Ordinal));
        foreach (var (name, track) in keys)
        {
            // The original length control only changes scale on tracks with both endpoint keys.
            if (!track.TryGetValue(1, out var first) || !track.TryGetValue(9, out var last))
            {
                continue;
            }

            var local = byName[name].Transform;
            local.Basis = WithScale(local.Basis, first.Scale.Lerp(last.Scale, length * 0.01f));
            locals[name] = local;
        }

        return locals;
    }

    private static Dictionary<string, Dictionary<int, BoneKey>> ReadKeys(byte[] bytes, HashSet<string> names)
    {
        using var reader = Open(bytes);
        if (reader is null)
        {
            return [];
        }

        ReadMorphs(reader, new Dictionary<string, XxFrame>(), 0);

        return ReadTracks(reader, names);
    }

    private static BinaryReader? Open(byte[] bytes)
    {
        if (bytes.Length < 10 || bytes[0] is < 1 or > 3 || bytes[1] != 0 || bytes[2] != 0 || bytes[3] != 0)
        {
            return null;
        }

        var reader = new BinaryReader(new MemoryStream(bytes, writable: false));
        reader.BaseStream.Position = 5;
        if (reader.ReadByte() != 0)
        {
            for (int i = Count(reader, 8); i > 0; i--)
            {
                ReadName(reader);
                Skip(reader, 72 * Count(reader, 72));
            }
        }

        if (reader.ReadByte() != 0)
        {
            for (int i = Count(reader, 25); i > 0; i--)
            {
                Skip(reader, 4);
                ReadName(reader);
                Skip(reader, 8);
                int blocks = Count(reader, 5);
                Skip(reader, 5 + 5 * blocks);
            }
        }

        return reader;
    }

    private static void ReadMorphs(
        BinaryReader reader,
        Dictionary<string, XxFrame> frames,
        int browStyle,
        Dictionary<string, XxVertex[]>? blink = null,
        CharacterFaceExpression? state = null,
        float? eyeOpenness = null,
        float? mouthOpenness = null,
        List<CharacterFaceAnimation.MorphTrack>? collect = null)
    {
        if (reader.ReadByte() == 0)
        {
            return;
        }

        var sets = new Dictionary<string, MorphIndices>(StringComparer.Ordinal);
        var keys = new Dictionary<string, MorphKey>(StringComparer.Ordinal);
        for (int i = Count(reader, 9); i > 0; i--)
        {
            reader.ReadByte();
            int count = Count(reader, 4);
            var mesh = new ushort[count];
            var morph = new ushort[count];
            for (int j = 0; j < count; j++)
            {
                mesh[j] = reader.ReadUInt16();
            }

            for (int j = 0; j < count; j++)
            {
                morph[j] = reader.ReadUInt16();
            }

            sets.TryAdd(ReadName(reader), new MorphIndices(mesh, morph));
        }
        for (int i = Count(reader, 8); i > 0; i--)
        {
            int count = Count(reader, 24);
            var key = new MorphKey(reader.BaseStream.Position, count);
            Skip(reader, 24 * count);
            keys.TryAdd(ReadName(reader), key);
        }
        for (int i = Count(reader, 16); i > 0; i--)
        {
            string mesh = ReadName(reader);
            string set = ReadName(reader);
            var references = new Dictionary<int, string>();
            for (int j = Count(reader, 10); j > 0; j--)
            {
                reader.ReadByte();
                int frame = reader.ReadInt32();
                reader.ReadByte();
                references.TryAdd(frame, ReadName(reader));
            }
            int mode = reader.ReadInt32();
            int neutral = mode switch
            {
                3 or 4 => 9,
                5 => 0,
                6 => browStyle * 70 + 9,
                _ => -1
            };
            if (collect is not null && mode is >= 3 and <= 6 && sets.TryGetValue(set, out var collectedIndices))
            {
                long cursor = reader.BaseStream.Position;
                var samples = new SortedDictionary<int, CharacterFaceAnimation.MorphKey>();
                foreach (var (index, name) in references)
                {
                    if (!keys.TryGetValue(name, out var sourceKey))
                    {
                        continue;
                    }

                    reader.BaseStream.Position = sourceKey.Offset;
                    var positions = new Vector3[sourceKey.Count];
                    var normals = new Vector3[sourceKey.Count];
                    for (int k = 0; k < positions.Length; k++)
                    {
                        positions[k] = ReadVector(reader);
                    }

                    for (int k = 0; k < normals.Length; k++)
                    {
                        normals[k] = ReadVector(reader);
                    }

                    samples[index] = new(positions, normals);
                }
                collect.Add(new(
                    mesh,
                    collectedIndices.Mesh,
                    collectedIndices.Morph,
                    mode,
                    samples));
                reader.BaseStream.Position = cursor;
            }
            float eyes = CharacterFaceAnimation.Coordinate(eyeOpenness ?? 9, state?.EyeOpenness ?? 9);
            float mouth = CharacterFaceAnimation.Coordinate(mouthOpenness ?? 0, state?.MouthOpenness ?? 9,
                state?.MouthMinimum ?? 0);
            float time = state is { } face ? mode switch
            {
                3 or 4 => face.Eyes * 10 + eyes,
                5 => face.Mouth * 10 + mouth,
                6 => browStyle * 70 + face.Brow * 10 + eyes,
                _ => neutral,
            } : mode switch
            {
                3 or 4 => eyes,
                5 => mouth,
                6 => browStyle * 70 + eyes,
                _ => neutral
            };
            if (neutral < 0 || !Interval(
                time,
                out var lower,
                out var upper,
                out float fraction) ||
                !sets.TryGetValue(set, out var indices) || !frames.TryGetValue(mesh, out var target) || target.Surfaces.Length != 1)
            {
                continue;
            }

            var surface = target.Surfaces[0];
            long end = reader.BaseStream.Position;
            if (blink is not null && (mode is 3 or 4) &&
                (references.TryGetValue((state?.Eyes ?? 0) * 10, out var closedName) ||
                    references.TryGetValue(0, out closedName)) && keys.TryGetValue(closedName, out var closed))
            {
                if (!blink.TryGetValue(mesh, out var closedVertices))
                {
                    blink[mesh] = closedVertices = (XxVertex[])surface.Vertices.Clone();
                }

                Apply(
                    closedVertices,
                    closed,
                    closed,
                    0);
            }
            else if (blink is not null && blink.TryGetValue(mesh, out var vertices))
            {
                Apply(
                    vertices,
                    lower,
                    upper,
                    fraction);
            }

            Apply(
                surface.Vertices,
                lower,
                upper,
                fraction);
            reader.BaseStream.Position = end;

            bool Interval(
                float coordinate,
                out MorphKey first,
                out MorphKey last,
                out float blend)
            {
                first = last = default;
                blend = 0;
                int block = (int)MathF.Floor(coordinate / 10);
                var points = references.Where(
                    pair => pair.Key / 10 == block)
                    .OrderBy(
                        pair => pair.Key)
                    .ToArray();
                if (points.Length == 0)
                {
                    if (!references.TryGetValue(neutral, out var fallback) || !keys.TryGetValue(fallback, out first))
                    {
                        return false;
                    }

                    last = first;

                    return true;
                }
                for (int k = 0; k < points.Length - 1; k++)
                {
                    if (coordinate >= points[k].Key && coordinate <= points[k + 1].Key &&
                        keys.TryGetValue(points[k].Value, out first) && keys.TryGetValue(points[k + 1].Value, out last))
                    {
                        blend = (coordinate - points[k].Key) / (points[k + 1].Key - points[k].Key);

                        return true;
                    }
                }

                if (!keys.TryGetValue(points[coordinate <= points[0].Key ? 0 : points.Length - 1].Value, out first))
                {
                    return false;
                }

                last = first;

                return true;
            }

            void Apply(
                XxVertex[] vertices,
                MorphKey first,
                MorphKey last,
                float blend)
            {
                for (int j = 0; j < indices.Mesh.Length; j++)
                {
                    int index = indices.Mesh[j];
                    int morph = indices.Morph[j];
                    if (index >= vertices.Length || morph >= first.Count || morph >= last.Count)
                    {
                        continue;
                    }

                    var vertex = vertices[index];
                    var position = Vector(first, morph, false).Lerp(Vector(last, morph, false), blend);
                    var normal = vertex.Normal;
                    if (surface.MorphNormals)
                    {
                        normal = Vector(first, morph, true).Lerp(Vector(last, morph, true), blend);
                    }

                    vertices[index] = vertex with
                    {
                        Position = position,
                        Normal = normal
                    };
                }
            }

            Vector3 Vector(MorphKey key, int index, bool normal)
            {
                reader.BaseStream.Position = key.Offset + (index + (normal ? key.Count : 0)) * 12;

                return ReadVector(reader);
            }
        }
    }

    private static bool TrySampleTrack(Dictionary<int, BoneKey> track, float time, out BoneKey result)
    {
        var keys = track.OrderBy(
            pair => pair.Key).ToArray();
        result = default;
        if (keys.Length == 0)
        {
            return false;
        }

        if (time <= keys[0].Key)
        {
            result = keys[0].Value;

            return true;
        }
        for (int i = 0; i < keys.Length - 1; i++)
        {
            if (time > keys[i + 1].Key)
            {
                continue;
            }

            float blend = (time - keys[i].Key) / (keys[i + 1].Key - keys[i].Key);
            result = new(keys[i].Value.Rotation.Slerp(keys[i + 1].Value.Rotation, blend),
                keys[i].Value.Position.Lerp(keys[i + 1].Value.Position, blend),
                keys[i].Value.Scale.Lerp(keys[i + 1].Value.Scale, blend));

            return true;
        }
        result = keys[^1].Value;

        return true;
    }

    private static Dictionary<string, Dictionary<int, BoneKey>> ReadTracks(BinaryReader reader, HashSet<string> names)
    {
        var result = new Dictionary<string, Dictionary<int, BoneKey>>(StringComparer.Ordinal);
        long offset = reader.BaseStream.Position;
        reader.BaseStream.Position = 0;
        int version = reader.ReadByte();
        reader.BaseStream.Position = offset;
        if (version >= 2 && reader.ReadByte() != 0)
        {
            for (int i = Count(reader, 4); i > 0; i--)
            {
                Skip(reader, Count(reader, 172) * 172);
            }
        }

        if (reader.ReadByte() == 0)
        {
            return result;
        }

        Skip(reader, (version == 3 ? 1024 : 512) * 108);
        for (int i = Count(reader, 12); i > 0; i--)
        {
            string name = ReadName(reader);
            int count = Count(reader, 52);
            Skip(reader, 4);
            if (!names.Contains(name))
            {
                Skip(reader, count * 52);
                continue;
            }
            var track = new Dictionary<int, BoneKey>();
            for (int j = 0; j < count; j++)
            {
                int index = reader.ReadInt32();
                var rotation = new Quaternion(
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadSingle());
                Skip(reader, 8);
                track.TryAdd(index, new BoneKey(rotation.Normalized(), ReadVector(reader), ReadVector(reader)));
            }
            result.TryAdd(name, track);
        }

        return result;
    }

    private static Basis WithScale(Basis basis, Vector3 target)
    {
        var current = AxisLengths(basis);

        return basis * Basis.FromScale(new Vector3(
            current.X == 0 ? 0 : target.X / current.X,
            current.Y == 0 ? 0 : target.Y / current.Y,
            current.Z == 0 ? 0 : target.Z / current.Z));
    }

    private static Vector3 AxisLengths(Basis basis)
    {
        return new(basis.X.Length(), basis.Y.Length(), basis.Z.Length());
    }

    private static Vector3 ReadVector(BinaryReader reader)
    {
        return new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
    }

    private static string ReadName(BinaryReader reader)
    {
        int count = Count(reader, 1);
        if (count > 4096)
        {
            throw new InvalidDataException("The character animation name is too long.");
        }

        byte[] bytes = reader.ReadBytes(count);
        for (int i = 0; i < count; i++)
        {
            bytes[i] ^= 0xff;
        }

        return Encoding.ASCII.GetString(bytes).TrimEnd('\0');
    }

    private static int Count(BinaryReader reader, int size)
    {
        int count = reader.ReadInt32();
        if (count < 0 || count > (reader.BaseStream.Length - reader.BaseStream.Position) / size)
        {
            throw new InvalidDataException("Invalid character animation count.");
        }

        return count;
    }

    private static void Skip(BinaryReader reader, int length)
    {
        if (length > reader.BaseStream.Length - reader.BaseStream.Position)
        {
            throw new EndOfStreamException();
        }

        reader.BaseStream.Position += length;
    }
}
