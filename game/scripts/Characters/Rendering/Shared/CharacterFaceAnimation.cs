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

internal sealed class CharacterFaceAnimation
{
    internal const float OpennessCap = 8.99899959564209f;
    internal const float TimedMouthCycleFrames = 40;
    private const float FirstTimedMouthFrame = 200;
    private const float SecondTimedMouthFrame = 250;
    private const int MorphChannelCount = 3;
    private const int ChannelSampleCount = 10;
    private const int ChannelBlendShapeCount = 20;
    private const int TransitionBlendShapeCount = 60;
    private const int MaximumOpenness = 9;
    private const int BrowExpressionsPerStyle = 7;
    private const int FirstFixedBrowEyeExpression = 4;
    private const int LastFixedBrowEyeExpression = 7;
    private const int TransitionEndpointCount = 2;
    private const int MaximumBoneInfluences = 4;
    private const int BoneIndexBits = 8;
    private enum TimedMouthExpression
    {
        FirstCycle = 20,
        SecondCycle = 21
    }
    internal readonly record struct EyeTransforms(Dictionary<int, Transform3D> Bones, Transform3D Frame);
    private sealed record MorphInterval(MorphKey First, MorphKey Last, float Blend);
    private sealed record BakedVertices(Vector3[] Positions, Vector3[] Normals);

    internal sealed record MorphKey(Vector3[] Positions, Vector3[] Normals);
    internal sealed record MorphTrack(
        string Mesh,
        ushort[] MeshIndices,
        ushort[] MorphIndices,
        CharacterMorphMode MorphMode,
        SortedDictionary<int, MorphKey> Keys);

    private readonly Dictionary<string, XxSurface[]> _sourceSurfacesByMesh;
    private readonly List<MorphTrack> _tracks;
    private readonly KeyValuePair<int, Vector3>[] _brows;
    private readonly CharacterFaceExpression _expression;
    private readonly int _browStyle;
    private readonly float[] _eyeSamples;
    private readonly float[] _mouthSamples;
    private readonly List<MeshInstance3D> _meshes = [];
    private readonly HashSet<StringName> _meshNames = [];
    private float _lastEye = float.NaN;
    private float _lastMouth = float.NaN;
    private float _lastEyeBlend = float.NaN;
    private float _lastMouthBlend = float.NaN;
    private float _lastBrowBlend = float.NaN;

    internal CharacterFaceAnimation(
        IEnumerable<XxFrame> frames,
        List<MorphTrack> tracks,
        Dictionary<int, Vector3> brows,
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
        var unusedMouthMode = expression.TimedMouthStart.HasValue ? CharacterMorphMode.Mouth : CharacterMorphMode.TimedMouth;
        _tracks = tracks.Where(track => track.MorphMode != unusedMouthMode).ToList();
        _brows = brows.OrderBy(
            pair => pair.Key).ToArray();
        _browStyle = browStyle;
        _expression = expression;
        _eyeSamples = SampleTimes(expression.EyeOpenness, 0);
        _mouthSamples = expression.TimedMouthStart is { } start
            ? CompleteSampleTimes([start, start + TimedMouthCycleFrames / 2, start + TimedMouthCycleFrames])
            : SampleTimes(expression.MouthOpenness, expression.MouthMinimum);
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

        bool morphs = _tracks.Any(
            track => track.Mesh == frame.Name);
        bool browMoves = false;
        bool skinned = instance.Skin is not null;
        if (!skinned && transformsForEye is not null && _brows.Length > 0)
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

        if (skinned)
        {
            AttachSkinned(
                instance,
                frame.Name,
                original,
                surfaces[0]);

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
        _meshes.Add(instance);
        _meshNames.Add(instance.Name);
        _lastEye = _lastMouth = float.NaN;
    }

    public void Retarget(IEnumerable<MeshInstance3D> meshes)
    {
        _meshes.Clear();
        global::System.Collections.Generic.List<global::Godot.MeshInstance3D> attachedMeshes = _meshes;
        global::System.Collections.Generic.IEnumerable<global::Godot.MeshInstance3D> matchingMorphMeshes = meshes.Where(
            mesh => _meshNames.Contains(mesh.Name) && mesh.GetBlendShapeCount() is ChannelBlendShapeCount or TransitionBlendShapeCount);
        attachedMeshes.AddRange(
            matchingMorphMeshes);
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
            return Interval(track.Keys, null, coordinate);

        var channel = Channel(track.MorphMode);
        int currentExpressionIndex = ExpressionIndex(channel, false);
        float currentTime = currentExpressionIndex * ChannelSampleCount + coordinate;
        var interval = Interval(track.Keys, currentExpressionIndex, currentTime);
        if (interval is null)
        {
            int neutral = channel == CharacterMorphChannel.Brows ? _browStyle * BrowExpressionsPerStyle : 0;
            float neutralTime = neutral * ChannelSampleCount + coordinate;
            interval = Interval(track.Keys, neutral, neutralTime);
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
        var previousInterval = Interval(track.Keys, old, previousTime);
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

    private void AttachSkinned(
        MeshInstance3D instance,
        string name,
        ArrayMesh original,
        XxSurface sourceSurface)
    {
        var mesh = new ArrayMesh
        {
            BlendShapeMode = Mesh.BlendShapeMode.Normalized
        };
        for (int channel = 0; channel < MorphChannelCount; channel++)
        {
            for (int endpoint = 0; endpoint < TransitionEndpointCount; endpoint++)
            {
                for (int knot = 0; knot < ChannelSampleCount; knot++)
                {
                    global::Godot.ArrayMesh transitionMorphMesh = mesh;
                    global::Godot.StringName transitionBlendShapeName = $"NativeChannel{channel}_{endpoint}_{knot}";
                    transitionMorphMesh.AddBlendShape(transitionBlendShapeName);
                }
            }
        }

        using var arrays = original.SurfaceGetArrays(0);
        // Three channel weights sum to three. With normalized absolute shapes
        // the base contributes -2*canonical, retaining each channel's delta once.
        arrays[(int)Mesh.ArrayType.Vertex] = sourceSurface.Vertices.Select(
            vertex => vertex.Position).ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = sourceSurface.Vertices.Select(
            vertex => vertex.Normal.Normalized()).ToArray();
        var vertexChannelOwners = Enumerable.Repeat((int)CharacterMorphChannel.None, sourceSurface.Vertices.Length).ToArray();
        foreach (var track in _tracks.Where(
            track => track.Mesh == name))
        {
            foreach (int vertex in track.MeshIndices)
            {
                if (vertex < vertexChannelOwners.Length)
                {
                    vertexChannelOwners[vertex] = (int)Channel(track.MorphMode);
                }
            }
        }

        var shapes = new Godot.Collections.Array<Godot.Collections.Array>();
        for (int channel = 0; channel < MorphChannelCount; channel++)
        {
            var morphChannel = (CharacterMorphChannel)channel;
            for (int endpoint = 0; endpoint < TransitionEndpointCount; endpoint++)
            {
                for (int knot = 0; knot < ChannelSampleCount; knot++)
                {
                    float openness = (morphChannel == CharacterMorphChannel.Mouth ? _mouthSamples : _eyeSamples)[knot];
                    float coordinate = morphChannel == CharacterMorphChannel.Mouth
                        ? MouthCoordinate(openness)
                        : Coordinate(openness, _expression.EyeOpenness);
                    var vertices = (XxVertex[])sourceSurface.Vertices.Clone();
                    foreach (var track in _tracks.Where(
                        track => track.Mesh == name && Channel(track.MorphMode) == morphChannel))
                    {
                        bool usePreviousExpression = endpoint == 0;
                        if (TransitionKeys(track, coordinate, usePreviousExpression) is not { } interval)
                        {
                            continue;
                        }

                        var (firstMorphKey, last, blend) = interval;
                        for (int indexMapEntry = 0; indexMapEntry < track.MeshIndices.Length; indexMapEntry++)
                        {
                            int vertex = track.MeshIndices[indexMapEntry], morph = track.MorphIndices[indexMapEntry];
                            if (vertex >= vertices.Length || vertexChannelOwners[vertex] != channel ||
                                morph >= firstMorphKey.Positions.Length || morph >= last.Positions.Length)
                            {
                                continue;
                            }

                            vertices[vertex] = vertices[vertex] with
                            {
                                Position = firstMorphKey.Positions[morph].Lerp(last.Positions[morph], blend),
                                Normal = sourceSurface.MorphNormals ? firstMorphKey.Normals[morph].Lerp(last.Normals[morph], blend)
                                    : vertices[vertex].Normal,
                            };
                        }
                    }
                    var shape = new Godot.Collections.Array();
                    shape.Resize((int)Mesh.ArrayType.Max);
                    shape[(int)Mesh.ArrayType.Vertex] = vertices.Select(
                        vertex => vertex.Position).ToArray();
                    shape[(int)Mesh.ArrayType.Normal] = vertices.Select(
                        vertex => vertex.Normal.Normalized()).ToArray();
                    shapes.Add(shape);
                }
            }
        }

        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, shapes);
        global::Godot.ArrayMesh transitionMeshWithSurface = mesh;
        global::Godot.Material sourceMaterial = original.SurfaceGetMaterial(0);
        transitionMeshWithSurface.SurfaceSetMaterial(0, sourceMaterial);
        instance.Mesh = mesh;
        _meshes.Add(instance);
        _meshNames.Add(instance.Name);
        _lastEye = _lastMouth = _lastEyeBlend = _lastMouthBlend = _lastBrowBlend = float.NaN;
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
        foreach (var track in _tracks.Where(
            track => track.Mesh == mesh))
        {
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
            if (track.Mesh != mesh)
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
                ? Interval(track.Keys, null, mouthOpenness)
                : Interval(track.Keys, expression, time);
            if (interval is null)
            {
                // Match the static loader's neutral fallback for unsupported expression blocks.
                int neutral = track.MorphMode == CharacterMorphMode.Brows ? _browStyle * BrowExpressionsPerStyle : 0;
                int neutralOpenness = track.MorphMode == CharacterMorphMode.Mouth ? 0 : MaximumOpenness;
                float neutralTime = neutral * ChannelSampleCount + Coordinate(neutralOpenness);
                interval = Interval(track.Keys, neutral, neutralTime);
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
        SortedDictionary<int, MorphKey> keys,
        int? expression,
        float time)
    {
        MorphKey firstKey;
        MorphKey last;
        float blend = 0;
        var block = expression is { } index
            ? keys.Where(pair => pair.Key / ChannelSampleCount == index).ToArray()
            : keys.ToArray();
        if (block.Length == 0)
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

        foreach (var mesh in _meshes)
        {
            if (mesh.GetBlendShapeCount() == TransitionBlendShapeCount)
            {
                for (int channel = 0; channel < MorphChannelCount; channel++)
                {
                    var morphChannel = (CharacterMorphChannel)channel;
                    float channelProgress = morphChannel switch
                    {
                        CharacterMorphChannel.Eyes => eyeBlend,
                        CharacterMorphChannel.Mouth => mouthBlend,
                        CharacterMorphChannel.None or CharacterMorphChannel.Brows => browBlend,
                        _ => browBlend
                    };
                    float progress = Mathf.Clamp(channelProgress, 0, 1);
                    float openness = morphChannel == CharacterMorphChannel.Mouth ? mouth : eyes;
                    float[] times = morphChannel == CharacterMorphChannel.Mouth ? _mouthSamples : _eyeSamples;
                    global::Godot.MeshInstance3D previousEndpointMesh = mesh;
                    int previousEndpointShapeStart = channel * ChannelBlendShapeCount;
                    float channelOpenness = openness;
                    float[] channelSampleOpenness = times;
                    float previousExpressionWeight = 1 - progress;
                    SetWeights(
                        previousEndpointMesh,
                        previousEndpointShapeStart,
                        channelOpenness,
                        channelSampleOpenness,
                        previousExpressionWeight);
                    global::Godot.MeshInstance3D currentEndpointMesh = mesh;
                    int currentEndpointShapeStart = channel * ChannelBlendShapeCount + ChannelSampleCount;
                    SetWeights(
                        currentEndpointMesh,
                        currentEndpointShapeStart,
                        openness,
                        times,
                        progress);
                }
                continue;
            }
            if (eyeChanged)
            {
                SetWeights(
                    mesh,
                    0,
                    eyes,
                    _eyeSamples);
            }

            if (mouthChanged)
            {
                SetWeights(
                    mesh,
                    ChannelSampleCount,
                    mouth,
                    _mouthSamples);
            }
        }
        _lastEye = eyes;
        _lastMouth = mouth;
        _lastEyeBlend = eyeBlend;
        _lastMouthBlend = mouthBlend;
        _lastBrowBlend = browBlend;
    }

    private static void SetWeights(
        MeshInstance3D mesh,
        int firstBlendShapeIndex,
        float openness,
        float[] times,
        float endpointWeight = 1)
    {
        int lowerSampleIndex = 0;
        while (lowerSampleIndex < ChannelSampleCount - 2 && openness > times[lowerSampleIndex + 1])
        {
            lowerSampleIndex++;
        }

        float range = times[lowerSampleIndex + 1] - times[lowerSampleIndex];
        float blend = range > 0 ? (openness - times[lowerSampleIndex]) / range : 0;
        for (int sampleIndex = 0; sampleIndex < ChannelSampleCount; sampleIndex++)
        {
            global::Godot.MeshInstance3D targetMesh = mesh;
            int blendShapeIndex = firstBlendShapeIndex + sampleIndex;
            float blendShapeWeight = endpointWeight * (sampleIndex == lowerSampleIndex ? 1 - blend : sampleIndex == lowerSampleIndex + 1 ? blend : 0);
            targetMesh.SetBlendShapeValue(blendShapeIndex, blendShapeWeight);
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
        _random = random ?? CampusRandom.Draw;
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
