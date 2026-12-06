using AAReborn.Formats.Original.Cards;
using static AAReborn.Formats.Original.Models.XaAppearance;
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
    internal float? PhotoRightEye { get; init; }
    internal Vector2 PhotoGazeDegrees { get; init; }
    internal float? PhotoTongueSample { get; init; }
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
    private const float EyeWidthBase = 0.85f;
    private const float EyeWidthRange = 0.25f;
    private const float EyeHeightBase = 0.80f;
    private const float EyeHeightRange = 0.20f;
    private const float EyeDepthBase = 0.50f;
    private const float EyeDepthRange = 0.55f;
    private const int MaximumOpenness = 9;
    private const int ChannelSampleCount = 10;
    private const int BrowExpressionsPerStyle = 7;
    internal const int BrowStyleKeySpan = BrowExpressionsPerStyle * ChannelSampleCount;
    private const int FirstFixedBrowEyeExpression = 4;
    private const int LastFixedBrowEyeExpression = 7;
    internal sealed record FacePose(Dictionary<string, Transform3D> Pose, Dictionary<string, XxVertex[]> Blink, Transform3D? ClosedBrow);
    private readonly record struct MorphInterval(MorphKey First, MorphKey Last, float Blend, bool HasKeyPair = false);

    internal const string BrowBone = "A00_J_mayumaba";
    internal sealed class BoneAnimation
    {
        private sealed record Track(string Name, KeyValuePair<int, BoneKey>[] Keys);
        private readonly Track[] _tracks;

        internal BoneAnimation(IEnumerable<XxFrame> frames, byte[]? motion)
        {
            if (motion is null)
            {
                _tracks = [];
                return;
            }

            var names = frames.Select(
                frame => frame.Name).ToHashSet(StringComparer.Ordinal);
            var tracks = ReadKeys(motion, names.Contains);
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

    private static readonly (int FirstKeyIndex, int Last, int CardFieldOffset, bool Move, bool Rotate, bool Scale)[] Adjustments =
    [
        (12, 10, OriginalCardFields.EyePosition, true, true, false),
        (16, 14, OriginalCardFields.EyeSpacing, true, true, false),
        (20, 18, OriginalCardFields.EyeAngle, false, true, false),
        (43, 41, OriginalCardFields.EyebrowAngle, false, true, false),
        (40, 38, OriginalCardFields.IrisWidth, false, false, true),
        (36, 34, OriginalCardFields.IrisHeight, false, false, true),
        (32, 30, OriginalCardFields.IrisPosition, true, false, false),
    ];

    public static FacePose ApplyFace(
        IEnumerable<XxFrame> frames,
        byte[]? expression,
        byte[]? edit,
        ReadOnlySpan<byte> card,
        CharacterFaceExpression? expressionState,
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
            var keys = ReadKeys(edit, byName.ContainsKey);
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
                        var scale = local.Basis.AxisLengths();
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
                    card[OriginalCardFields.Eyebrow],
                    blink,
                    expressionState,
                    eyeOpenness,
                    mouthOpenness);
                if (byName.TryGetValue(BrowBone, out var frame))
                {
                    var browTracks = ReadTracks(reader, static name => name == BrowBone);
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

        float width = card[OriginalCardFields.EyeWidth] * PercentReciprocal;
        float height = card[OriginalCardFields.EyeHeight] * PercentReciprocal;
        float eyeScaleX = EyeWidthBase + width * EyeWidthRange;
        float eyeScaleY = EyeHeightBase + height * EyeHeightRange;
        float eyeScaleZ = EyeDepthBase + height * EyeDepthRange;
        Vector3 eyeScaleFactors = new Vector3(eyeScaleX, eyeScaleY, eyeScaleZ);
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

    internal static CharacterFaceAnimation.Motion? ReadFaceMotion(byte[]? expression)
    {
        if (expression is null)
            return null;

        using var reader = Open(expression);
        if (reader is null)
            return null;

        var tracks = new List<CharacterFaceAnimation.MorphTrack>();
        ReadMorphs(reader, [], 0, collect: tracks);
        var brows = ReadTracks(reader, static name => name == BrowBone);
        var positions = brows.TryGetValue(BrowBone, out var browTrack)
            ? browTrack.OrderBy(pair => pair.Key)
                .Select(pair => KeyValuePair.Create(pair.Key, pair.Value.Position)).ToArray() : [];

        return new(tracks, positions);
    }

    internal static Action<int>? PrepareCatalogBrows(byte[]? motion, IEnumerable<XxFrame> faceFrames, HashSet<string> variableFrames)
    {
        if (motion is null)
            return null;

        using var reader = Open(motion);
        if (reader is null)
            return null;

        var tracks = ReadMorphTracks(reader).ToArray();
        foreach (var track in tracks)
            if ((CharacterMorphMode)track.Mode == CharacterMorphMode.Brows)
                variableFrames.Add(track.Mesh);

        var frames = new Dictionary<string, XxFrame>(StringComparer.Ordinal);
        foreach (var frame in faceFrames)
            if (frame.Surfaces.Length == 1 && variableFrames.Contains(frame.Name))
                frames.TryAdd(frame.Name, frame);

        var originals = frames.ToDictionary(static pair => pair.Key, static pair => (XxVertex[])pair.Value.Surfaces[0].Vertices.Clone());
        var selectedTracks = Array.FindAll(tracks, track => frames.ContainsKey(track.Mesh));

        return ApplyStyle;

        void ApplyStyle(int style)
        {
            foreach (var (name, frame) in frames)
                originals[name].CopyTo(frame.Surfaces[0].Vertices, 0);

            using var input = Open(motion)!;
            ReadMorphs(input, frames, style, selectedTracks: selectedTracks);
        }
    }

    internal static XxVertex[] StaticMouthVertices(byte[] motion, string mesh, XxSurface surface, CharacterFaceExpression expression)
    {
        var target = surface with { Vertices = (XxVertex[])surface.Vertices.Clone() };
        var frame = new XxFrame(mesh, Transform3D.Identity, [target], [], []);
        using var reader = Open(motion);
        ReadMorphs(reader!, new(StringComparer.Ordinal) { [mesh] = frame }, 0, expressionState: expression);

        return target.Vertices;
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
        var keys = ReadKeys(motion, byName.ContainsKey);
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

    private static Dictionary<string, Dictionary<int, BoneKey>> ReadKeys(byte[] bytes, Func<string, bool> includesName)
    {
        using var reader = Open(bytes);
        if (reader is null)
        {
            return [];
        }

        var emptyFrames = new Dictionary<string, XxFrame>();
        ReadMorphs(reader, emptyFrames, 0);

        return ReadTracks(reader, includesName);
    }

    private static void ReadMorphs(
        BinaryReader reader,
        Dictionary<string, XxFrame> frames,
        int browStyle,
        Dictionary<string, XxVertex[]>? blink = null,
        CharacterFaceExpression? expressionState = null,
        float? eyeOpenness = null,
        float? mouthOpenness = null,
        List<CharacterFaceAnimation.MorphTrack>? collect = null,
        MorphTrack[]? selectedTracks = null)
    {
        Dictionary<MorphKey, CharacterFaceAnimation.MorphKey>? animationKeys = collect is null ? null : [];
        foreach (var track in selectedTracks ?? ReadMorphTracks(reader))
        {
            var mode = (CharacterMorphMode)track.Mode;
            var references = track.References;
            var keys = track.Keys;
            var sets = track.Sets;
            string mesh = track.Mesh;
            string indexSetName = track.IndexSetName;
            int neutral = mode switch
            {
                CharacterMorphMode.Eyes or CharacterMorphMode.AlternateEyes => MaximumOpenness,
                CharacterMorphMode.Mouth => 0,
                CharacterMorphMode.Brows => browStyle * BrowStyleKeySpan + 9,
                _ => -1
            };
            if (collect is not null && mode is CharacterMorphMode.TimedMouth or CharacterMorphMode.Eyes or CharacterMorphMode.AlternateEyes or CharacterMorphMode.Mouth or CharacterMorphMode.Brows && sets.TryGetValue(indexSetName, out var collectedIndices))
            {
                var samples = new SortedDictionary<int, CharacterFaceAnimation.MorphKey>();
                foreach (var (sampleCoordinate, name) in references)
                {
                    if (!keys.TryGetValue(name, out var sourceKey))
                    {
                        continue;
                    }

                    if (!animationKeys!.TryGetValue(sourceKey, out var animationKey))
                    {
                        var positions = new Vector3[sourceKey.VertexCount];
                        var normals = new Vector3[sourceKey.VertexCount];
                        for (int k = 0; k < positions.Length; k++)
                            positions[k] = ReadMorphVector(reader, sourceKey, k, false);

                        for (int k = 0; k < normals.Length; k++)
                            normals[k] = ReadMorphVector(reader, sourceKey, k, true);

                        animationKey = new(positions, normals);
                        animationKeys.Add(sourceKey, animationKey);
                    }

                    samples[sampleCoordinate] = animationKey;
                }
                var collectedTrack = new CharacterFaceAnimation.MorphTrack(samples)
                {
                    Mesh = mesh,
                    MeshIndices = collectedIndices.Mesh,
                    MorphIndices = collectedIndices.Morph,
                    MorphMode = mode
                };
                collect.Add(collectedTrack);
            }
            if (!frames.TryGetValue(mesh, out var meshFrame) || meshFrame.Surfaces.Length != 1)
                continue;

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
                !sets.TryGetValue(indexSetName, out var indices))
            {
                continue;
            }

            if (mode == CharacterMorphMode.Brows && interval.HasKeyPair && expressionState?.UseRestoredCardBrow == true)
                interval = RestoredBrowInterval(eyes, interval.Blend) ?? interval;

            var lower = interval.First;
            var upper = interval.Last;
            float fraction = interval.Blend;
            var surface = meshFrame.Surfaces[0];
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
                    var firstPosition = ReadMorphVector(reader, first, morph, false);
                    var lastPosition = ReadMorphVector(reader, last, morph, false);
                    var position = firstPosition.Lerp(lastPosition, blend);
                    var normal = vertex.Normal;
                    if (surface.MorphNormals)
                    {
                        var firstNormal = ReadMorphVector(reader, first, morph, true);
                        var lastNormal = ReadMorphVector(reader, last, morph, true);
                        normal = firstNormal.Lerp(lastNormal, blend);
                    }

                    vertices[vertexIndex] = vertex with
                    {
                        Position = position,
                        Normal = normal
                    };
                }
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

    private static Basis WithScale(Basis basis, Vector3 targetScale)
    {
        var currentScale = basis.AxisLengths();

        float xScaleRatio = currentScale.X == 0 ? 0 : targetScale.X / currentScale.X;
        float yScaleRatio = currentScale.Y == 0 ? 0 : targetScale.Y / currentScale.Y;
        float zScaleRatio = currentScale.Z == 0 ? 0 : targetScale.Z / currentScale.Z;
        var scale = new Vector3(xScaleRatio, yScaleRatio, zScaleRatio);

        return basis * Basis.FromScale(scale);
    }
}
