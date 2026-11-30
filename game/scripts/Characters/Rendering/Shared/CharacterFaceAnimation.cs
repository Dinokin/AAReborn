using Godot;
using AAReborn.Formats.Original.Models;
using AAReborn.Gameplay.AI;

namespace AAReborn.Characters.Rendering.Shared;

// Native morph samples are compiled once; playback changes only GPU blend weights.
internal enum CharacterMorphMode
{
    TimedMouth = 1,
    Eyes = 3,
    AlternateEyes = 4,
    Mouth = 5,
    Brows = 6
}

internal enum CharacterMorphChannel
{
    None = -1,
    Eyes = 0,
    Mouth = 1,
    Brows = 2
}

internal sealed partial class CharacterFaceAnimation
{
    internal const float OpennessCap = 8.99899959564209f;
    internal const float TimedMouthCycleFrames = 40;
    private const float FirstTimedMouthFrame = 200;
    private const float SecondTimedMouthFrame = 250;
    private const int ChannelSampleCount = 10;
    private const int ChannelBlendShapeCount = 20;
    private const int MaximumOpenness = 9;
    private const int BrowExpressionsPerStyle = 7;
    private const int FirstFixedBrowEyeExpression = 4;
    private const int LastFixedBrowEyeExpression = 7;
    private const int TransitionEndpointCount = 2;
    private const int MaximumBoneInfluences = 4;
    private const int BoneIndexBits = 8;
    private const int MeshExpressionCacheLimit = 32;
    private enum TimedMouthExpression
    {
        FirstCycle = 20,
        SecondCycle = 21
    }
    internal readonly record struct EyeTransforms(Dictionary<int, Transform3D> Bones, Transform3D Frame);
    private sealed record MorphInterval(MorphKey First, MorphKey Last, float Blend);
    private sealed record BakedVertices(Vector3[] Positions, Vector3[] Normals);
    private readonly record struct AnimatedMesh(MeshInstance3D Mesh, CharacterMorphChannel[] Channels, KeyframeMesh? Keyframes = null);

    internal sealed record MorphKey(Vector3[] Positions, Vector3[] Normals);
    internal sealed record MorphTrack(
        string Mesh,
        ushort[] MeshIndices,
        ushort[] MorphIndices,
        CharacterMorphMode MorphMode,
        SortedDictionary<int, MorphKey> Keys)
    {
        internal KeyValuePair<int, MorphKey>[] Samples { get; } = Keys.ToArray();
        internal Dictionary<int, KeyValuePair<int, MorphKey>[]> ExpressionBlocks { get; } = Keys.GroupBy(pair => pair.Key / ChannelSampleCount).ToDictionary(
            group => group.Key,
            group => group.ToArray());
    }
    internal sealed record Motion(List<MorphTrack> Tracks, KeyValuePair<int, Vector3>[] Brows);

    private readonly Dictionary<string, XxSurface[]> _sourceSurfacesByMesh;
    private readonly List<MorphTrack> _tracks;
    private readonly KeyValuePair<int, Vector3>[] _brows;
    private CharacterFaceExpression _expression;
    private readonly int _browStyle;
    private float[] _eyeSamples = [];
    private float[] _mouthSamples = [];
    private readonly List<AnimatedMesh> _meshes = [];
    private readonly List<SkinnedSurface> _skinnedSurfaces = [];
    private readonly Dictionary<StringName, CharacterMorphChannel[]> _meshChannels = [];
    private float _lastEye = float.NaN;
    private float _lastMouth = float.NaN;
    private float _lastEyeBlend = float.NaN;
    private float _lastMouthBlend = float.NaN;
    private float _lastBrowBlend = float.NaN;
    internal byte[]? ExpressionMotion { private get; init; }

    internal CharacterFaceAnimation(
        IEnumerable<XxFrame> frames,
        Motion motion,
        int browStyle,
        CharacterFaceExpression expression)
    {
        _sourceSurfacesByMesh = frames.GroupBy(
            frame => frame.Name,
            StringComparer.Ordinal).ToDictionary(
                group => group.Key,
                group => group.First().Surfaces.Select(
                    surface => surface with
                    {
                        Vertices = (XxVertex[])surface.Vertices.Clone()
                    }).ToArray(),
                StringComparer.Ordinal);
        _tracks = motion.Tracks;
        _brows = motion.Brows;
        _browStyle = browStyle;
        SelectSamples(expression);
    }

    private void SelectSamples(CharacterFaceExpression expression)
    {
        if (_eyeSamples.Length == 0 || expression.EyeOpenness != _expression.EyeOpenness)
            _eyeSamples = SampleTimes(expression.EyeOpenness, 0);

        if (_mouthSamples.Length == 0 || expression.TimedMouthStart != _expression.TimedMouthStart || expression.MouthOpenness != _expression.MouthOpenness || expression.MouthMinimum != _expression.MouthMinimum)
        {
            _mouthSamples = expression.TimedMouthStart is { } start
                ? CompleteSampleTimes([start, start + TimedMouthCycleFrames / 2, start + TimedMouthCycleFrames])
                : SampleTimes(expression.MouthOpenness, expression.MouthMinimum);
        }

        _expression = expression;
    }

    public void SelectExpression(CharacterFaceExpression expression)
    {
        SelectSamples(expression);
        _meshes.Clear();
        foreach (var surface in _skinnedSurfaces)
            AttachSkinned(surface);

        _lastEye = _lastMouth = _lastEyeBlend = _lastMouthBlend = _lastBrowBlend = float.NaN;
    }

    private bool UsesTrack(MorphTrack track)
    {
        return track.MorphMode switch
        {
            CharacterMorphMode.Mouth => !_expression.TimedMouthStart.HasValue,
            CharacterMorphMode.TimedMouth => _expression.TimedMouthStart.HasValue,
            _ => true
        };
    }

    internal static float? TimedMouthStart(int expression)
    {
        return (TimedMouthExpression)expression switch
        {
            TimedMouthExpression.FirstCycle => FirstTimedMouthFrame,
            TimedMouthExpression.SecondCycle => SecondTimedMouthFrame,
            _ => null
        };
    }

    private static float[] SampleTimes(float maximumOpenness, float minimumOpenness)
    {
        float range = Math.Min(maximumOpenness, OpennessCap) - minimumOpenness;
        var times = new SortedSet<float>
        {
            0,
            MaximumOpenness
        };
        if (range != 0)
        {
            for (int morphCoordinate = 1; morphCoordinate < MaximumOpenness; morphCoordinate++)
            {
                float time = (morphCoordinate - minimumOpenness) * MaximumOpenness / range;
                if (time > 0 && time < MaximumOpenness)
                {
                    times.Add(time);
                }
            }
        }

        return CompleteSampleTimes(times);
    }

    private static float[] CompleteSampleTimes(SortedSet<float> times)
    {
        var sampleOpennessValues = times.ToList();
        while (sampleOpennessValues.Count < ChannelSampleCount)
        {
            int largest = 0;
            for (int sampleIntervalIndex = 1; sampleIntervalIndex < sampleOpennessValues.Count - 1; sampleIntervalIndex++)
            {
                if (sampleOpennessValues[sampleIntervalIndex + 1] - sampleOpennessValues[sampleIntervalIndex] > sampleOpennessValues[largest + 1] - sampleOpennessValues[largest])
                {
                    largest = sampleIntervalIndex;
                }
            }

            global::System.Collections.Generic.List<float> opennessSamples = sampleOpennessValues;
            int midpointInsertionIndex = largest + 1;
            float midpointOpenness = (sampleOpennessValues[largest] + sampleOpennessValues[largest + 1]) * 0.5f;
            opennessSamples.Insert(midpointInsertionIndex, midpointOpenness);
        }

        return sampleOpennessValues.ToArray();
    }

    internal static float Coordinate(float openness, float maximumOpenness = MaximumOpenness, float minimumOpenness = 0)
    {
        float range = Math.Min(maximumOpenness, OpennessCap) - minimumOpenness;
        float finiteOpenness = float.IsFinite(openness) ? openness : 0;

        return minimumOpenness + range * Mathf.Clamp(finiteOpenness, 0, MaximumOpenness) * (1f / MaximumOpenness);
    }

    public Transform3D GetBrowPose(float openness, Transform3D basePose)
    {
        if (_brows.Length == 0)
        {
            return basePose;
        }

        float time = _expression.Eyes is >= FirstFixedBrowEyeExpression and <= LastFixedBrowEyeExpression ? Math.Min(_expression.EyeOpenness, OpennessCap)
            : Coordinate(openness, _expression.EyeOpenness);
        basePose.Origin = SampleBrow(time);

        return basePose;
    }

    private Vector3 SampleBrow(float time)
    {
        if (time <= _brows[0].Key)
        {
            return _brows[0].Value;
        }

        for (int browIntervalIndex = 0; browIntervalIndex < _brows.Length - 1; browIntervalIndex++)
        {
            if (time <= _brows[browIntervalIndex + 1].Key)
            {
                var firstBrowPosition = _brows[browIntervalIndex].Value;
                var last = _brows[browIntervalIndex + 1].Value;
                float fraction = (time - _brows[browIntervalIndex].Key) / (_brows[browIntervalIndex + 1].Key - _brows[browIntervalIndex].Key);

                return firstBrowPosition.Lerp(last, fraction);
            }
        }

        return _brows[^1].Value;
    }

    // The callback supplies the same baked model-space transforms as CharacterModel.AddMeshes,
    // with the native brow track evaluated at the requested eye openness.
    public void Attach(
        MeshInstance3D instance,
        XxFrame frame,
        Dictionary<int, Transform3D> bones,
        Transform3D openFrame,
        Func<float, EyeTransforms>? transformsForEye = null)
    {
        if (instance.Mesh is not ArrayMesh original || !_sourceSurfacesByMesh.TryGetValue(frame.Name, out var surfaces) ||
            surfaces.Length != 1 || original.GetSurfaceCount() != 1)
        {
            return;
        }

        var tracks = _tracks.Where(track => track.Mesh == frame.Name).ToArray();
        if (instance.Skin is not null)
        {
            if (tracks.Length > 0)
            {
                var surface = new SkinnedSurface(instance, original, surfaces[0], tracks);
                if (ExpressionMotion is not null)
                {
                    surface.Keyframes = KeyframeMesh.Create(surface, _browStyle);
                    _skinnedSurfaces.Add(surface);
                }

                AttachSkinned(surface);
            }

            return;
        }

        bool morphs = tracks.Any(UsesTrack);
        bool browMoves = false;
        if (transformsForEye is not null && _brows.Length > 0)
        {
            var closed = transformsForEye(0);
            browMoves = closed.Frame != openFrame || closed.Bones.Any(
                pair =>
                !bones.TryGetValue(pair.Key, out var transform) || transform != pair.Value);
        }
        if (!morphs && !browMoves)
        {
            return;
        }

        // Godot packs morph normals as unit directions, so normal deltas lose their
        // magnitude (even a zero delta becomes a direction). Store absolute targets.
        // Eye and mouth weights each sum to one: normalized blending contributes
        // -baseline + eyeTarget + mouthTarget, retaining independent channels.
        var mesh = new ArrayMesh
        {
            BlendShapeMode = Mesh.BlendShapeMode.Normalized
        };
        for (int blendShapeIndex = 0; blendShapeIndex < ChannelBlendShapeCount; blendShapeIndex++)
        {
            global::Godot.ArrayMesh morphMesh = mesh;
            global::Godot.StringName blendShapeName = blendShapeIndex < ChannelSampleCount ? $"NativeEye{blendShapeIndex}" : $"NativeMouth{blendShapeIndex - ChannelSampleCount}";
            morphMesh.AddBlendShape(blendShapeName);
        }

        using var arrays = original.SurfaceGetArrays(0);
        var shapes = new Godot.Collections.Array<Godot.Collections.Array>();
        for (int blendShapeIndex = 0; blendShapeIndex < ChannelBlendShapeCount; blendShapeIndex++)
        {
            float eyes = blendShapeIndex < ChannelSampleCount ? _eyeSamples[blendShapeIndex] : MaximumOpenness;
            float mouth = blendShapeIndex >= ChannelSampleCount ? _mouthSamples[blendShapeIndex - ChannelSampleCount] : 0;
            var vertices = Sample(
                frame.Name,
                0,
                eyes,
                mouth);
            var transforms = blendShapeIndex < ChannelSampleCount && transformsForEye is not null
                ? transformsForEye(eyes) : new EyeTransforms(bones, openFrame);
            var baked = Bake(vertices, transforms.Bones, transforms.Frame);
            Vector3[] positions = baked.Positions;
            Vector3[] normals = baked.Normals;

            var shape = new Godot.Collections.Array();
            shape.Resize((int)Mesh.ArrayType.Max);
            shape[(int)Mesh.ArrayType.Vertex] = positions;
            shape[(int)Mesh.ArrayType.Normal] = normals;
            shapes.Add(shape);
        }
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, shapes);
        global::Godot.ArrayMesh morphMeshWithSurface = mesh;
        global::Godot.Material sourceMaterial = original.SurfaceGetMaterial(0);
        morphMeshWithSurface.SurfaceSetMaterial(0, sourceMaterial);
        instance.Mesh = mesh;
        _meshes.Add(new(instance, []));
        _meshChannels[instance.Name] = [];
        _lastEye = _lastMouth = float.NaN;
    }

    public void Retarget(IEnumerable<MeshInstance3D> meshes)
    {
        _meshes.Clear();
        foreach (var mesh in meshes)
            if (_meshChannels.TryGetValue(mesh.Name, out var channels) && mesh.GetBlendShapeCount() == Math.Max(1, channels.Length) * ChannelBlendShapeCount)
                _meshes.Add(new(mesh, channels));

        _lastEye = _lastMouth = float.NaN;
        _lastEyeBlend = _lastMouthBlend = _lastBrowBlend = float.NaN;
    }

    private static CharacterMorphChannel Channel(CharacterMorphMode morphMode)
    {
        return morphMode switch
        {
            CharacterMorphMode.Eyes or CharacterMorphMode.AlternateEyes => CharacterMorphChannel.Eyes,
            CharacterMorphMode.Mouth or CharacterMorphMode.TimedMouth => CharacterMorphChannel.Mouth,
            CharacterMorphMode.Brows => CharacterMorphChannel.Brows,
            _ => CharacterMorphChannel.None
        };
    }

    private int ExpressionIndex(CharacterMorphChannel channel, bool usePreviousExpression)
    {
        return channel switch
        {
            CharacterMorphChannel.Eyes => usePreviousExpression && _expression.PreviousEyes >= 0 ? _expression.PreviousEyes : _expression.Eyes,
            CharacterMorphChannel.Mouth => usePreviousExpression && _expression.PreviousMouth >= 0 ? _expression.PreviousMouth : _expression.Mouth,
            CharacterMorphChannel.None or CharacterMorphChannel.Brows => _browStyle * BrowExpressionsPerStyle + (usePreviousExpression && _expression.PreviousBrow >= 0 ? _expression.PreviousBrow : _expression.Brow),
            _ => _browStyle * BrowExpressionsPerStyle + (usePreviousExpression && _expression.PreviousBrow >= 0 ? _expression.PreviousBrow : _expression.Brow),
        };
    }

    private MorphInterval? TransitionKeys(MorphTrack track, float coordinate, bool usePreviousExpression)
    {
        if (track.MorphMode == CharacterMorphMode.TimedMouth)
            return Interval(track, null, coordinate);

        var channel = Channel(track.MorphMode);
        int currentExpressionIndex = ExpressionIndex(channel, false);
        float currentTime = currentExpressionIndex * ChannelSampleCount + coordinate;
        var interval = Interval(track, currentExpressionIndex, currentTime);
        if (interval is null)
        {
            int neutral = channel == CharacterMorphChannel.Brows ? _browStyle * BrowExpressionsPerStyle : 0;
            float neutralTime = neutral * ChannelSampleCount + coordinate;
            interval = Interval(track, neutral, neutralTime);
            if (interval is null)
            {
                return null;
            }
        }
        if (!usePreviousExpression)
        {
            return interval;
        }

        int old = ExpressionIndex(channel, true);
        // Native 610B60/610350/60FD00 reuse the CURRENT interval fraction
        // when interpolating the previous expression's pair of keys.
        float previousTime = old * ChannelSampleCount + coordinate;
        var previousInterval = Interval(track, old, previousTime);
        if (previousInterval is not null)
        {
            interval = interval with
            {
                First = previousInterval.First,
                Last = previousInterval.Last
            };
        }

        return interval;
    }

    private readonly record struct ChannelExpression(int Current, int Previous, float Maximum, float Minimum);
    private readonly record struct MeshExpression(ChannelExpression Eyes, ChannelExpression Mouth, ChannelExpression Brows, bool TimedMouth);

    private sealed class ChannelTracks(CharacterMorphChannel channel, MorphTrack[] tracks)
    {
        internal CharacterMorphChannel Channel { get; } = channel;
        internal MorphTrack[] Tracks { get; } = tracks;
        internal ChannelExpression LastExpression { get; set; }
        internal Godot.Collections.Array<Godot.Collections.Array>? LastShapes { get; set; }
    }

    private sealed class MorphLayout
    {
        internal CharacterMorphChannel[] Channels { get; }
        internal ChannelTracks[] Groups { get; }
        internal CharacterMorphChannel[] VertexOwners { get; }

        internal MorphLayout(MorphTrack[] tracks, int vertexCount)
        {
            Groups = tracks.GroupBy(track => Channel(track.MorphMode))
                .OrderBy(group => group.Key)
                .Select(CreateGroup)
                .ToArray();
            Channels = Array.ConvertAll(Groups, group => group.Channel);
            VertexOwners = new CharacterMorphChannel[vertexCount];
            Array.Fill(VertexOwners, CharacterMorphChannel.None);
            foreach (var track in tracks)
                foreach (int vertex in track.MeshIndices)
                    if (vertex < vertexCount)
                        VertexOwners[vertex] = Channel(track.MorphMode);

            static ChannelTracks CreateGroup(IGrouping<CharacterMorphChannel, MorphTrack> group)
            {
                return new(group.Key, group.ToArray());
            }
        }
    }

    private sealed class SkinnedSurface
    {
        internal MeshInstance3D Instance { get; }
        internal ArrayMesh Original { get; }
        internal XxSurface Source { get; }
        internal string FrameName { get; }
        internal Vector3[] Positions { get; }
        internal Vector3[] Normals { get; }
        internal Godot.Collections.Array Arrays { get; }
        internal MorphLayout Ordinary { get; }
        internal MorphLayout Timed { get; }
        internal KeyframeMesh? Keyframes { get; set; }
        internal Dictionary<MeshExpression, ArrayMesh> Meshes { get; } = [];
        internal Queue<MeshExpression> CacheOrder { get; } = [];

        internal SkinnedSurface(MeshInstance3D instance, ArrayMesh original, XxSurface source, MorphTrack[] tracks)
        {
            Instance = instance;
            Original = original;
            Source = source;
            FrameName = tracks[0].Mesh;
            Positions = Array.ConvertAll(source.Vertices, vertex => vertex.Position);
            Normals = Array.ConvertAll(source.Vertices, vertex => vertex.Normal.Normalized());
            Arrays = original.SurfaceGetArrays(0);
            Arrays[(int)Mesh.ArrayType.Vertex] = Positions;
            Arrays[(int)Mesh.ArrayType.Normal] = Normals;
            var ordinaryTracks = tracks.Where(track => track.MorphMode != CharacterMorphMode.TimedMouth).ToArray();
            Ordinary = new(ordinaryTracks, source.Vertices.Length);
            Timed = tracks.Any(track => track.MorphMode is CharacterMorphMode.Mouth or CharacterMorphMode.TimedMouth)
                ? new(tracks.Where(track => track.MorphMode != CharacterMorphMode.Mouth).ToArray(), source.Vertices.Length)
                : Ordinary;
        }
    }

    private ChannelExpression ChannelPose(CharacterMorphChannel channel)
    {
        if (channel == CharacterMorphChannel.Mouth && _expression.TimedMouthStart is { } start)
            return new(0, 0, start, 0);

        float maximum = channel == CharacterMorphChannel.Mouth ? _expression.MouthOpenness : _expression.EyeOpenness;
        float minimum = channel == CharacterMorphChannel.Mouth ? _expression.MouthMinimum : 0;

        return new(ExpressionIndex(channel, false), ExpressionIndex(channel, true), maximum, minimum);
    }

    private void AttachSkinned(SkinnedSurface surface)
    {
        var layout = _expression.TimedMouthStart.HasValue ? surface.Timed : surface.Ordinary;
        if (surface.Keyframes is { } keyframes && keyframes.Select(this))
        {
            if (surface.Instance.Mesh != keyframes.Mesh)
            {
                surface.Instance.Mesh = keyframes.Mesh;
                keyframes.ResetWeights();
            }
            _meshes.Add(new(surface.Instance, layout.Channels, keyframes));

            return;
        }

        bool timed = layout != surface.Ordinary;
        var mouth = layout.Channels.Contains(CharacterMorphChannel.Mouth) ? ChannelPose(CharacterMorphChannel.Mouth) : default;
        if (timed && layout.Groups.Length == 0)
            mouth = new(_expression.Mouth, 0, _expression.MouthOpenness, _expression.MouthMinimum);

        var expression = new MeshExpression(
            layout.Channels.Contains(CharacterMorphChannel.Eyes) ? ChannelPose(CharacterMorphChannel.Eyes) : default,
            mouth,
            layout.Channels.Contains(CharacterMorphChannel.Brows) ? ChannelPose(CharacterMorphChannel.Brows) : default,
            timed);
        if (!surface.Meshes.TryGetValue(expression, out var mesh))
        {
            mesh = layout.Groups.Length == 0 ? StaticSkinnedMesh(surface, timed) : CompileSkinnedMesh(surface, layout);
            if (ExpressionMotion is not null)
            {
                if (surface.Meshes.Count == MeshExpressionCacheLimit)
                    surface.Meshes.Remove(surface.CacheOrder.Dequeue());

                surface.Meshes.Add(expression, mesh);
                surface.CacheOrder.Enqueue(expression);
            }
        }

        if (surface.Instance.Mesh != mesh)
            surface.Instance.Mesh = mesh;

        if (layout.Groups.Length > 0)
        {
            _meshes.Add(new(surface.Instance, layout.Channels));
            _meshChannels[surface.Instance.Name] = layout.Channels;
        }
    }

    private ArrayMesh StaticSkinnedMesh(SkinnedSurface surface, bool timed)
    {
        if (!timed || ExpressionMotion is null)
            return surface.Original;

        // A replacement XA can omit the timed track for a mouth mesh. The static face then supplies its ordinary mouth at minimum openness.
        var vertices = CharacterAppearanceMotion.StaticMouthVertices(ExpressionMotion, surface.FrameName, surface.Source, _expression);
        using var arrays = surface.Arrays.Duplicate();
        arrays[(int)Mesh.ArrayType.Vertex] = Array.ConvertAll(vertices, vertex => vertex.Position);
        arrays[(int)Mesh.ArrayType.Normal] = Array.ConvertAll(vertices, vertex => vertex.Normal.Normalized());
        var mesh = new ArrayMesh { BlendShapeMode = surface.Original.BlendShapeMode };
        var shapes = new Godot.Collections.Array<Godot.Collections.Array>();
        if (surface.Original.GetBlendShapeCount() > 0)
        {
            mesh.AddBlendShape(surface.Original.GetBlendShapeName(0));
            using var blink = new Godot.Collections.Array();
            blink.Resize((int)Mesh.ArrayType.Max);
            blink[(int)Mesh.ArrayType.Vertex] = arrays[(int)Mesh.ArrayType.Vertex];
            blink[(int)Mesh.ArrayType.Normal] = arrays[(int)Mesh.ArrayType.Normal];
            shapes.Add(blink);
        }

        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, shapes);
        mesh.SurfaceSetMaterial(0, surface.Original.SurfaceGetMaterial(0));

        return mesh;
    }

    private ArrayMesh CompileSkinnedMesh(SkinnedSurface surface, MorphLayout layout)
    {
        var mesh = new ArrayMesh { BlendShapeMode = Mesh.BlendShapeMode.Normalized };
        var shapes = new Godot.Collections.Array<Godot.Collections.Array>();
        foreach (var group in layout.Groups)
        {
            for (int endpoint = 0; endpoint < TransitionEndpointCount; endpoint++)
                for (int knot = 0; knot < ChannelSampleCount; knot++)
                    mesh.AddBlendShape($"NativeChannel{(int)group.Channel}_{endpoint}_{knot}");

            var pose = ChannelPose(group.Channel);
            var targets = group.LastShapes;
            if (targets is null || group.LastExpression != pose)
            {
                targets = CompileChannel(surface, layout, group);
                if (ExpressionMotion is not null && layout.Groups.Length > 1)
                {
                    group.LastExpression = pose;
                    group.LastShapes = targets;
                }
            }

            shapes.AddRange(targets);
        }

        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, surface.Arrays, shapes);
        mesh.SurfaceSetMaterial(0, surface.Original.SurfaceGetMaterial(0));

        return mesh;
    }

    private Godot.Collections.Array<Godot.Collections.Array> CompileChannel(SkinnedSurface surface, MorphLayout layout, ChannelTracks group)
    {
        var shapes = new Godot.Collections.Array<Godot.Collections.Array>();
        var positions = new Vector3[surface.Positions.Length];
        var normals = new Vector3[surface.Normals.Length];
        for (int endpoint = 0; endpoint < TransitionEndpointCount; endpoint++)
        {
            for (int knot = 0; knot < ChannelSampleCount; knot++)
            {
                float coordinate = group.Channel == CharacterMorphChannel.Mouth ? MouthCoordinate(_mouthSamples[knot]) : Coordinate(_eyeSamples[knot], _expression.EyeOpenness);
                surface.Positions.CopyTo(positions, 0);
                surface.Normals.CopyTo(normals, 0);
                foreach (var track in group.Tracks)
                {
                    if (TransitionKeys(track, coordinate, endpoint == 0) is not { } interval)
                        continue;

                    for (int mapping = 0; mapping < track.MeshIndices.Length; mapping++)
                    {
                        int vertex = track.MeshIndices[mapping];
                        int morph = track.MorphIndices[mapping];
                        if (vertex >= positions.Length || layout.VertexOwners[vertex] != group.Channel || morph >= interval.First.Positions.Length || morph >= interval.Last.Positions.Length)
                            continue;

                        positions[vertex] = interval.First.Positions[morph].Lerp(interval.Last.Positions[morph], interval.Blend);
                        if (surface.Source.MorphNormals)
                            normals[vertex] = interval.First.Normals[morph].Lerp(interval.Last.Normals[morph], interval.Blend).Normalized();
                    }
                }

                using var shape = new Godot.Collections.Array();
                shape.Resize((int)Mesh.ArrayType.Max);
                shape[(int)Mesh.ArrayType.Vertex] = positions;
                shape[(int)Mesh.ArrayType.Normal] = normals;
                shapes.Add(shape);
            }
        }

        return shapes;
    }

    // CPU oracle follows native record order and overwrites shared indices.
    internal XxVertex[] SampleTransition(
        string mesh,
        int surfaceIndex,
        float eyes,
        float mouth,
        float eyeBlend,
        float mouthBlend,
        float browBlend)
    {
        var sourceSurface = _sourceSurfacesByMesh[mesh][surfaceIndex];
        var vertices = (XxVertex[])sourceSurface.Vertices.Clone();
        foreach (var track in _tracks)
        {
            if (track.Mesh != mesh || !UsesTrack(track))
                continue;

            var channel = Channel(track.MorphMode);
            float coordinate = channel == CharacterMorphChannel.Mouth ? MouthCoordinate(mouth)
                : Coordinate(eyes, _expression.EyeOpenness);
            if (TransitionKeys(track, coordinate, false) is not { } interval ||
                TransitionKeys(track, coordinate, true) is not { } previousInterval)
            {
                continue;
            }

            var (firstCurrentKey, last, fraction) = interval;
            var (previousFirst, previousLast, previousFraction) = previousInterval;
            float channelProgress = channel switch
            {
                CharacterMorphChannel.Eyes => eyeBlend,
                CharacterMorphChannel.Mouth => mouthBlend,
                CharacterMorphChannel.None or CharacterMorphChannel.Brows => browBlend,
                _ => browBlend
            };
            float progress = Mathf.Clamp(channelProgress, 0, 1);
            for (int indexMapEntry = 0; indexMapEntry < track.MeshIndices.Length; indexMapEntry++)
            {
                int vertex = track.MeshIndices[indexMapEntry], morph = track.MorphIndices[indexMapEntry];
                if (vertex >= vertices.Length || morph >= firstCurrentKey.Positions.Length || morph >= last.Positions.Length ||
                    morph >= previousFirst.Positions.Length || morph >= previousLast.Positions.Length)
                {
                    continue;
                }

                var previousPosition = previousFirst.Positions[morph].Lerp(previousLast.Positions[morph], previousFraction);
                var currentPosition = firstCurrentKey.Positions[morph].Lerp(last.Positions[morph], fraction);
                var position = previousPosition.Lerp(currentPosition, progress);
                var normal = vertices[vertex].Normal;
                if (sourceSurface.MorphNormals)
                {
                    var previousNormal = previousFirst.Normals[morph].Lerp(previousLast.Normals[morph], previousFraction);
                    var currentNormal = firstCurrentKey.Normals[morph].Lerp(last.Normals[morph], fraction);
                    normal = previousNormal.Lerp(currentNormal, progress);
                }
                vertices[vertex] = vertices[vertex] with
                {
                    Position = position,
                    Normal = normal,
                };
            }
        }

        return vertices;
    }

    internal XxVertex[] Sample(
        string mesh,
        int surfaceIndex,
        float eyeOpenness,
        float mouthOpenness)
    {
        var surface = _sourceSurfacesByMesh[mesh][surfaceIndex];
        var vertices = (XxVertex[])surface.Vertices.Clone();
        foreach (var track in _tracks)
        {
            if (track.Mesh != mesh || !UsesTrack(track))
            {
                continue;
            }

            int expression = track.MorphMode switch
            {
                CharacterMorphMode.Eyes or CharacterMorphMode.AlternateEyes => _expression.Eyes,
                CharacterMorphMode.Mouth => _expression.Mouth,
                CharacterMorphMode.Brows => _browStyle * BrowExpressionsPerStyle + _expression.Brow,
                _ => 0,
            };
            float coordinate = track.MorphMode == CharacterMorphMode.Mouth
                ? Coordinate(mouthOpenness, _expression.MouthOpenness, _expression.MouthMinimum)
                : Coordinate(eyeOpenness, _expression.EyeOpenness);
            float time = expression * ChannelSampleCount + coordinate;
            var interval = track.MorphMode == CharacterMorphMode.TimedMouth
                ? Interval(track, null, mouthOpenness)
                : Interval(track, expression, time);
            if (interval is null)
            {
                // Match the static loader's neutral fallback for unsupported expression blocks.
                int neutral = track.MorphMode == CharacterMorphMode.Brows ? _browStyle * BrowExpressionsPerStyle : 0;
                int neutralOpenness = track.MorphMode == CharacterMorphMode.Mouth ? 0 : MaximumOpenness;
                float neutralTime = neutral * ChannelSampleCount + Coordinate(neutralOpenness);
                interval = Interval(track, neutral, neutralTime);
                if (interval is null)
                {
                    continue;
                }
            }
            var (firstMorphKey, last, blend) = interval;
            for (int indexMapEntry = 0; indexMapEntry < track.MeshIndices.Length; indexMapEntry++)
            {
                int meshVertexIndex = track.MeshIndices[indexMapEntry], morph = track.MorphIndices[indexMapEntry];
                if (meshVertexIndex >= vertices.Length || morph >= firstMorphKey.Positions.Length || morph >= last.Positions.Length)
                {
                    continue;
                }

                var vertex = vertices[meshVertexIndex];
                vertices[meshVertexIndex] = vertex with
                {
                    Position = firstMorphKey.Positions[morph].Lerp(last.Positions[morph], blend),
                    Normal = surface.MorphNormals ? firstMorphKey.Normals[morph].Lerp(last.Normals[morph], blend) : vertex.Normal,
                };
            }
        }

        return vertices;
    }

    private float MouthCoordinate(float mouth)
    {
        return _expression.TimedMouthStart.HasValue ? mouth : Coordinate(mouth, _expression.MouthOpenness, _expression.MouthMinimum);
    }

    private static MorphInterval? Interval(
        MorphTrack track,
        int? expression,
        float time)
    {
        MorphKey firstKey;
        MorphKey last;
        float blend = 0;
        var block = expression is { } index ? track.ExpressionBlocks.GetValueOrDefault(index) : track.Samples;
        if (block is not { Length: > 0 })
        {
            return null;
        }

        firstKey = last = block[0].Value;
        for (int keyIntervalIndex = 0; keyIntervalIndex < block.Length - 1; keyIntervalIndex++)
        {
            if (time >= block[keyIntervalIndex].Key && time <= block[keyIntervalIndex + 1].Key)
            {
                firstKey = block[keyIntervalIndex].Value;
                last = block[keyIntervalIndex + 1].Value;
                blend = (time - block[keyIntervalIndex].Key) / (block[keyIntervalIndex + 1].Key - block[keyIntervalIndex].Key);

                return new MorphInterval(firstKey, last, blend);
            }
        }

        if (time >= block[^1].Key)
        {
            firstKey = last = block[^1].Value;
        }

        return new MorphInterval(firstKey, last, blend);
    }

    public void Apply(
        float eyeOpenness,
        float mouthOpenness,
        float eyeBlend = 1,
        float mouthBlend = 1,
        float browBlend = 1)
    {
        float eyes = Mathf.Clamp(eyeOpenness, 0, MaximumOpenness);
        float mouth = Mathf.Clamp(mouthOpenness, _mouthSamples[0], _mouthSamples[^1]);
        bool eyeChanged = eyes != _lastEye, mouthChanged = mouth != _lastMouth;
        bool blendsChanged = eyeBlend != _lastEyeBlend || mouthBlend != _lastMouthBlend || browBlend != _lastBrowBlend;
        if (!eyeChanged && !mouthChanged && !blendsChanged)
        {
            return;
        }

        var eyeSample = OpennessBlend(eyes, _eyeSamples);
        var mouthSample = OpennessBlend(mouth, _mouthSamples);
        var pose = new FaceBlend(new(eyeSample, Mathf.Clamp(eyeBlend, 0, 1)), new(mouthSample, Mathf.Clamp(mouthBlend, 0, 1)), new(eyeSample, Mathf.Clamp(browBlend, 0, 1)));
        foreach (var (mesh, channels, keyframes) in _meshes)
        {
            if (keyframes is not null)
            {
                keyframes.Apply(mesh, pose);

                continue;
            }
            if (channels.Length > 0)
            {
                for (int slot = 0; slot < channels.Length; slot++)
                {
                    var channel = pose.For(channels[slot]);
                    int firstShape = slot * ChannelBlendShapeCount;
                    SetWeights(mesh, firstShape, channel.Openness, 1 - channel.Progress);
                    SetWeights(mesh, firstShape + ChannelSampleCount, channel.Openness, channel.Progress);
                }
                continue;
            }
            if (eyeChanged)
                SetWeights(mesh, 0, eyeSample);

            if (mouthChanged)
                SetWeights(mesh, ChannelSampleCount, mouthSample);
        }
        _lastEye = eyes;
        _lastMouth = mouth;
        _lastEyeBlend = eyeBlend;
        _lastMouthBlend = mouthBlend;
        _lastBrowBlend = browBlend;
    }

    private readonly record struct SampleBlend(int Lower, float Fraction);
    private readonly record struct ChannelBlend(SampleBlend Openness, float Progress);

    private readonly record struct FaceBlend(ChannelBlend Eyes, ChannelBlend Mouth, ChannelBlend Brows)
    {
        internal ChannelBlend For(CharacterMorphChannel channel)
        {
            return channel switch
            {
                CharacterMorphChannel.Eyes => Eyes,
                CharacterMorphChannel.Mouth => Mouth,
                CharacterMorphChannel.None or CharacterMorphChannel.Brows => Brows,
                _ => throw new ArgumentOutOfRangeException(nameof(channel))
            };
        }
    }

    private static SampleBlend OpennessBlend(float openness, float[] times)
    {
        int lowerSampleIndex = 0;
        while (lowerSampleIndex < ChannelSampleCount - 2 && openness > times[lowerSampleIndex + 1])
            lowerSampleIndex++;

        float range = times[lowerSampleIndex + 1] - times[lowerSampleIndex];

        return new(lowerSampleIndex, range > 0 ? (openness - times[lowerSampleIndex]) / range : 0);
    }

    private static void SetWeights(MeshInstance3D mesh, int firstBlendShapeIndex, SampleBlend sample, float endpointWeight = 1)
    {
        for (int sampleIndex = 0; sampleIndex < ChannelSampleCount; sampleIndex++)
        {
            int blendShapeIndex = firstBlendShapeIndex + sampleIndex;
            float blendShapeWeight = endpointWeight * (sampleIndex == sample.Lower ? 1 - sample.Fraction : sampleIndex == sample.Lower + 1 ? sample.Fraction : 0);
            mesh.SetBlendShapeValue(blendShapeIndex, blendShapeWeight);
        }
    }

    private static BakedVertices Bake(
        XxVertex[] vertices,
        Dictionary<int, Transform3D> bones,
        Transform3D frame)
    {
        var positions = new Vector3[vertices.Length];
        var normals = new Vector3[vertices.Length];
        for (int vertexIndex = 0; vertexIndex < vertices.Length; vertexIndex++)
        {
            var vertex = vertices[vertexIndex];
            float total = 0;
            for (int influenceIndex = 0; influenceIndex < MaximumBoneInfluences; influenceIndex++)
            {
                int bone = (byte)(vertex.BoneIndices >> (BoneIndexBits * influenceIndex));
                float influenceWeight = influenceIndex == MaximumBoneInfluences - 1 ? 1 - vertex.Weights.X - vertex.Weights.Y - vertex.Weights.Z : vertex.Weights[influenceIndex];
                if (bone == byte.MaxValue || influenceWeight <= 0 || !bones.TryGetValue(bone, out var transform))
                {
                    continue;
                }

                positions[vertexIndex] += (transform * vertex.Position) * influenceWeight;
                normals[vertexIndex] += (transform.Basis * vertex.Normal) * influenceWeight;
                total += influenceWeight;
            }
            positions[vertexIndex] = total > 0 ? positions[vertexIndex] / total : frame * vertex.Position;
            normals[vertexIndex] = (total > 0 ? normals[vertexIndex] : frame.Basis * vertex.Normal).Normalized();
        }

        return new BakedVertices(positions, normals);
    }
}

// 0x60EFC0/0x60F010 defaults and 0x611220/0x611330 scheduler. Random values retain
// the original CRT range; the replacement's seed and invocation cadence may differ.
internal sealed class NativeBlink
{
    private enum BlinkState
    {
        Opening = -1,
        Waiting = 0,
        Closing = 1
    }

    private const int RandomMaximum = 0x7fff;
    private const int RepeatDivisor = 0x2aaa;
    private const int DurationDivisor = 0x28f;
    private const int MinimumDurationMilliseconds = 150;
    private const int MillisecondsPerSecond = 1000;
    private const int MaximumOpenness = 9;
    private readonly Func<int> _random;
    private double _clock;
    private BlinkState _state = BlinkState.Closing;
    private int _duration;
    private int _due;
    private int _repeat;

    public NativeBlink(Func<int>? random = null)
    {
        _random = random ?? CampusRandom.DrawPresentation;
        _duration = NextDuration();
        _due = _duration;
        _repeat = _random() / RepeatDivisor + 1;
    }

    public float Update(double delta)
    {
        _clock += Math.Max(0, delta) * MillisecondsPerSecond;
        int nowMilliseconds = (int)Math.Min(_clock, int.MaxValue);
        int remaining = _due - nowMilliseconds;
        float fraction = Math.Max(remaining, 0) / (float)_duration;
        float rawOpenness = _state switch
        {
            BlinkState.Waiting => MaximumOpenness,
            BlinkState.Closing => MaximumOpenness * fraction,
            BlinkState.Opening => MaximumOpenness * (1 - fraction),
            _ => MaximumOpenness * (1 - fraction)
        };
        float openness = Mathf.Clamp(rawOpenness, 0, MaximumOpenness);
        if (nowMilliseconds <= _due)
        {
            return openness;
        }

        switch (_state)
        {
            case BlinkState.Opening:
                ScheduleWait(nowMilliseconds);
                break;
            case BlinkState.Waiting:
                BeginClosing(nowMilliseconds);
                break;
            case BlinkState.Closing:
                if (--_repeat < 1)
                {
                    BeginOpening(nowMilliseconds);
                }
                break;
            default:
                return openness;
        }

        return openness;
    }

    private void ScheduleWait(int now)
    {
        const int scale = 30;
        const int waitMultiplierMilliseconds = 200;
        int waitDrawBucket = _random() / (RandomMaximum / scale);
        float normalizedWaitBucket = waitDrawBucket / (float)scale;
        _due = now + (int)((2 - normalizedWaitBucket) * normalizedWaitBucket * scale) * waitMultiplierMilliseconds;
        _state = BlinkState.Waiting;
    }

    private void BeginClosing(int now)
    {
        _duration = NextDuration();
        _due = now + _duration;
        _repeat = _random() / RepeatDivisor + 1;
        _state = BlinkState.Closing;
    }

    private void BeginOpening(int now)
    {
        _duration = NextDuration();
        _due = now + _duration;
        _state = BlinkState.Opening;
    }

    private int NextDuration()
    {
        return _random() / DurationDivisor + MinimumDurationMilliseconds;
    }
}
