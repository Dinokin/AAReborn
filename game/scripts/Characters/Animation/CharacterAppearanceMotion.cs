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
    private const float DefaultMouthWidthMaximum = 1.2f;
    private const float DefaultMouthWidthMinimum = 0.8f;
    private const int NoPreviousExpression = -1;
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
    } = DefaultMouthWidthMaximum;
    public float MouthWidthMinimum
    {
        get;
        init;
    } = DefaultMouthWidthMinimum;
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
    } = NoPreviousExpression;
    internal int PreviousMouth
    {
        get;
        init;
    } = NoPreviousExpression;
    internal int PreviousBrow
    {
        get;
        init;
    } = NoPreviousExpression;
}

internal static class CharacterAppearanceMotion
{
    private const float PercentReciprocal = 0.01f;
    private const int BrowStyleOffset = 0x65e;
    private const int EyeWidthOffset = 0x449;
    private const int EyeHeightOffset = 0x44a;
    private const float EyeWidthBase = 0.85f;
    private const float EyeWidthRange = 0.25f;
    private const float EyeHeightBase = 0.80f;
    private const float EyeHeightRange = 0.20f;
    private const float EyeDepthBase = 0.50f;
    private const float EyeDepthRange = 0.55f;
    private const int MaximumOpenness = 9;
    private const int ChannelSampleCount = 10;
    private const int BrowStyleKeySpan = 70;
    private const int FirstFixedBrowEyeExpression = 4;
    private const int LastFixedBrowEyeExpression = 7;
    private const int MaximumNameBytes = 4096;
    private const int VectorBytes = 3 * sizeof(float);
    internal sealed record FacePose(Dictionary<string, Transform3D> Pose, Dictionary<string, XxVertex[]> Blink, Transform3D? ClosedBrow);
    private readonly record struct MorphInterval(MorphKey First, MorphKey Last, float Blend);

    internal const string BrowBone = "A00_J_mayumaba";
    private readonly record struct MorphIndices(ushort[] Mesh, ushort[] Morph);
    private readonly record struct MorphKey(long Offset, int Count);
    private readonly record struct BoneKey(Quaternion Rotation, Vector3 Position, Vector3 Scale);

    internal sealed class BoneAnimation
    {
        private sealed record Track(string Name, KeyValuePair<int, BoneKey>[] Keys);
        private readonly Track[] _tracks;

        internal BoneAnimation(IEnumerable<XxFrame> frames, byte[]? motion)
        {
            var names = frames.Select(
                frame => frame.Name).ToHashSet(StringComparer.Ordinal);
            Dictionary<string, Dictionary<int, BoneKey>> tracks = motion is null ? [] : ReadKeys(motion, names);
            _tracks = tracks.Select(
                pair =>
                {
                    var keys = pair.Value.OrderBy(
                        key => key.Key).ToArray();

                    return new Track(pair.Key, keys);
                }).ToArray();
        }

        internal void Sample(float coordinate, Dictionary<string, Transform3D> target)
        {
            foreach (var track in _tracks)
            {
                if (SampleTrack(track.Keys, coordinate) is not { } key)
                {
                    continue;
                }
                var basis = new Basis(key.Rotation) * Basis.FromScale(key.Scale);
                target[track.Name] = new Transform3D(basis, key.Position);
            }
        }
    }

    internal static BoneAnimation ReadBoneAnimation(IEnumerable<XxFrame> frames, byte[]? motion)
    {
        return new BoneAnimation(frames, motion);
    }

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

    public static FacePose ApplyFace(
        IEnumerable<XxFrame> frames,
        byte[]? expression,
        byte[]? edit,
        ReadOnlySpan<byte> card,
        CharacterFaceExpression? state = null,
        float? eyeOpenness = null,
        float? mouthOpenness = null)
    {
        var blink = new Dictionary<string, XxVertex[]>(StringComparer.Ordinal);
        Transform3D? closedBrow = null;
        var byName = new Dictionary<string, XxFrame>(StringComparer.Ordinal);
        foreach (var frame in frames)
        {
            byName.TryAdd(frame.Name, frame);
        }

        var locals = new Dictionary<string, Transform3D>(StringComparer.Ordinal);
        if (edit is not null)
        {
            byte[] computedBytes = edit;
            global::System.Collections.Generic.HashSet<string> computedNames = byName.Keys.ToHashSet(StringComparer.Ordinal);
            var keys = ReadKeys(computedBytes, computedNames);
            foreach (var (name, track) in keys)
            {
                var local = byName[name].Transform;
                foreach (var adjustment in Adjustments)
                {
                    if (!track.TryGetValue(adjustment.First, out var first) || !track.TryGetValue(adjustment.Last, out var last))
                    {
                        continue;
                    }

                    float blend = card[adjustment.Offset] * PercentReciprocal;
                    if (adjustment.Move)
                    {
                        local.Origin = first.Position.Lerp(last.Position, blend);
                    }

                    if (adjustment.Rotate)
                    {
                        var rotation = first.Rotation.Slerp(last.Rotation, blend).Normalized();
                        var rotationBasis = new Basis(rotation);
                        var scale = AxisLengths(local.Basis);
                        local.Basis = rotationBasis * Basis.FromScale(scale);
                    }

                    if (adjustment.Scale)
                    {
                        var scale = first.Scale.Lerp(last.Scale, blend);
                        local.Basis = WithScale(local.Basis, scale);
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
                    card[BrowStyleOffset],
                    blink,
                    state,
                    eyeOpenness,
                    mouthOpenness);
                if (byName.TryGetValue(BrowBone, out var frame))
                {
                    var browNames = new HashSet<string>(StringComparer.Ordinal)
                    {
                        BrowBone
                    };
                    var browTracks = ReadTracks(reader, browNames);
                    if (browTracks.TryGetValue(BrowBone, out var track))
                    {
                        float time;
                        if (state?.Eyes is >= FirstFixedBrowEyeExpression and <= LastFixedBrowEyeExpression)
                        {
                            float maximum = state?.EyeOpenness ?? MaximumOpenness;
                            time = Math.Min(maximum, CharacterFaceAnimation.OpennessCap);
                        }
                        else
                        {
                            float openness = eyeOpenness ?? MaximumOpenness;
                            float maximum = state?.EyeOpenness ?? MaximumOpenness;
                            time = CharacterFaceAnimation.Coordinate(openness, maximum);
                        }
                        if (TrySampleTrack(track, time, out var open))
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
            }
        }

        float width = card[EyeWidthOffset] * PercentReciprocal;
        float height = card[EyeHeightOffset] * PercentReciprocal;
        float computedX4 = EyeWidthBase + width * EyeWidthRange;
        float computedY4 = EyeHeightBase + height * EyeHeightRange;
        float computedZ4 = EyeDepthBase + height * EyeDepthRange;
        global::Godot.Vector3 computedScale = new Vector3(computedX4, computedY4, computedZ4);
        var eyeScale = Basis.FromScale(computedScale);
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

        return new FacePose(locals, blink, closedBrow);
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
        var emptyFrames = new Dictionary<string, XxFrame>();
        ReadMorphs(
            reader,
            emptyFrames,
            browStyle,
            collect: tracks);
        var browNames = new HashSet<string>(StringComparer.Ordinal)
        {
            BrowBone
        };
        var brows = ReadTracks(reader, browNames);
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
        byte[] computedBytes2 = motion;
        global::System.Collections.Generic.HashSet<string> computedNames2 = byName.Keys.ToHashSet(StringComparer.Ordinal);
        var keys = ReadKeys(computedBytes2, computedNames2);
        foreach (var (name, track) in keys)
        {
            // The original length control only changes scale on tracks with both endpoint keys.
            if (!track.TryGetValue(1, out var first) || !track.TryGetValue(9, out var last))
            {
                continue;
            }

            var local = byName[name].Transform;
            float blend = length * PercentReciprocal;
            var scale = first.Scale.Lerp(last.Scale, blend);
            local.Basis = WithScale(local.Basis, scale);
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

        var emptyFrames = new Dictionary<string, XxFrame>();
        ReadMorphs(reader, emptyFrames, 0);

        return ReadTracks(reader, names);
    }

    private static BinaryReader? Open(byte[] bytes)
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
            for (int i = Count(reader, 8); i > 0; i--)
            {
                ReadName(reader);
                global::System.IO.BinaryReader computedReader = reader;
                int computedLength = 72 * Count(reader, 72);
                Skip(computedReader, computedLength);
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
                global::System.IO.BinaryReader computedReader2 = reader;
                int computedLength2 = 5 + 5 * blocks;
                Skip(computedReader2, computedLength2);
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

            global::System.Collections.Generic.Dictionary<string, global::CharacterAppearanceMotion.MorphIndices> receiverSets = sets;
            string computedKey = ReadName(reader);
            var indices = new MorphIndices(mesh, morph);
            receiverSets.TryAdd(computedKey, indices);
        }
        for (int i = Count(reader, 8); i > 0; i--)
        {
            int count = Count(reader, 24);
            var key = new MorphKey(reader.BaseStream.Position, count);
            global::System.IO.BinaryReader computedReader3 = reader;
            int computedLength3 = 24 * count;
            Skip(computedReader3, computedLength3);
            global::System.Collections.Generic.Dictionary<string, global::CharacterAppearanceMotion.MorphKey> receiverKeys = keys;
            string computedKey2 = ReadName(reader);
            receiverKeys.TryAdd(computedKey2, key);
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
                global::System.Collections.Generic.Dictionary<int, string> receiverReferences = references;
                int computedKey3 = frame;
                string computedValue = ReadName(reader);
                receiverReferences.TryAdd(computedKey3, computedValue);
            }
            var mode = (CharacterMorphMode)reader.ReadInt32();
            int neutral = mode switch
            {
                CharacterMorphMode.Eyes or CharacterMorphMode.AlternateEyes => MaximumOpenness,
                CharacterMorphMode.Mouth => 0,
                CharacterMorphMode.Brows => browStyle * BrowStyleKeySpan + 9,
                _ => -1
            };
            if (collect is not null && mode is CharacterMorphMode.Eyes or CharacterMorphMode.AlternateEyes or CharacterMorphMode.Mouth or CharacterMorphMode.Brows && sets.TryGetValue(set, out var collectedIndices))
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
                var collectedTrack = new CharacterFaceAnimation.MorphTrack(
                    mesh,
                    collectedIndices.Mesh,
                    collectedIndices.Morph,
                    mode,
                    samples);
                collect.Add(collectedTrack);
                reader.BaseStream.Position = cursor;
            }
            float computedOpenness = eyeOpenness ?? MaximumOpenness;
            float computedMaximum = state?.EyeOpenness ?? MaximumOpenness;
            float eyes = CharacterFaceAnimation.Coordinate(computedOpenness, computedMaximum);
            float computedOpenness2 = mouthOpenness ?? 0;
            float computedMaximum2 = state?.MouthOpenness ?? MaximumOpenness;
            float computedMinimum = state?.MouthMinimum ?? 0;
            float mouth = CharacterFaceAnimation.Coordinate(computedOpenness2, computedMaximum2,
                computedMinimum);
            float time = state is { } face ? mode switch
            {
                CharacterMorphMode.Eyes or CharacterMorphMode.AlternateEyes => face.Eyes * ChannelSampleCount + eyes,
                CharacterMorphMode.Mouth => face.Mouth * ChannelSampleCount + mouth,
                CharacterMorphMode.Brows => browStyle * BrowStyleKeySpan + face.Brow * ChannelSampleCount + eyes,
                _ => neutral,
            } : mode switch
            {
                CharacterMorphMode.Eyes or CharacterMorphMode.AlternateEyes => eyes,
                CharacterMorphMode.Mouth => mouth,
                CharacterMorphMode.Brows => browStyle * BrowStyleKeySpan + eyes,
                _ => neutral
            };
            if (neutral < 0 || Interval(time) is not { } interval ||
                !sets.TryGetValue(set, out var indices) || !frames.TryGetValue(mesh, out var target) || target.Surfaces.Length != 1)
            {
                continue;
            }

            var lower = interval.First;
            var upper = interval.Last;
            float fraction = interval.Blend;
            var surface = target.Surfaces[0];
            long end = reader.BaseStream.Position;
            if (blink is not null && (mode is CharacterMorphMode.Eyes or CharacterMorphMode.AlternateEyes) &&
                ClosedKey() is { } closed)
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

            MorphKey? ClosedKey()
            {
                int closedIndex = (state?.Eyes ?? 0) * ChannelSampleCount;

                return (references.TryGetValue(closedIndex, out var closedName) ||
                    references.TryGetValue(0, out closedName)) && keys.TryGetValue(closedName, out var closed)
                    ? closed : null;
            }

            MorphInterval? Interval(float coordinate)
            {
                MorphKey first;
                MorphKey last;
                float blend = 0;
                float expressionBlock = coordinate / ChannelSampleCount;
                int block = (int)MathF.Floor(expressionBlock);
                var points = references.Where(
                    pair => pair.Key / ChannelSampleCount == block)
                    .OrderBy(
                        pair => pair.Key)
                    .ToArray();
                if (points.Length == 0)
                {
                    if (!references.TryGetValue(neutral, out var fallback) || !keys.TryGetValue(fallback, out first))
                    {
                        return null;
                    }

                    last = first;

                    return new MorphInterval(first, last, blend);
                }
                for (int k = 0; k < points.Length - 1; k++)
                {
                    if (coordinate >= points[k].Key && coordinate <= points[k + 1].Key &&
                        keys.TryGetValue(points[k].Value, out first) && keys.TryGetValue(points[k + 1].Value, out last))
                    {
                        blend = (coordinate - points[k].Key) / (points[k + 1].Key - points[k].Key);

                        return new MorphInterval(first, last, blend);
                    }
                }

                if (!keys.TryGetValue(points[coordinate <= points[0].Key ? 0 : points.Length - 1].Value, out first))
                {
                    return null;
                }

                last = first;

                return new MorphInterval(first, last, blend);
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
                    var firstPosition = Vector(first, morph, false);
                    var lastPosition = Vector(last, morph, false);
                    var position = firstPosition.Lerp(lastPosition, blend);
                    var normal = vertex.Normal;
                    if (surface.MorphNormals)
                    {
                        var firstNormal = Vector(first, morph, true);
                        var lastNormal = Vector(last, morph, true);
                        normal = firstNormal.Lerp(lastNormal, blend);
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
                reader.BaseStream.Position = key.Offset + (index + (normal ? key.Count : 0)) * VectorBytes;

                return ReadVector(reader);
            }
        }
    }

    private static bool TrySampleTrack(Dictionary<int, BoneKey> track, float time, out BoneKey result)
    {
        var keys = track.OrderBy(
            pair => pair.Key).ToArray();
        var sample = SampleTrack(keys, time);
        result = sample.GetValueOrDefault();

        return sample.HasValue;
    }

    private static BoneKey? SampleTrack(KeyValuePair<int, BoneKey>[] keys, float time)
    {
        if (keys.Length == 0)
        {
            return null;
        }

        if (time <= keys[0].Key)
        {
            return keys[0].Value;
        }
        for (int i = 0; i < keys.Length - 1; i++)
        {
            if (time > keys[i + 1].Key)
            {
                continue;
            }

            float blend = (time - keys[i].Key) / (keys[i + 1].Key - keys[i].Key);
            var rotation = keys[i].Value.Rotation.Slerp(keys[i + 1].Value.Rotation, blend);
            var position = keys[i].Value.Position.Lerp(keys[i + 1].Value.Position, blend);
            var scale = keys[i].Value.Scale.Lerp(keys[i + 1].Value.Scale, blend);
            return new BoneKey(rotation, position, scale);
        }

        return keys[^1].Value;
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
                global::System.IO.BinaryReader computedReader4 = reader;
                int computedLength4 = Count(reader, 172) * 172;
                Skip(computedReader4, computedLength4);
            }
        }

        if (reader.ReadByte() == 0)
        {
            return result;
        }

        global::System.IO.BinaryReader computedReader5 = reader;
        int computedLength5 = (version == 3 ? 1024 : 512) * 108;
        Skip(computedReader5, computedLength5);
        for (int i = Count(reader, 12); i > 0; i--)
        {
            string name = ReadName(reader);
            int count = Count(reader, 52);
            Skip(reader, 4);
            if (!names.Contains(name))
            {
                global::System.IO.BinaryReader computedReader6 = reader;
                int computedLength6 = count * 52;
                Skip(computedReader6, computedLength6);
                continue;
            }
            var track = new Dictionary<int, BoneKey>();
            for (int j = 0; j < count; j++)
            {
                int index = reader.ReadInt32();
                float computedX = reader.ReadSingle();
                float computedY = reader.ReadSingle();
                float computedZ = reader.ReadSingle();
                float computedW = reader.ReadSingle();
                var rotation = new Quaternion(
                    computedX,
                    computedY,
                    computedZ,
                    computedW);
                Skip(reader, 8);
                global::System.Collections.Generic.Dictionary<int, global::CharacterAppearanceMotion.BoneKey> receiverTrack = track;
                int computedKey4 = index;
                global::Godot.Quaternion computedRotation2 = rotation.Normalized();
                global::Godot.Vector3 computedPosition5 = ReadVector(reader);
                global::Godot.Vector3 computedScale2 = ReadVector(reader);
                global::CharacterAppearanceMotion.BoneKey computedValue2 = new BoneKey(computedRotation2, computedPosition5, computedScale2);
                receiverTrack.TryAdd(computedKey4, computedValue2);
            }
            result.TryAdd(name, track);
        }

        return result;
    }

    private static Basis WithScale(Basis basis, Vector3 target)
    {
        var current = AxisLengths(basis);

        float x = current.X == 0 ? 0 : target.X / current.X;
        float y = current.Y == 0 ? 0 : target.Y / current.Y;
        float z = current.Z == 0 ? 0 : target.Z / current.Z;
        var scale = new Vector3(x, y, z);

        return basis * Basis.FromScale(scale);
    }

    private static Vector3 AxisLengths(Basis basis)
    {
        float computedX2 = basis.X.Length();
        float computedY2 = basis.Y.Length();
        float computedZ2 = basis.Z.Length();

        return new(computedX2, computedY2, computedZ2);
    }

    private static Vector3 ReadVector(BinaryReader reader)
    {
        float computedX3 = reader.ReadSingle();
        float computedY3 = reader.ReadSingle();
        float computedZ3 = reader.ReadSingle();

        return new(computedX3, computedY3, computedZ3);
    }

    private static string ReadName(BinaryReader reader)
    {
        int count = Count(reader, 1);
        if (count > MaximumNameBytes)
        {
            throw new InvalidDataException("The character animation name is too long.");
        }

        byte[] bytes = reader.ReadBytes(count);
        for (int i = 0; i < count; i++)
        {
            bytes[i] ^= byte.MaxValue;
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
