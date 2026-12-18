using AAReborn.Formats.Original.Models;
using AAReborn.Gameplay.AI;
using Godot;
using Godot.Collections;
using Array = System.Array;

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
    private readonly int _browStyle;
    private readonly KeyValuePair<int, Vector3>[] _brows;
    private readonly List<AnimatedMesh> _meshes = [];
    private readonly List<SkinnedSurface> _skinnedSurfaces = [];

    private readonly System.Collections.Generic.Dictionary<string, XxSurface[]> _sourceSurfacesByMesh;
    private readonly System.Collections.Generic.Dictionary<string, MorphTrack[]> _tracksByMesh;
    private CharacterFaceExpression _expression;
    private float[] _eyeSamples = [];
    private float _lastBrowBlend = float.NaN;
    private float _lastEye = float.NaN;
    private float _lastEyeBlend = float.NaN;
    private float _lastMouth = float.NaN;
    private float _lastMouthBlend = float.NaN;
    private FaceBlend _lastPose;
    private float[] _mouthSamples = [];

    internal CharacterFaceAnimation(IEnumerable<XxFrame> frames, Motion motion, int browStyle, CharacterFaceExpression expression)
    {
        _sourceSurfacesByMesh = frames.GroupBy(frame => frame.Name, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First().Surfaces.Select(surface => surface with { Vertices = (XxVertex[])surface.Vertices.Clone() }).ToArray(), StringComparer.Ordinal);
        _tracksByMesh = motion.Tracks.GroupBy(track => track.Mesh, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
        _brows = motion.Brows;
        _browStyle = browStyle;
        SelectSamples(expression);
    }

    internal byte[]? ExpressionMotion { private get; set; }

    private void SelectSamples(CharacterFaceExpression expression)
    {
        if (_eyeSamples.Length == 0 || expression.EyeOpenness != _expression.EyeOpenness)
            _eyeSamples = SampleTimes(expression.EyeOpenness, 0);

        if (_mouthSamples.Length == 0 || expression.TimedMouthStart != _expression.TimedMouthStart || expression.MouthOpenness != _expression.MouthOpenness || expression.MouthMinimum != _expression.MouthMinimum)
            _mouthSamples = expression.TimedMouthStart is { } start ? CompleteSampleTimes([start, start + TimedMouthCycleFrames / 2, start + TimedMouthCycleFrames]) : SampleTimes(expression.MouthOpenness, expression.MouthMinimum);

        _expression = expression;
    }

    public void SelectExpression(CharacterFaceExpression expression)
    {
        SelectSamples(expression);
        _meshes.Clear();

        foreach (SkinnedSurface surface in _skinnedSurfaces)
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
        var times = new SortedSet<float> { 0, MaximumOpenness };

        if (range != 0)
            for (var morphCoordinate = 1; morphCoordinate < MaximumOpenness; morphCoordinate++)
            {
                float time = (morphCoordinate - minimumOpenness) * MaximumOpenness / range;

                if (time > 0 && time < MaximumOpenness)
                    times.Add(time);
            }

        return CompleteSampleTimes(times);
    }

    private static float[] CompleteSampleTimes(SortedSet<float> times)
    {
        var sampleOpennessValues = times.ToList();

        while (sampleOpennessValues.Count < ChannelSampleCount)
        {
            var largest = 0;

            for (var sampleIntervalIndex = 1; sampleIntervalIndex < sampleOpennessValues.Count - 1; sampleIntervalIndex++)
            {
                if (sampleOpennessValues[sampleIntervalIndex + 1] - sampleOpennessValues[sampleIntervalIndex] > sampleOpennessValues[largest + 1] - sampleOpennessValues[largest])
                    largest = sampleIntervalIndex;
            }

            int midpointInsertionIndex = largest + 1;
            float midpointOpenness = (sampleOpennessValues[largest] + sampleOpennessValues[largest + 1]) * 0.5f;
            sampleOpennessValues.Insert(midpointInsertionIndex, midpointOpenness);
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
            return basePose;

        float time = _expression.Eyes is >= FirstFixedBrowEyeExpression and <= LastFixedBrowEyeExpression ? Math.Min(_expression.EyeOpenness, OpennessCap) : Coordinate(openness, _expression.EyeOpenness);
        basePose.Origin = SampleBrow(time);

        return basePose;
    }

    private Vector3 SampleBrow(float time)
    {
        if (time <= _brows[0].Key)
            return _brows[0].Value;

        for (var browIntervalIndex = 0; browIntervalIndex < _brows.Length - 1; browIntervalIndex++)
        {
            if (time <= _brows[browIntervalIndex + 1].Key)
            {
                Vector3 firstBrowPosition = _brows[browIntervalIndex].Value;
                Vector3 last = _brows[browIntervalIndex + 1].Value;
                float fraction = (time - _brows[browIntervalIndex].Key) / (_brows[browIntervalIndex + 1].Key - _brows[browIntervalIndex].Key);

                return firstBrowPosition.Lerp(last, fraction);
            }
        }

        return _brows[^1].Value;
    }

    public void Attach(MeshInstance3D instance, XxFrame frame, System.Collections.Generic.Dictionary<int, Transform3D> bones, Transform3D openFrame)
    {
        if (instance.Mesh is not ArrayMesh original || !_sourceSurfacesByMesh.TryGetValue(frame.Name, out XxSurface[]? surfaces) || surfaces.Length != 1 || original.GetSurfaceCount() != 1)
            return;

        MorphTrack[] tracks = _tracksByMesh.GetValueOrDefault(frame.Name) ?? [];

        if (instance.Skin is not null)
        {
            if (tracks.Length > 0)
            {
                var surface = new SkinnedSurface(instance, original, surfaces[0], tracks);

                if (Palette is { } palette)
                {
                    AttachPalette(surface, palette);

                    return;
                }

                if (ExpressionMotion is not null)
                    surface.Keyframes = KeyframeMesh.Create(surface, _browStyle);

                _skinnedSurfaces.Add(surface);
                AttachSkinned(surface);
            }

            return;
        }

        if (!tracks.Any(UsesTrack))
            return;

        // Godot packs morph normals as unit directions, so normal deltas lose their
        // magnitude (even a zero delta becomes a direction). Store absolute targets.
        // Eye and mouth weights each sum to one: normalized blending contributes
        // -baseline + eyeTarget + mouthTarget, retaining independent channels.
        var mesh = new ArrayMesh { BlendShapeMode = Mesh.BlendShapeMode.Normalized };

        for (var blendShapeIndex = 0; blendShapeIndex < ChannelBlendShapeCount; blendShapeIndex++)
        {
            StringName blendShapeName = blendShapeIndex < ChannelSampleCount ? $"NativeEye{blendShapeIndex}" : $"NativeMouth{blendShapeIndex - ChannelSampleCount}";
            mesh.AddBlendShape(blendShapeName);
        }

        using Godot.Collections.Array arrays = original.SurfaceGetArrays(0);
        var shapes = new Array<Godot.Collections.Array>();

        for (var blendShapeIndex = 0; blendShapeIndex < ChannelBlendShapeCount; blendShapeIndex++)
        {
            float eyes = blendShapeIndex < ChannelSampleCount ? _eyeSamples[blendShapeIndex] : MaximumOpenness;
            float mouth = blendShapeIndex >= ChannelSampleCount ? _mouthSamples[blendShapeIndex - ChannelSampleCount] : 0;
            XxVertex[] vertices = Sample(frame.Name, eyes, mouth);
            BakedVertices baked = Bake(vertices, bones, openFrame);
            Vector3[] positions = baked.Positions;
            Vector3[] normals = baked.Normals;

            using var shape = new Godot.Collections.Array();
            shape.Resize((int)Mesh.ArrayType.Max);
            shape[(int)Mesh.ArrayType.Vertex] = positions;
            shape[(int)Mesh.ArrayType.Normal] = normals;
            shapes.Add(shape);
        }

        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, shapes);
        shapes.Clear();
        Material sourceMaterial = original.SurfaceGetMaterial(0);
        mesh.SurfaceSetMaterial(0, sourceMaterial);
        instance.Mesh = mesh;
        _meshes.Add(new AnimatedMesh(instance, []));
        _lastEye = _lastMouth = float.NaN;
    }

    public void Retarget(IReadOnlyDictionary<string, MeshInstance3D> liveMeshes)
    {
        for (int index = _skinnedSurfaces.Count - 1; index >= 0; index--)
        {
            SkinnedSurface surface = _skinnedSurfaces[index];

            if (liveMeshes.TryGetValue(surface.Instance.Name, out MeshInstance3D? live))
                surface.Instance = live;
            else
                _skinnedSurfaces.RemoveAt(index);
        }

        for (int index = _meshes.Count - 1; index >= 0; index--)
        {
            AnimatedMesh animated = _meshes[index];

            if (liveMeshes.TryGetValue(animated.Mesh.Name, out MeshInstance3D? live))
            {
                _meshes[index] = animated with { Mesh = live };
                animated.Keyframes?.ResetWeights();
            }
            else
            {
                _meshes.RemoveAt(index);
            }
        }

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
            _ => _browStyle * BrowExpressionsPerStyle + (usePreviousExpression && _expression.PreviousBrow >= 0 ? _expression.PreviousBrow : _expression.Brow)
        };
    }

    private MorphInterval? TransitionKeys(MorphTrack track, float coordinate, bool usePreviousExpression)
    {
        if (track.MorphMode == CharacterMorphMode.TimedMouth)
            return Interval(track, null, coordinate);

        CharacterMorphChannel channel = Channel(track.MorphMode);
        int currentExpressionIndex = ExpressionIndex(channel, false);
        float currentTime = currentExpressionIndex * ChannelSampleCount + coordinate;
        MorphInterval? interval = Interval(track, currentExpressionIndex, currentTime);

        if (interval is null)
        {
            int neutral = channel == CharacterMorphChannel.Brows ? _browStyle * BrowExpressionsPerStyle : 0;
            float neutralTime = neutral * ChannelSampleCount + coordinate;
            interval = Interval(track, neutral, neutralTime);

            if (interval is null)
                return null;
        }

        if (!usePreviousExpression)
            return interval;

        int old = ExpressionIndex(channel, true);
        // Native 610B60/610350/60FD00 reuse the CURRENT interval fraction
        // when interpolating the previous expression's pair of keys.
        float previousTime = old * ChannelSampleCount + coordinate;
        MorphInterval? previousInterval = Interval(track, old, previousTime);

        if (previousInterval is not null)
            interval = interval with { First = previousInterval.First, Last = previousInterval.Last };

        return interval;
    }

    private static BakedVertices VertexGeometry(XxVertex[] vertices)
    {
        var positions = new Vector3[vertices.Length];
        var normals = new Vector3[vertices.Length];

        for (var index = 0; index < vertices.Length; index++)
        {
            positions[index] = vertices[index].Position;
            normals[index] = vertices[index].Normal.Normalized();
        }

        return new BakedVertices(positions, normals);
    }

    private ChannelExpression ChannelPose(CharacterMorphChannel channel)
    {
        if (channel == CharacterMorphChannel.Mouth && _expression.TimedMouthStart is { } start)
            return new ChannelExpression(0, 0, start, 0);

        float maximum = channel == CharacterMorphChannel.Mouth ? _expression.MouthOpenness : _expression.EyeOpenness;
        float minimum = channel == CharacterMorphChannel.Mouth ? _expression.MouthMinimum : 0;

        return new ChannelExpression(ExpressionIndex(channel, false), ExpressionIndex(channel, true), maximum, minimum);
    }

    private void AttachSkinned(SkinnedSurface surface)
    {
        MorphLayout layout = _expression.TimedMouthStart.HasValue ? surface.Timed : surface.Ordinary;

        if (surface.Keyframes is { } keyframes && keyframes.Select(this))
        {
            if (surface.Instance.Mesh != keyframes.Mesh)
            {
                surface.Instance.Mesh = keyframes.Mesh;
                keyframes.ResetWeights();
            }

            _meshes.Add(new AnimatedMesh(surface.Instance, layout.Channels, keyframes));

            return;
        }

        bool timed = layout != surface.Ordinary;
        ChannelExpression mouth = layout.Channels.Contains(CharacterMorphChannel.Mouth) ? ChannelPose(CharacterMorphChannel.Mouth) : default;

        if (timed && layout.Groups.Length == 0)
            mouth = new ChannelExpression(_expression.Mouth, 0, _expression.MouthOpenness, _expression.MouthMinimum);

        var expression = new MeshExpression(layout.Channels.Contains(CharacterMorphChannel.Eyes) ? ChannelPose(CharacterMorphChannel.Eyes) : default, mouth, layout.Channels.Contains(CharacterMorphChannel.Brows) ? ChannelPose(CharacterMorphChannel.Brows) : default, timed);

        if (!surface.Meshes.TryGetValue(expression, out ArrayMesh? mesh))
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
            _meshes.Add(new AnimatedMesh(surface.Instance, layout.Channels));
    }

    private ArrayMesh StaticSkinnedMesh(SkinnedSurface surface, bool timed)
    {
        if (!timed || ExpressionMotion is null)
            return surface.Original;

        // A replacement XA can omit the timed track for a mouth mesh. The static face then supplies its ordinary mouth at minimum openness.
        XxVertex[] vertices = CharacterAppearanceMotion.StaticMouthVertices(ExpressionMotion, surface.FrameName, surface.Source, _expression);
        using Godot.Collections.Array arrays = surface.Arrays.Duplicate();
        BakedVertices geometry = VertexGeometry(vertices);
        arrays[(int)Mesh.ArrayType.Vertex] = geometry.Positions;
        arrays[(int)Mesh.ArrayType.Normal] = geometry.Normals;
        var mesh = new ArrayMesh { BlendShapeMode = surface.Original.BlendShapeMode };
        var shapes = new Array<Godot.Collections.Array>();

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
        shapes.Clear();
        mesh.SurfaceSetMaterial(0, surface.Original.SurfaceGetMaterial(0));

        return mesh;
    }

    private ArrayMesh CompileSkinnedMesh(SkinnedSurface surface, MorphLayout layout)
    {
        var mesh = new ArrayMesh { BlendShapeMode = Mesh.BlendShapeMode.Normalized };
        var shapes = new Array<Godot.Collections.Array>();

        foreach (ChannelTracks group in layout.Groups)
        {
            for (var endpoint = 0; endpoint < TransitionEndpointCount; endpoint++)
            {
                for (var knot = 0; knot < ChannelSampleCount; knot++)
                    mesh.AddBlendShape($"NativeChannel{(int)group.Channel}_{endpoint}_{knot}");
            }

            ChannelExpression pose = ChannelPose(group.Channel);
            Array<Godot.Collections.Array>? targets = group.LastShapes;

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
        shapes.Clear();
        mesh.SurfaceSetMaterial(0, surface.Original.SurfaceGetMaterial(0));

        return mesh;
    }

    private Array<Godot.Collections.Array> CompileChannel(SkinnedSurface surface, MorphLayout layout, ChannelTracks group, PhotoSide side = PhotoSide.Playback)
    {
        var shapes = new Array<Godot.Collections.Array>();
        var positions = new Vector3[surface.Positions.Length];
        var normals = new Vector3[surface.Normals.Length];
        int endpoints = side == PhotoSide.Playback ? TransitionEndpointCount : 1;

        for (var endpoint = 0; endpoint < endpoints; endpoint++)
        {
            for (var knot = 0; knot < ChannelSampleCount; knot++)
            {
                float coordinate = group.Channel == CharacterMorphChannel.Mouth ? MouthCoordinate(_mouthSamples[knot]) : Coordinate(_eyeSamples[knot], _expression.EyeOpenness);
                surface.Positions.CopyTo(positions, 0);
                surface.Normals.CopyTo(normals, 0);

                foreach (MorphTrack track in group.Tracks)
                {
                    if (TransitionKeys(track, coordinate, endpoint == 0) is not { } interval)
                        continue;

                    for (var mapping = 0; mapping < track.MeshIndices.Length; mapping++)
                    {
                        int vertex = track.MeshIndices[mapping];
                        int morph = track.MorphIndices[mapping];

                        if (vertex >= positions.Length || layout.VertexOwners[vertex] != group.Channel || morph >= interval.First.Positions.Length || morph >= interval.Last.Positions.Length)
                            continue;

                        if (side is PhotoSide.Left or PhotoSide.Right && surface.Positions[vertex].X >= 0 != (side == PhotoSide.Left))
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

    private static void WriteInterval(MorphTrack track, MorphInterval interval, MorphTarget target)
    {
        CharacterMorphChannel channel = Channel(track.MorphMode);

        for (var mapping = 0; mapping < track.MeshIndices.Length; mapping++)
        {
            int vertex = track.MeshIndices[mapping];
            int morph = track.MorphIndices[mapping];

            if (vertex >= target.Positions.Length || target.VertexOwners[vertex] != channel || morph >= interval.First.Positions.Length || morph >= interval.Last.Positions.Length)
                continue;

            target.Positions[vertex] = interval.First.Positions[morph].Lerp(interval.Last.Positions[morph], interval.Blend);

            if (target.MorphNormals)
                target.Normals[vertex] = interval.First.Normals[morph].Lerp(interval.Last.Normals[morph], interval.Blend).Normalized();
        }
    }

    internal XxVertex[] Sample(string mesh, float eyeOpenness, float mouthOpenness)
    {
        XxSurface surface = _sourceSurfacesByMesh[mesh][0];
        var vertices = (XxVertex[])surface.Vertices.Clone();

        if (!_tracksByMesh.TryGetValue(mesh, out MorphTrack[]? tracks))
            return vertices;

        foreach (MorphTrack track in tracks)
        {
            if (!UsesTrack(track))
                continue;

            MorphInterval? interval;

            if (track.MorphMode == CharacterMorphMode.TimedMouth)
            {
                interval = Interval(track, null, mouthOpenness);
            }
            else
            {
                int expression = track.MorphMode switch
                {
                    CharacterMorphMode.Eyes or CharacterMorphMode.AlternateEyes => _expression.Eyes,
                    CharacterMorphMode.Mouth => _expression.Mouth,
                    CharacterMorphMode.Brows => _browStyle * BrowExpressionsPerStyle + _expression.Brow,
                    _ => 0
                };

                float coordinate = track.MorphMode == CharacterMorphMode.Mouth ? Coordinate(mouthOpenness, _expression.MouthOpenness, _expression.MouthMinimum) : Coordinate(eyeOpenness, _expression.EyeOpenness);
                float time = expression * ChannelSampleCount + coordinate;
                interval = Interval(track, expression, time);
            }

            if (interval is null)
            {
                // Match the static loader's neutral fallback for unsupported expression blocks.
                int neutral = track.MorphMode == CharacterMorphMode.Brows ? _browStyle * BrowExpressionsPerStyle : 0;
                int neutralOpenness = track.MorphMode == CharacterMorphMode.Mouth ? 0 : MaximumOpenness;
                float neutralTime = neutral * ChannelSampleCount + Coordinate(neutralOpenness);
                interval = Interval(track, neutral, neutralTime);

                if (interval is null)
                    continue;
            }

            (MorphKey firstMorphKey, MorphKey last, float blend) = interval;

            for (var indexMapEntry = 0; indexMapEntry < track.MeshIndices.Length; indexMapEntry++)
            {
                int meshVertexIndex = track.MeshIndices[indexMapEntry], morph = track.MorphIndices[indexMapEntry];

                if (meshVertexIndex >= vertices.Length || morph >= firstMorphKey.Positions.Length || morph >= last.Positions.Length)
                    continue;

                XxVertex vertex = vertices[meshVertexIndex];
                vertices[meshVertexIndex] = vertex with { Position = firstMorphKey.Positions[morph].Lerp(last.Positions[morph], blend), Normal = surface.MorphNormals ? firstMorphKey.Normals[morph].Lerp(last.Normals[morph], blend) : vertex.Normal };
            }
        }

        return vertices;
    }

    private float MouthCoordinate(float mouth) => _expression.TimedMouthStart.HasValue ? mouth : Coordinate(mouth, _expression.MouthOpenness, _expression.MouthMinimum);

    private static MorphInterval? Interval(MorphTrack track, int? expression, float time)
    {
        MorphKey firstKey;
        MorphKey last;
        float blend = 0;
        KeyValuePair<int, MorphKey>[]? block = expression is { } index ? track.ExpressionBlocks.GetValueOrDefault(index) : track.Samples;

        if (block is not { Length: > 0 })
            return null;

        firstKey = last = block[0].Value;

        for (var keyIntervalIndex = 0; keyIntervalIndex < block.Length - 1; keyIntervalIndex++)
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
            firstKey = last = block[^1].Value;

        return new MorphInterval(firstKey, last, blend);
    }

    public void Apply(float eyeOpenness, float mouthOpenness, float eyeBlend = 1, float mouthBlend = 1, float browBlend = 1)
    {
        if (PhotoRightEye is { } right)
        {
            ApplyPhoto(eyeOpenness, right, mouthOpenness);

            return;
        }

        float eyes = Mathf.Clamp(eyeOpenness, 0, MaximumOpenness);
        float mouth = Mathf.Clamp(mouthOpenness, _mouthSamples[0], _mouthSamples[^1]);
        bool eyeChanged = eyes != _lastEye, mouthChanged = mouth != _lastMouth;
        bool blendsChanged = eyeBlend != _lastEyeBlend || mouthBlend != _lastMouthBlend || browBlend != _lastBrowBlend;

        if (!eyeChanged && !mouthChanged && !blendsChanged)
            return;

        SampleBlend eyeSample = OpennessBlend(eyes, _eyeSamples);
        SampleBlend mouthSample = OpennessBlend(mouth, _mouthSamples);
        var pose = new FaceBlend(new ChannelBlend(eyeSample, Mathf.Clamp(eyeBlend, 0, 1)), new ChannelBlend(mouthSample, Mathf.Clamp(mouthBlend, 0, 1)), new ChannelBlend(eyeSample, Mathf.Clamp(browBlend, 0, 1)));

        bool reset = float.IsNaN(_lastEye) || float.IsNaN(_lastMouth) || float.IsNaN(_lastEyeBlend);

        foreach ((MeshInstance3D mesh, CharacterMorphChannel[] channels, KeyframeMesh? keyframes) in _meshes)
        {
            if (keyframes is not null)
            {
                keyframes.Apply(mesh, pose);

                continue;
            }

            if (channels.Length > 0)
            {
                for (var slot = 0; slot < channels.Length; slot++)
                {
                    ChannelBlend channel = pose.For(channels[slot]);
                    int firstShape = slot * ChannelBlendShapeCount;
                    ChannelBlend previous = _lastPose.For(channels[slot]);

                    if (!reset && channel == previous)
                        continue;

                    SetWeights(mesh, firstShape, new Weights(channel.Openness, 1 - channel.Progress), reset ? null : new Weights(previous.Openness, 1 - previous.Progress));
                    SetWeights(mesh, firstShape + ChannelSampleCount, new Weights(channel.Openness, channel.Progress), reset ? null : new Weights(previous.Openness, previous.Progress));
                }

                continue;
            }

            if (eyeChanged)
                SetWeights(mesh, 0, new Weights(eyeSample), reset ? null : new Weights(_lastPose.Eyes.Openness));

            if (mouthChanged)
                SetWeights(mesh, ChannelSampleCount, new Weights(mouthSample), reset ? null : new Weights(_lastPose.Mouth.Openness));
        }

        _lastPose = pose;
        _lastEye = eyes;
        _lastMouth = mouth;
        _lastEyeBlend = eyeBlend;
        _lastMouthBlend = mouthBlend;
        _lastBrowBlend = browBlend;
    }

    private static SampleBlend OpennessBlend(float openness, float[] times)
    {
        var lowerSampleIndex = 0;

        while (lowerSampleIndex < ChannelSampleCount - 2 && openness > times[lowerSampleIndex + 1])
            lowerSampleIndex++;

        float range = times[lowerSampleIndex + 1] - times[lowerSampleIndex];

        return new SampleBlend(lowerSampleIndex, range > 0 ? (openness - times[lowerSampleIndex]) / range : 0);
    }

    private static void SetWeights(MeshInstance3D mesh, int offset, Weights current, Weights? previous = null)
    {
        for (var slot = 0; slot < ChannelSampleCount; slot++)
        {
            float weight = current.At(slot);

            if (previous is not { } last || last.At(slot) != weight)
                mesh.SetBlendShapeValue(offset + slot, weight);
        }
    }

    private static BakedVertices Bake(XxVertex[] vertices, System.Collections.Generic.Dictionary<int, Transform3D> bones, Transform3D frame)
    {
        var positions = new Vector3[vertices.Length];
        var normals = new Vector3[vertices.Length];

        for (var vertexIndex = 0; vertexIndex < vertices.Length; vertexIndex++)
        {
            XxVertex vertex = vertices[vertexIndex];
            float total = 0;

            for (var influenceIndex = 0; influenceIndex < MaximumBoneInfluences; influenceIndex++)
            {
                int bone = (byte)(vertex.BoneIndices >> (BoneIndexBits * influenceIndex));
                float influenceWeight = influenceIndex == MaximumBoneInfluences - 1 ? 1 - vertex.Weights.X - vertex.Weights.Y - vertex.Weights.Z : vertex.Weights[influenceIndex];

                if (bone == byte.MaxValue || influenceWeight <= 0 || !bones.TryGetValue(bone, out Transform3D transform))
                    continue;

                positions[vertexIndex] += transform * vertex.Position * influenceWeight;
                normals[vertexIndex] += transform.Basis * vertex.Normal * influenceWeight;
                total += influenceWeight;
            }

            positions[vertexIndex] = total > 0 ? positions[vertexIndex] / total : frame * vertex.Position;
            normals[vertexIndex] = (total > 0 ? normals[vertexIndex] : frame.Basis * vertex.Normal).Normalized();
        }

        return new BakedVertices(positions, normals);
    }

    private readonly record struct Weights(SampleBlend Sample, float Amount = 1)
    {
        internal float At(int slot)
        {
            if (slot == Sample.Lower)
                return Amount * (1 - Sample.Fraction);

            return slot == Sample.Lower + 1 ? Amount * Sample.Fraction : 0;
        }
    }

    private enum TimedMouthExpression
    {
        FirstCycle = 20,
        SecondCycle = 21
    }

    private sealed record MorphInterval(MorphKey First, MorphKey Last, float Blend);
    private sealed record BakedVertices(Vector3[] Positions, Vector3[] Normals);
    private readonly record struct AnimatedMesh(MeshInstance3D Mesh, CharacterMorphChannel[] Channels, KeyframeMesh? Keyframes = null);

    internal sealed record MorphKey(Vector3[] Positions, Vector3[] Normals);

    internal sealed record MorphTrack
    {
        internal MorphTrack(SortedDictionary<int, MorphKey> keys)
        {
            Samples = keys.ToArray();
            ExpressionBlocks = keys.GroupBy(pair => pair.Key / ChannelSampleCount).ToDictionary(group => group.Key, group => group.ToArray());
        }

        internal required string Mesh { get; init; }
        internal required ushort[] MeshIndices { get; init; }
        internal required ushort[] MorphIndices { get; init; }
        internal required CharacterMorphMode MorphMode { get; init; }
        internal KeyValuePair<int, MorphKey>[] Samples { get; }
        internal System.Collections.Generic.Dictionary<int, KeyValuePair<int, MorphKey>[]> ExpressionBlocks { get; }
    }

    internal sealed record Motion(List<MorphTrack> Tracks, KeyValuePair<int, Vector3>[] Brows);

    private readonly record struct ChannelExpression(int Current, int Previous, float Maximum, float Minimum);
    private readonly record struct MeshExpression(ChannelExpression Eyes, ChannelExpression Mouth, ChannelExpression Brows, bool TimedMouth);

    private sealed class ChannelTracks(CharacterMorphChannel channel, MorphTrack[] tracks)
    {
        internal CharacterMorphChannel Channel { get; } = channel;
        internal MorphTrack[] Tracks { get; } = tracks;
        internal ChannelExpression LastExpression { get; set; }
        internal Array<Godot.Collections.Array>? LastShapes { get; set; }
    }

    private sealed class MorphLayout
    {
        internal MorphLayout(MorphTrack[] tracks, int vertexCount)
        {
            Groups = tracks.GroupBy(track => Channel(track.MorphMode)).OrderBy(group => group.Key).Select(CreateGroup).ToArray();
            Channels = Array.ConvertAll(Groups, group => group.Channel);
            VertexOwners = new CharacterMorphChannel[vertexCount];
            Array.Fill(VertexOwners, CharacterMorphChannel.None);

            foreach (MorphTrack track in tracks)
            {
                CharacterMorphChannel channel = Channel(track.MorphMode);

                foreach (int vertex in track.MeshIndices)
                {
                    if (vertex < vertexCount)
                        VertexOwners[vertex] = channel;
                }
            }

            static ChannelTracks CreateGroup(IGrouping<CharacterMorphChannel, MorphTrack> group) => new(group.Key, group.ToArray());
        }

        internal CharacterMorphChannel[] Channels { get; }
        internal ChannelTracks[] Groups { get; }
        internal CharacterMorphChannel[] VertexOwners { get; }
    }

    private sealed class SkinnedSurface
    {
        internal SkinnedSurface(MeshInstance3D instance, ArrayMesh original, XxSurface source, MorphTrack[] tracks)
        {
            Instance = instance;
            Original = original;
            Source = source;
            FrameName = tracks[0].Mesh;
            BakedVertices geometry = VertexGeometry(source.Vertices);
            Positions = geometry.Positions;
            Normals = geometry.Normals;
            Arrays = original.SurfaceGetArrays(0);
            Arrays[(int)Mesh.ArrayType.Vertex] = Positions;
            Arrays[(int)Mesh.ArrayType.Normal] = Normals;
            MorphTrack[] ordinaryTracks = tracks.Where(track => track.MorphMode != CharacterMorphMode.TimedMouth).ToArray();
            Ordinary = new MorphLayout(ordinaryTracks, source.Vertices.Length);
            Timed = tracks.Any(track => track.MorphMode is CharacterMorphMode.Mouth or CharacterMorphMode.TimedMouth) ? new MorphLayout(tracks.Where(track => track.MorphMode != CharacterMorphMode.Mouth).ToArray(), source.Vertices.Length) : Ordinary;
        }

        internal ArrayMesh? PhotoMesh { get; set; }
        internal MeshExpression? PhotoSelection { get; set; }
        internal MeshInstance3D Instance { get; set; }
        internal ArrayMesh Original { get; }
        internal XxSurface Source { get; }
        internal string FrameName { get; }
        internal Vector3[] Positions { get; }
        internal Vector3[] Normals { get; }
        internal Godot.Collections.Array Arrays { get; }
        internal MorphLayout Ordinary { get; }
        internal MorphLayout Timed { get; }
        internal KeyframeMesh? Keyframes { get; set; }
        internal System.Collections.Generic.Dictionary<MeshExpression, ArrayMesh> Meshes { get; } = [];
        internal Queue<MeshExpression> CacheOrder { get; } = [];
    }

    private readonly record struct MorphTarget(Vector3[] Positions, Vector3[] Normals, CharacterMorphChannel[] VertexOwners, bool MorphNormals);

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
}

// 0x60EFC0/0x60F010 defaults and 0x611220/0x611330 scheduler. Random values retain
// the original CRT range; the replacement's seed and invocation cadence may differ.
internal sealed class NativeBlink
{
    private const int RandomMaximum = 0x7fff;
    private const int RepeatDivisor = 0x2aaa;
    private const int DurationDivisor = 0x28f;
    private const int MinimumDurationMilliseconds = 150;
    private const int MillisecondsPerSecond = 1000;
    private const int MaximumOpenness = 9;
    private readonly Func<int> _random;
    private double _clock;
    private int _due;
    private int _duration;
    private int _repeat;
    private BlinkState _state = BlinkState.Closing;

    public NativeBlink(Func<int>? random = null)
    {
        _random = random ?? CampusRandom.Draw;
        _duration = NextDuration();
        _due = _duration;
        _repeat = _random() / RepeatDivisor + 1;
    }

    public float Update(double delta)
    {
        _clock += Math.Max(0, delta) * MillisecondsPerSecond;
        var nowMilliseconds = (int)Math.Min(_clock, int.MaxValue);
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
            return openness;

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
                    BeginOpening(nowMilliseconds);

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

    private int NextDuration() => _random() / DurationDivisor + MinimumDurationMilliseconds;

    private enum BlinkState
    {
        Opening = -1,
        Waiting = 0,
        Closing = 1
    }
}