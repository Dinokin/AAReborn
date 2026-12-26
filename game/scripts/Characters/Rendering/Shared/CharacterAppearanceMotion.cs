using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Models;
using Godot;
using static AAReborn.Characters.Rendering.Shared.NativeFace.AdjustmentMode;
using static AAReborn.Formats.Original.Models.XaAppearance;

namespace AAReborn.Characters.Rendering.Shared;

internal readonly record struct EncounterHighlightMotion(int Revision, bool Enabled);

// Openness fields are the line's limits; blink/voice playback supplies the current 0..9 values.
internal readonly record struct CharacterFaceExpression(int Eyes, float EyeOpenness, int Mouth, float MouthOpenness, bool Tears)
{
    private const float DefaultMouthWidthMaximum = 1.2f;
    private const float DefaultMouthWidthMinimum = 0.8f;

    private const int NoPreviousExpression = -1;

    // The dialogue table stores maximum coordinates, not the current blink/voice values.
    public int Brow { get; init; }

    public float MouthMinimum { get; init; }

    internal float? TimedMouthStart { get; init; }

    public int Gaze { get; init; }

    public bool NarrowEyes { get; init; }

    public float MouthWidthMaximum { get; init; } = DefaultMouthWidthMaximum;

    public float MouthWidthMinimum { get; init; } = DefaultMouthWidthMinimum;

    public float Blush { get; init; }

    public float BlushLines { get; init; }

    internal float? PhotoRightEye { get; init; }
    internal Vector2 PhotoGazeDegrees { get; init; }
    internal Vector2? PhotoRightGazeDegrees { get; init; }
    internal NativeFace.EyeAngles PhotoGaze => new(PhotoGazeDegrees, PhotoRightGazeDegrees ?? PhotoGazeDegrees);
    internal float? PhotoTongueSample { get; init; }

    public int TearMode { get; init; }

    public bool EyeHighlights { get; init; } = true;

    internal EncounterHighlightMotion? EncounterHighlights { get; init; }

    internal int PreviousEyes { get; init; } = NoPreviousExpression;

    internal int PreviousMouth { get; init; } = NoPreviousExpression;

    internal int PreviousBrow { get; init; } = NoPreviousExpression;

    internal bool UseRestoredCardBrow { get; init; }
}

internal static class CharacterAppearanceMotion
{
    private const int MaximumOpenness = 9;
    private const int ChannelSampleCount = 10;
    private const int BrowExpressionsPerStyle = 7;
    internal const int BrowStyleKeySpan = BrowExpressionsPerStyle * ChannelSampleCount;

    internal const string BrowBone = "A00_J_mayumaba";

    private static readonly AdjustmentSource[] Adjustments = [new(12, 10, OriginalCardFields.EyePosition, Move | Rotate), new(16, 14, OriginalCardFields.EyeSpacing, Move | Rotate), new(20, 18, OriginalCardFields.EyeAngle, Rotate), new(43, 41, OriginalCardFields.EyebrowAngle, Rotate), new(40, 38, OriginalCardFields.IrisWidth, Scale), new(36, 34, OriginalCardFields.IrisHeight, Scale), new(32, 30, OriginalCardFields.IrisPosition, Move)];

    public static unsafe FacePose ApplyFace(IEnumerable<XxFrame> frames, byte[]? expression, byte[]? edit, ReadOnlySpan<byte> card, CharacterFaceExpression? expressionState, float? eyeOpenness = null, float? mouthOpenness = null, bool prepareAnimation = false)
    {
        CharacterFaceAnimation.Motion? motion = null;
        var blink = new Dictionary<string, XxVertex[]>(StringComparer.Ordinal);
        Transform3D? closedBrow = null;
        var byName = new Dictionary<string, XxFrame>(StringComparer.Ordinal);

        foreach (XxFrame frame in frames)
            byName.TryAdd(frame.Name, frame);

        var locals = new Dictionary<string, Transform3D>(StringComparer.Ordinal);

        if (edit is not null)
        {
            Dictionary<string, Dictionary<int, BoneKey>> keys = ReadKeys(edit, byName.ContainsKey);

            Span<NativeFace.Adjustment> changes = stackalloc NativeFace.Adjustment[Adjustments.Length];

            foreach ((string name, Dictionary<int, BoneKey> track) in keys)
            {
                Transform3D local = byName[name].Transform;

                var count = 0;

                foreach (AdjustmentSource adjustment in Adjustments)
                {
                    if (track.TryGetValue(adjustment.FirstKeyIndex, out BoneKey first) && track.TryGetValue(adjustment.Last, out BoneKey last))
                        changes[count++] = new NativeFace.Adjustment(first, last, card[adjustment.CardFieldOffset], adjustment.Mode);
                }

                NativeFace.Adjust(ref local, changes[..count]);
                locals[name] = local;
            }
        }

        if (expression is not null)
        {
            using BinaryReader? reader = Open(expression);

            if (reader is not null)
            {
                List<CharacterFaceAnimation.MorphTrack>? tracks = prepareAnimation ? [] : null;
                ReadMorphs(reader, byName, card[OriginalCardFields.Eyebrow], blink, expressionState, eyeOpenness, mouthOpenness, tracks);

                if (byName.TryGetValue(BrowBone, out XxFrame? frame) || prepareAnimation)
                {
                    Dictionary<string, Dictionary<int, BoneKey>> browTracks = ReadTracks(reader, static name => name == BrowBone);

                    if (tracks is not null)
                        motion = BuildMotion(tracks, browTracks);

                    if (frame is not null && browTracks.TryGetValue(BrowBone, out Dictionary<int, BoneKey>? track))
                    {
                        float time = NativeFace.Runtime->BrowTime(expressionState?.Eyes ?? 0, eyeOpenness ?? MaximumOpenness, expressionState?.EyeOpenness ?? MaximumOpenness);

                        if (SamplePosition(track, time) is { } open)
                        {
                            // The face XA evaluates this brow track with the same openness as the eyelids.
                            Transform3D local = locals.GetValueOrDefault(BrowBone, frame.Transform);
                            local.Origin = open;
                            locals[BrowBone] = local;

                            if (track.TryGetValue(0, out BoneKey closed))
                            {
                                local.Origin = closed.Position;
                                closedBrow = local;
                            }
                        }
                    }
                }
            }
        }

        foreach (string eye in new[]
        {
            "A00_J_meL2", "A00_J_meR2"
        })
        {
            if (!byName.TryGetValue(eye, out XxFrame? frame))
                continue;

            Transform3D local = locals.GetValueOrDefault(eye, frame.Transform);
            NativeFace.Runtime->ScaleEye(ref local, card[OriginalCardFields.EyeWidth], card[OriginalCardFields.EyeHeight]);
            locals[eye] = local;
        }

        return new FacePose(locals, blink, closedBrow)
        {
            Motion = motion
        };
    }

    internal static CharacterFaceAnimation.Motion? ReadFaceMotion(byte[]? expression)
    {
        if (expression is null)
            return null;

        using BinaryReader? reader = Open(expression);

        if (reader is null)
            return null;

        var tracks = new List<CharacterFaceAnimation.MorphTrack>();
        ReadMorphs(reader, [], 0, collect: tracks);
        Dictionary<string, Dictionary<int, BoneKey>> brows = ReadTracks(reader, static name => name == BrowBone);

        return BuildMotion(tracks, brows);
    }

    private static CharacterFaceAnimation.Motion BuildMotion(List<CharacterFaceAnimation.MorphTrack> tracks, Dictionary<string, Dictionary<int, BoneKey>> brows)
    {
        KeyValuePair<int, Vector3>[] positions = brows.TryGetValue(BrowBone, out Dictionary<int, BoneKey>? browTrack) ? browTrack.OrderBy(pair => pair.Key).Select(pair => KeyValuePair.Create(pair.Key, pair.Value.Position)).ToArray() : [];

        return new CharacterFaceAnimation.Motion(tracks, positions);
    }

    internal static Action<int>? PrepareCatalogBrows(byte[]? motion, IEnumerable<XxFrame> faceFrames, HashSet<string> variableFrames)
    {
        if (motion is null)
            return null;

        using BinaryReader? reader = Open(motion);

        if (reader is null)
            return null;

        MorphTrack[] tracks = ReadMorphTracks(reader).ToArray();

        foreach (MorphTrack track in tracks)
        {
            if ((CharacterMorphMode)track.Mode == CharacterMorphMode.Brows)
                variableFrames.Add(track.Mesh);
        }

        var frames = new Dictionary<string, XxFrame>(StringComparer.Ordinal);

        foreach (XxFrame frame in faceFrames)
        {
            if (frame.Surfaces.Length == 1 && variableFrames.Contains(frame.Name))
                frames.TryAdd(frame.Name, frame);
        }

        var originals = frames.ToDictionary(static pair => pair.Key, static pair => (XxVertex[])pair.Value.Surfaces[0].Vertices.Clone());
        MorphTrack[] selectedTracks = Array.FindAll(tracks, track => frames.ContainsKey(track.Mesh));

        return ApplyStyle;

        void ApplyStyle(int style)
        {
            foreach ((string name, XxFrame frame) in frames)
                originals[name].CopyTo(frame.Surfaces[0].Vertices, 0);

            using BinaryReader input = Open(motion)!;
            ReadMorphs(input, frames, style, selectedTracks: selectedTracks);
        }
    }

    internal static XxVertex[] StaticMouthVertices(byte[] motion, string mesh, XxSurface surface, CharacterFaceExpression expression)
    {
        XxSurface target = surface with
        {
            Vertices = (XxVertex[])surface.Vertices.Clone()
        };

        var frame = new XxFrame(mesh, Transform3D.Identity, [target], [], []);
        using BinaryReader? reader = Open(motion);

        ReadMorphs(reader!, new Dictionary<string, XxFrame>(StringComparer.Ordinal)
        {
            [mesh] = frame
        }, 0, expressionState: expression);

        return target.Vertices;
    }

    internal static HairLength? BindHair(IEnumerable<XxFrame> frames, byte[]? motion)
    {
        if (motion is null)
            return null;

        var byName = new Dictionary<string, XxFrame>(StringComparer.Ordinal);

        foreach (XxFrame frame in frames)
            byName.TryAdd(frame.Name, frame);

        Dictionary<string, Dictionary<int, BoneKey>> keys = ReadKeys(motion, byName.ContainsKey);
        var names = new string[keys.Count];
        var scales = new NativeFace.HairScale[keys.Count];
        var count = 0;

        foreach ((string name, Dictionary<int, BoneKey> track) in keys)
        {
            // The original length control only changes scale on tracks with both endpoint keys.
            if (!track.TryGetValue(1, out BoneKey first) || !track.TryGetValue(9, out BoneKey last))
                continue;

            names[count] = name;
            scales[count++] = new NativeFace.HairScale(byName[name].Transform, first.Scale, last.Scale);
        }

        return count == 0 ? null : new HairLength(names, scales, count);
    }

    private static Dictionary<string, Dictionary<int, BoneKey>> ReadKeys(byte[] bytes, Func<string, bool> includesName)
    {
        using BinaryReader? reader = Open(bytes);

        if (reader is null)
            return [];

        var emptyFrames = new Dictionary<string, XxFrame>();
        ReadMorphs(reader, emptyFrames, 0);

        return ReadTracks(reader, includesName);
    }

    private static void ReadMorphs(BinaryReader reader, Dictionary<string, XxFrame> frames, int browStyle, Dictionary<string, XxVertex[]>? blink = null, CharacterFaceExpression? expressionState = null, float? eyeOpenness = null, float? mouthOpenness = null, List<CharacterFaceAnimation.MorphTrack>? collect = null, MorphTrack[]? selectedTracks = null)
    {
        Dictionary<MorphKey, CharacterFaceAnimation.MorphKey>? animationKeys = collect is null ? null : [];

        const int inlineKeys = 128;
        Span<NativeFace.AppearanceKey> scratch = stackalloc NativeFace.AppearanceKey[inlineKeys];

        var appearance = new NativeFace.Appearance
        {
            Style = browStyle,
            Eyes = expressionState?.Eyes ?? 0,
            Mouth = expressionState?.Mouth ?? 0,
            Brow = expressionState?.Brow ?? 0,
            EyeOpening = eyeOpenness ?? MaximumOpenness,
            EyeLimit = expressionState?.EyeOpenness ?? MaximumOpenness,
            MouthOpening = mouthOpenness ?? 0,
            MouthLimit = expressionState?.MouthOpenness ?? MaximumOpenness,
            MouthMinimum = expressionState?.MouthMinimum ?? 0
        };

        foreach (MorphTrack track in selectedTracks ?? ReadMorphTracks(reader))
        {
            var mode = (CharacterMorphMode)track.Mode;
            Dictionary<int, string> references = track.References;
            Dictionary<string, MorphKey> keys = track.Keys;
            Dictionary<string, MorphIndices> sets = track.Sets;
            string mesh = track.Mesh;
            string indexSetName = track.IndexSetName;

            if (collect is not null && mode is CharacterMorphMode.TimedMouth or CharacterMorphMode.Eyes or CharacterMorphMode.AlternateEyes or CharacterMorphMode.Mouth or CharacterMorphMode.Brows && sets.TryGetValue(indexSetName, out MorphIndices collectedIndices))
            {
                var samples = new SortedDictionary<int, CharacterFaceAnimation.MorphKey>();

                foreach ((int sampleCoordinate, string name) in references)
                {
                    if (!keys.TryGetValue(name, out MorphKey sourceKey))
                        continue;

                    if (!animationKeys!.TryGetValue(sourceKey, out CharacterFaceAnimation.MorphKey? animationKey))
                    {
                        animationKey = new CharacterFaceAnimation.MorphKey(MorphVectors(reader, sourceKey, false), MorphVectors(reader, sourceKey, true));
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

            if (!frames.TryGetValue(mesh, out XxFrame? meshFrame) || meshFrame.Surfaces.Length != 1)
                continue;

            if (!sets.TryGetValue(indexSetName, out MorphIndices indices))
                continue;

            if (references.Count > scratch.Length)
                scratch = new NativeFace.AppearanceKey[references.Count];

            var count = 0;

            foreach ((int frame, string name) in references)
                scratch[count++] = new NativeFace.AppearanceKey(frame, keys.ContainsKey(name) ? 1 : 0);

            appearance.Mode = mode;
            NativeFace.AppearanceSelection interval = NativeFace.SelectAppearance(scratch[..count], appearance);

            if (interval.First < 0)
                continue;

            if (mode == CharacterMorphMode.Brows && expressionState?.UseRestoredCardBrow == true && interval.First != interval.Last)
                interval = RestoreBrow(scratch[..count], interval, browStyle);

            MorphKey lower = keys[references[interval.First]];
            MorphKey upper = keys[references[interval.Last]];
            XxSurface surface = meshFrame.Surfaces[0];

            if (blink is not null && interval.Closed >= 0)
            {
                MorphKey closed = keys[references[interval.Closed]];

                if (!blink.TryGetValue(mesh, out XxVertex[]? closedVertices))
                    blink[mesh] = closedVertices = (XxVertex[])surface.Vertices.Clone();

                Apply(closedVertices, closed, closed, 0);
            }
            else if (blink is not null && blink.TryGetValue(mesh, out XxVertex[]? vertices))
            {
                Apply(vertices, lower, upper, interval.Blend);
            }

            Apply(surface.Vertices, lower, upper, interval.Blend);

            void Apply(XxVertex[] vertices, MorphKey first, MorphKey last, float blend)
            {
                var map = new NativeFace.VertexMap(indices.Mesh, indices.Morph, surface.MorphNormals, blend);
                NativeFace.WriteVertices(vertices, map, new NativeFace.MorphVectors(reader, first), new NativeFace.MorphVectors(reader, last));
            }
        }
    }

    private static NativeFace.AppearanceSelection RestoreBrow(ReadOnlySpan<NativeFace.AppearanceKey> keys, NativeFace.AppearanceSelection interval, int style)
    {
        // Restored cards apply the style twice with byte wraparound, keeping the cover interval's blend.
        int block = unchecked((byte)(2 * style * BrowExpressionsPerStyle));
        float time = block * ChannelSampleCount + interval.EyeCoordinate;

        for (var index = 0; index + 1 < keys.Length; index++)
        {
            NativeFace.AppearanceKey first = keys[index];
            NativeFace.AppearanceKey last = keys[index + 1];

            if (first.Time % ChannelSampleCount == 0 && first.Time <= time && time <= last.Time && first.Available != 0 && last.Available != 0)
                return interval with
                {
                    First = first.Time,
                    Last = last.Time
                };
        }

        return interval;
    }

    private static Vector3? SamplePosition(Dictionary<int, BoneKey> track, float time)
    {
        if (track.Count == 0)
            return null;

        var keys = new NativePlayback.Key[track.Count];
        CopyKeys(track, keys);
        Span<Transform3D> pose = stackalloc Transform3D[1];
        NativePlayback.Sample([new NativePlayback.Track(0, track.Count)], keys, pose, time);

        return pose[0].Origin;
    }

    private static void CopyKeys(Dictionary<int, BoneKey> track, Span<NativePlayback.Key> keys)
    {
        var index = 0;

        foreach ((int frame, BoneKey pose) in track)
            keys[index++] = new NativePlayback.Key(frame, pose);

        keys.Sort(static (left, right) => left.Frame.CompareTo(right.Frame));
    }

    internal sealed class HairLength(string[] names, NativeFace.HairScale[] scales, int count)
    {
        private readonly Dictionary<string, Transform3D> _pose = new(count, StringComparer.Ordinal);

        internal Dictionary<string, Transform3D> Sample(byte percent)
        {
            NativeFace.ScaleHair(scales.AsSpan(0, count), percent);

            for (var index = 0; index < count; index++)
                _pose[names[index]] = scales[index].Pose;

            return _pose;
        }
    }

    private readonly record struct AdjustmentSource(int FirstKeyIndex, int Last, int CardFieldOffset, NativeFace.AdjustmentMode Mode);

    internal sealed record FacePose(Dictionary<string, Transform3D> Pose, Dictionary<string, XxVertex[]> Blink, Transform3D? ClosedBrow)
    {
        internal CharacterFaceAnimation.Motion? Motion { get; init; }
    }

    internal sealed class BoneAnimation
    {
        private readonly NativePlayback.Key[] _keys = [];
        private readonly string[] _names = [];
        private readonly Transform3D[] _poses = [];
        private readonly NativePlayback.Track[] _tracks = [];

        internal BoneAnimation(IEnumerable<XxFrame> frames, byte[]? motion)
        {
            if (motion is null)
                return;

            var names = frames.Select(frame => frame.Name).ToHashSet(StringComparer.Ordinal);
            Dictionary<string, Dictionary<int, BoneKey>> tracks = ReadKeys(motion, names.Contains);

            int count = tracks.Values.Count(static track => track.Count > 0);
            _names = new string[count];
            _tracks = new NativePlayback.Track[count];
            _poses = new Transform3D[count];
            _keys = new NativePlayback.Key[tracks.Values.Sum(static track => track.Count)];
            var index = 0;
            var first = 0;

            foreach ((string name, Dictionary<int, BoneKey> keys) in tracks)
            {
                if (keys.Count == 0)
                    continue;

                _names[index] = name;
                _tracks[index++] = new NativePlayback.Track(first, keys.Count);
                CopyKeys(keys, _keys.AsSpan(first, keys.Count));
                first += keys.Count;
            }
        }

        internal int Index(string name) => Array.IndexOf(_names, name);

        internal Transform3D Sample(int track, float coordinate)
        {
            Span<Transform3D> pose = stackalloc Transform3D[1];
            NativePlayback.Sample(_tracks.AsSpan(track, 1), _keys, pose, coordinate);

            return pose[0];
        }

        internal unsafe void ApplyTongue(ref NativeFace.Tongue tongue, NativeFace.MouthInput input, NativeFace.MouthExpression* selection, NativeFace.TongueBatch batch)
        {
            fixed (NativePlayback.Track* bindings = _tracks)
            {
                fixed (NativePlayback.Key* keys = _keys)
                {
                    fixed (Transform3D* poses = _poses)
                    {
                        NativeFace.TongueBatch request = batch with
                        {
                            Motion = new NativePlayback.Appearance((nint)bindings, (nint)keys, (nint)poses, _tracks.Length, 0)
                        };

                        NativeFace.Runtime->ApplyTongue(ref tongue, input, selection, &request);
                    }
                }
            }
        }

        internal void PlaceItem(ulong model, int track, float coordinate)
        {
            NativePlayback.PlaceItem(model, _keys, _tracks[track], coordinate);
        }
    }
}