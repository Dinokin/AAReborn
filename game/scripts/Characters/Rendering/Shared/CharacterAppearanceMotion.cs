using System.Text;
using Godot;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Characters.Rendering.Shared;

internal readonly record struct EncounterHighlightMotion(int Revision, bool Enabled);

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
    internal float? TimedMouthStart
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
    internal EncounterHighlightMotion? EncounterHighlights
    {
        get; init;
    }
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
    internal bool UseRestoredCardBrow
    {
        get;
        init;
    }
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
    private const int BrowExpressionsPerStyle = 7;
    private const int BrowStyleKeySpan = BrowExpressionsPerStyle * ChannelSampleCount;
    private const int FirstFixedBrowEyeExpression = 4;
    private const int LastFixedBrowEyeExpression = 7;
    private const int MaximumNameBytes = 4096;
    private const int VectorBytes = 3 * sizeof(float);
    internal sealed record FacePose(Dictionary<string, Transform3D> Pose, Dictionary<string, XxVertex[]> Blink, Transform3D? ClosedBrow);
    private readonly record struct MorphInterval(MorphKey First, MorphKey Last, float Blend, bool HasKeyPair = false);

    internal const string BrowBone = "A00_J_mayumaba";
    private readonly record struct MorphIndices(ushort[] Mesh, ushort[] Morph);
    private readonly record struct MorphKey(long DataOffset, int VertexCount);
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

        internal void Sample(float coordinate, Dictionary<string, Transform3D> localTransforms)
        {
            foreach (var track in _tracks)
            {
                if (SampleTrack(track.Keys, coordinate) is not { } key)
                {
                    continue;
                }
                var basis = new Basis(key.Rotation) * Basis.FromScale(key.Scale);
                localTransforms[track.Name] = new Transform3D(basis, key.Position);
            }
        }
    }

    internal static BoneAnimation ReadBoneAnimation(IEnumerable<XxFrame> frames, byte[]? motion)
    {
        return new BoneAnimation(frames, motion);
    }

    private static readonly (int FirstKeyIndex, int Last, int CardFieldOffset, bool Move, bool Rotate, bool Scale)[] Adjustments =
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
        CharacterFaceExpression? expressionState = null,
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
            byte[] editMotionBytes = edit;
            global::System.Collections.Generic.HashSet<string> frameNames = byName.Keys.ToHashSet(StringComparer.Ordinal);
            var keys = ReadKeys(editMotionBytes, frameNames);
            foreach (var (name, track) in keys)
            {
                var local = byName[name].Transform;
                foreach (var adjustment in Adjustments)
                {
                    if (!track.TryGetValue(adjustment.FirstKeyIndex, out var first) || !track.TryGetValue(adjustment.Last, out var last))
                    {
                        continue;
                    }

                    float blend = card[adjustment.CardFieldOffset] * PercentReciprocal;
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
                    expressionState,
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
                        if (expressionState?.Eyes is >= FirstFixedBrowEyeExpression and <= LastFixedBrowEyeExpression)
                        {
                            float fixedEyeMaximum = expressionState?.EyeOpenness ?? MaximumOpenness;
                            time = Math.Min(fixedEyeMaximum, CharacterFaceAnimation.OpennessCap);
                        }
                        else
                        {
                            float openness = eyeOpenness ?? MaximumOpenness;
                            float eyeMaximum = expressionState?.EyeOpenness ?? MaximumOpenness;
                            time = CharacterFaceAnimation.Coordinate(openness, eyeMaximum);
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
        float eyeScaleX = EyeWidthBase + width * EyeWidthRange;
        float eyeScaleY = EyeHeightBase + height * EyeHeightRange;
        float eyeScaleZ = EyeDepthBase + height * EyeDepthRange;
        global::Godot.Vector3 eyeScaleFactors = new Vector3(eyeScaleX, eyeScaleY, eyeScaleZ);
        var eyeScale = Basis.FromScale(eyeScaleFactors);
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
        CharacterFaceExpression expressionState)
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
            expressionState);
    }

    public static Dictionary<string, Transform3D>? AdjustHair(IEnumerable<XxFrame> frames, byte[]? motion, byte lengthPercent)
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
        byte[] hairMotionBytes = motion;
        global::System.Collections.Generic.HashSet<string> hairFrameNames = byName.Keys.ToHashSet(StringComparer.Ordinal);
        var keys = ReadKeys(hairMotionBytes, hairFrameNames);
        foreach (var (name, track) in keys)
        {
            // The original length control only changes scale on tracks with both endpoint keys.
            if (!track.TryGetValue(1, out var first) || !track.TryGetValue(9, out var last))
            {
                continue;
            }

            var local = byName[name].Transform;
            float blend = lengthPercent * PercentReciprocal;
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
            for (int remainingNamedRecords = ReadCount(reader, 8); remainingNamedRecords > 0; remainingNamedRecords--)
            {
                ReadName(reader);
                global::System.IO.BinaryReader recordPayloadReader = reader;
                int recordPayloadBytes = 72 * ReadCount(reader, 72);
                Skip(recordPayloadReader, recordPayloadBytes);
            }
        }

        if (reader.ReadByte() != 0)
        {
            for (int remainingBlockRecords = ReadCount(reader, 25); remainingBlockRecords > 0; remainingBlockRecords--)
            {
                Skip(reader, 4);
                ReadName(reader);
                Skip(reader, 8);
                int blocks = ReadCount(reader, 5);
                global::System.IO.BinaryReader blockPayloadReader = reader;
                int blockPayloadBytes = 5 + 5 * blocks;
                Skip(blockPayloadReader, blockPayloadBytes);
            }
        }

        return reader;
    }

    private static void ReadMorphs(
        BinaryReader reader,
        Dictionary<string, XxFrame> frames,
        int browStyle,
        Dictionary<string, XxVertex[]>? blink = null,
        CharacterFaceExpression? expressionState = null,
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
        for (int remainingIndexSets = ReadCount(reader, 9); remainingIndexSets > 0; remainingIndexSets--)
        {
            reader.ReadByte();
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

            global::System.Collections.Generic.Dictionary<string, global::AAReborn.Characters.Rendering.Shared.CharacterAppearanceMotion.MorphIndices> indexSets = sets;
            string declaredIndexSetName = ReadName(reader);
            var indices = new MorphIndices(mesh, morph);
            indexSets.TryAdd(declaredIndexSetName, indices);
        }
        for (int remainingMorphKeys = ReadCount(reader, 8); remainingMorphKeys > 0; remainingMorphKeys--)
        {
            int vertexCount = ReadCount(reader, 24);
            var morphKey = new MorphKey(reader.BaseStream.Position, vertexCount);
            global::System.IO.BinaryReader morphPayloadReader = reader;
            int morphPayloadBytes = 24 * vertexCount;
            Skip(morphPayloadReader, morphPayloadBytes);
            global::System.Collections.Generic.Dictionary<string, global::AAReborn.Characters.Rendering.Shared.CharacterAppearanceMotion.MorphKey> morphKeys = keys;
            string declaredMorphKeyName = ReadName(reader);
            morphKeys.TryAdd(declaredMorphKeyName, morphKey);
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
                global::System.Collections.Generic.Dictionary<int, string> sampleReferences = references;
                int referenceCoordinate = frame;
                string referencedMorphName = ReadName(reader);
                sampleReferences.TryAdd(referenceCoordinate, referencedMorphName);
            }
            var mode = (CharacterMorphMode)reader.ReadInt32();
            int neutral = mode switch
            {
                CharacterMorphMode.Eyes or CharacterMorphMode.AlternateEyes => MaximumOpenness,
                CharacterMorphMode.Mouth => 0,
                CharacterMorphMode.Brows => browStyle * BrowStyleKeySpan + 9,
                _ => -1
            };
            if (collect is not null && mode is CharacterMorphMode.TimedMouth or CharacterMorphMode.Eyes or CharacterMorphMode.AlternateEyes or CharacterMorphMode.Mouth or CharacterMorphMode.Brows && sets.TryGetValue(indexSetName, out var collectedIndices))
            {
                long cursor = reader.BaseStream.Position;
                var samples = new SortedDictionary<int, CharacterFaceAnimation.MorphKey>();
                foreach (var (sampleCoordinate, name) in references)
                {
                    if (!keys.TryGetValue(name, out var sourceKey))
                    {
                        continue;
                    }

                    reader.BaseStream.Position = sourceKey.DataOffset;
                    var positions = new Vector3[sourceKey.VertexCount];
                    var normals = new Vector3[sourceKey.VertexCount];
                    for (int k = 0; k < positions.Length; k++)
                    {
                        positions[k] = ReadVector(reader);
                    }

                    for (int k = 0; k < normals.Length; k++)
                    {
                        normals[k] = ReadVector(reader);
                    }

                    samples[sampleCoordinate] = new(positions, normals);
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
            float currentEyeOpenness = eyeOpenness ?? MaximumOpenness;
            float maximumEyeOpenness = expressionState?.EyeOpenness ?? MaximumOpenness;
            float eyes = CharacterFaceAnimation.Coordinate(currentEyeOpenness, maximumEyeOpenness);
            float currentMouthOpenness = mouthOpenness ?? 0;
            float maximumMouthOpenness = expressionState?.MouthOpenness ?? MaximumOpenness;
            float minimumMouthOpenness = expressionState?.MouthMinimum ?? 0;
            float mouth = CharacterFaceAnimation.Coordinate(currentMouthOpenness, maximumMouthOpenness,
                minimumMouthOpenness);
            float time = expressionState is { } face ? mode switch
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
                !sets.TryGetValue(indexSetName, out var indices) || !frames.TryGetValue(mesh, out var meshFrame) || meshFrame.Surfaces.Length != 1)
            {
                continue;
            }

            if (mode == CharacterMorphMode.Brows && interval.HasKeyPair && expressionState?.UseRestoredCardBrow == true)
                interval = RestoredBrowInterval(eyes, interval.Blend) ?? interval;

            var lower = interval.First;
            var upper = interval.Last;
            float fraction = interval.Blend;
            var surface = meshFrame.Surfaces[0];
            long resumeOffset = reader.BaseStream.Position;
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
            reader.BaseStream.Position = resumeOffset;

            MorphKey? ClosedKey()
            {
                int closedIndex = (expressionState?.Eyes ?? 0) * ChannelSampleCount;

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
                int expressionBlockIndex = (int)MathF.Floor(expressionBlock);
                var points = references.Where(
                    pair => pair.Key / ChannelSampleCount == expressionBlockIndex)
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
                for (int intervalIndex = 0; intervalIndex < points.Length - 1; intervalIndex++)
                {
                    if (coordinate >= points[intervalIndex].Key && coordinate <= points[intervalIndex + 1].Key &&
                        keys.TryGetValue(points[intervalIndex].Value, out first) && keys.TryGetValue(points[intervalIndex + 1].Value, out last))
                    {
                        blend = (coordinate - points[intervalIndex].Key) / (points[intervalIndex + 1].Key - points[intervalIndex].Key);

                        return new MorphInterval(first, last, blend, true);
                    }
                }

                if (!keys.TryGetValue(points[coordinate <= points[0].Key ? 0 : points.Length - 1].Value, out first))
                {
                    return null;
                }

                last = first;

                return new MorphInterval(first, last, blend);
            }

            MorphInterval? RestoredBrowInterval(float openness, float blend)
            {
                // 524ACC reapplies the style to an already combined selector. If the XA has no pair, 5F28E0 retains the cover's brow vertices.
                int restoredBrow = unchecked((byte)(2 * browStyle * BrowExpressionsPerStyle));
                float coordinate = restoredBrow * ChannelSampleCount + openness;
                var points = references.OrderBy(pair => pair.Key).ToArray();
                for (int index = 0; index < points.Length - 1; index++)
                {
                    var first = points[index];
                    var last = points[index + 1];
                    if (first.Key % ChannelSampleCount == 0 && first.Key <= coordinate && coordinate <= last.Key &&
                        keys.TryGetValue(first.Value, out var previousFirst) && keys.TryGetValue(last.Value, out var previousLast))
                    {
                        return new MorphInterval(previousFirst, previousLast, blend, true);
                    }
                }

                return null;
            }

            void Apply(
                XxVertex[] vertices,
                MorphKey first,
                MorphKey last,
                float blend)
            {
                for (int mappingIndex = 0; mappingIndex < indices.Mesh.Length; mappingIndex++)
                {
                    int vertexIndex = indices.Mesh[mappingIndex];
                    int morph = indices.Morph[mappingIndex];
                    if (vertexIndex >= vertices.Length || morph >= first.VertexCount || morph >= last.VertexCount)
                    {
                        continue;
                    }

                    var vertex = vertices[vertexIndex];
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

                    vertices[vertexIndex] = vertex with
                    {
                        Position = position,
                        Normal = normal
                    };
                }
            }

            Vector3 Vector(MorphKey key, int vertexIndex, bool normal)
            {
                reader.BaseStream.Position = key.DataOffset + (vertexIndex + (normal ? key.VertexCount : 0)) * VectorBytes;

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
        for (int intervalIndex = 0; intervalIndex < keys.Length - 1; intervalIndex++)
        {
            if (time > keys[intervalIndex + 1].Key)
            {
                continue;
            }

            float blend = (time - keys[intervalIndex].Key) / (keys[intervalIndex + 1].Key - keys[intervalIndex].Key);
            var rotation = keys[intervalIndex].Value.Rotation.Slerp(keys[intervalIndex + 1].Value.Rotation, blend);
            var position = keys[intervalIndex].Value.Position.Lerp(keys[intervalIndex + 1].Value.Position, blend);
            var scale = keys[intervalIndex].Value.Scale.Lerp(keys[intervalIndex + 1].Value.Scale, blend);
            return new BoneKey(rotation, position, scale);
        }

        return keys[^1].Value;
    }

    private static Dictionary<string, Dictionary<int, BoneKey>> ReadTracks(BinaryReader reader, HashSet<string> names)
    {
        var tracks = new Dictionary<string, Dictionary<int, BoneKey>>(StringComparer.Ordinal);
        long resumeOffset = reader.BaseStream.Position;
        reader.BaseStream.Position = 0;
        int version = reader.ReadByte();
        reader.BaseStream.Position = resumeOffset;
        if (version >= 2 && reader.ReadByte() != 0)
        {
            for (int remainingExtensionBlocks = ReadCount(reader, 4); remainingExtensionBlocks > 0; remainingExtensionBlocks--)
            {
                global::System.IO.BinaryReader extensionReader = reader;
                int extensionPayloadBytes = ReadCount(reader, 172) * 172;
                Skip(extensionReader, extensionPayloadBytes);
            }
        }

        if (reader.ReadByte() == 0)
        {
            return tracks;
        }

        global::System.IO.BinaryReader tableReader = reader;
        int versionedTableBytes = (version == 3 ? 1024 : 512) * 108;
        Skip(tableReader, versionedTableBytes);
        for (int remainingTracks = ReadCount(reader, 12); remainingTracks > 0; remainingTracks--)
        {
            string name = ReadName(reader);
            int keyCount = ReadCount(reader, 52);
            Skip(reader, 4);
            if (!names.Contains(name))
            {
                global::System.IO.BinaryReader skippedTrackReader = reader;
                int skippedTrackBytes = keyCount * 52;
                Skip(skippedTrackReader, skippedTrackBytes);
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
                global::System.Collections.Generic.Dictionary<int, global::AAReborn.Characters.Rendering.Shared.CharacterAppearanceMotion.BoneKey> boneKeys = track;
                int storedCoordinate = keyCoordinate;
                global::Godot.Quaternion normalizedRotation = rotation.Normalized();
                global::Godot.Vector3 localPosition = ReadVector(reader);
                global::Godot.Vector3 localScale = ReadVector(reader);
                global::AAReborn.Characters.Rendering.Shared.CharacterAppearanceMotion.BoneKey boneKey = new BoneKey(normalizedRotation, localPosition, localScale);
                boneKeys.TryAdd(storedCoordinate, boneKey);
            }
            tracks.TryAdd(name, track);
        }

        return tracks;
    }

    private static Basis WithScale(Basis basis, Vector3 targetScale)
    {
        var currentScale = AxisLengths(basis);

        float xScaleRatio = currentScale.X == 0 ? 0 : targetScale.X / currentScale.X;
        float yScaleRatio = currentScale.Y == 0 ? 0 : targetScale.Y / currentScale.Y;
        float zScaleRatio = currentScale.Z == 0 ? 0 : targetScale.Z / currentScale.Z;
        var scale = new Vector3(xScaleRatio, yScaleRatio, zScaleRatio);

        return basis * Basis.FromScale(scale);
    }

    private static Vector3 AxisLengths(Basis basis)
    {
        float xLength = basis.X.Length();
        float yLength = basis.Y.Length();
        float zLength = basis.Z.Length();

        return new(xLength, yLength, zLength);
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
        int nameByteCount = ReadCount(reader, 1);
        if (nameByteCount > MaximumNameBytes)
        {
            throw new InvalidDataException("The character animation name is too long.");
        }

        byte[] nameBytes = reader.ReadBytes(nameByteCount);
        for (int i = 0; i < nameByteCount; i++)
        {
            nameBytes[i] ^= byte.MaxValue;
        }

        return Encoding.ASCII.GetString(nameBytes).TrimEnd('\0');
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
