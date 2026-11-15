using Godot;

// Native morph samples are compiled once; playback changes only GPU blend weights.
internal enum CharacterMorphMode
{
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
    internal readonly record struct EyeTransforms(Dictionary<int, Transform3D> Bones, Transform3D Frame);
    private sealed record MorphInterval(MorphKey First, MorphKey Last, float Blend);
    private sealed record BakedVertices(Vector3[] Positions, Vector3[] Normals);

    internal sealed record MorphKey(Vector3[] Positions, Vector3[] Normals);
    internal sealed record MorphTrack(
        string Mesh,
        ushort[] MeshIndices,
        ushort[] MorphIndices,
        CharacterMorphMode Mode,
        SortedDictionary<int, MorphKey> Keys);

    private readonly Dictionary<string, XxSurface[]> _source;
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
        _source = frames.GroupBy(
            frame => frame.Name,
            StringComparer.Ordinal).ToDictionary(
                group => group.Key,
                group => group.First().Surfaces.Select(
                    surface => surface with
                    {
                        Vertices = (XxVertex[])surface.Vertices.Clone()
                    }).ToArray(),
                StringComparer.Ordinal);
        _tracks = tracks;
        _brows = brows.OrderBy(
            pair => pair.Key).ToArray();
        _browStyle = browStyle;
        _expression = expression;
        _eyeSamples = SampleTimes(expression.EyeOpenness, 0);
        _mouthSamples = SampleTimes(expression.MouthOpenness, expression.MouthMinimum);
    }

    private static float[] SampleTimes(float maximum, float minimum)
    {
        float range = Math.Min(maximum, OpennessCap) - minimum;
        var times = new SortedSet<float>
        {
            0,
            MaximumOpenness
        };
        if (range != 0)
        {
            for (int key = 1; key < MaximumOpenness; key++)
            {
                float time = (key - minimum) * MaximumOpenness / range;
                if (time > 0 && time < MaximumOpenness)
                {
                    times.Add(time);
                }
            }
        }

        var result = times.ToList();
        while (result.Count < ChannelSampleCount)
        {
            int largest = 0;
            for (int i = 1; i < result.Count - 1; i++)
            {
                if (result[i + 1] - result[i] > result[largest + 1] - result[largest])
                {
                    largest = i;
                }
            }

            global::System.Collections.Generic.List<float> receiverResult = result;
            int computedIndex = largest + 1;
            float computedItem = (result[largest] + result[largest + 1]) * 0.5f;
            receiverResult.Insert(computedIndex, computedItem);
        }

        return result.ToArray();
    }

    internal CharacterEditorFaceOptions EditorOptions()
    {
        var eyes = new SortedSet<int>();
        var mouth = new SortedSet<int>();
        var brows = new SortedSet<int>();
        foreach (var track in _tracks)
        {
            foreach (int key in track.Keys.Keys)
            {
                int expression = key / ChannelSampleCount;
                switch (track.Mode)
                {
                    case CharacterMorphMode.Eyes:
                    case CharacterMorphMode.AlternateEyes:
                        eyes.Add(expression);
                        break;
                    case CharacterMorphMode.Mouth:
                        mouth.Add(expression);
                        break;
                    case CharacterMorphMode.Brows:
                        int style = expression / BrowExpressionsPerStyle;
                        if (style == _browStyle)
                        {
                            int brow = expression % BrowExpressionsPerStyle;
                            brows.Add(brow);
                        }
                        break;
                    default:
                        throw new InvalidDataException("Unknown native facial morph channel.");
                }
            }
        }

        return new(eyes.ToArray(), mouth.ToArray(), brows.ToArray());
    }

    internal static float Coordinate(float openness, float maximum = MaximumOpenness, float minimum = 0)
    {
        float range = Math.Min(maximum, OpennessCap) - minimum;
        float finiteOpenness = float.IsFinite(openness) ? openness : 0;

        return minimum + range * Mathf.Clamp(finiteOpenness, 0, MaximumOpenness) * (1f / MaximumOpenness);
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

        for (int i = 0; i < _brows.Length - 1; i++)
        {
            if (time <= _brows[i + 1].Key)
            {
                var first = _brows[i].Value;
                var last = _brows[i + 1].Value;
                float fraction = (time - _brows[i].Key) / (_brows[i + 1].Key - _brows[i].Key);

                return first.Lerp(last, fraction);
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
        if (instance.Mesh is not ArrayMesh original || !_source.TryGetValue(frame.Name, out var surfaces) ||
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
        for (int i = 0; i < ChannelBlendShapeCount; i++)
        {
            global::Godot.ArrayMesh receiverMesh = mesh;
            global::Godot.StringName computedName = i < ChannelSampleCount ? $"NativeEye{i}" : $"NativeMouth{i - ChannelSampleCount}";
            receiverMesh.AddBlendShape(computedName);
        }

        using var arrays = original.SurfaceGetArrays(0);
        var shapes = new Godot.Collections.Array<Godot.Collections.Array>();
        for (int i = 0; i < ChannelBlendShapeCount; i++)
        {
            float eyes = i < ChannelSampleCount ? _eyeSamples[i] : MaximumOpenness;
            float mouth = i >= ChannelSampleCount ? _mouthSamples[i - ChannelSampleCount] : 0;
            var vertices = Sample(
                frame.Name,
                0,
                eyes,
                mouth);
            var transforms = i < ChannelSampleCount && transformsForEye is not null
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
        global::Godot.ArrayMesh receiverMesh2 = mesh;
        global::Godot.Material computedMaterial = original.SurfaceGetMaterial(0);
        receiverMesh2.SurfaceSetMaterial(0, computedMaterial);
        instance.Mesh = mesh;
        _meshes.Add(instance);
        _meshNames.Add(instance.Name);
        _lastEye = _lastMouth = float.NaN;
    }

    public void Retarget(IEnumerable<MeshInstance3D> meshes)
    {
        _meshes.Clear();
        global::System.Collections.Generic.List<global::Godot.MeshInstance3D> receiverMeshes = _meshes;
        global::System.Collections.Generic.IEnumerable<global::Godot.MeshInstance3D> computedCollection = meshes.Where(
            mesh => _meshNames.Contains(mesh.Name) && mesh.GetBlendShapeCount() is ChannelBlendShapeCount or TransitionBlendShapeCount);
        receiverMeshes.AddRange(
            computedCollection);
        _lastEye = _lastMouth = float.NaN;
        _lastEyeBlend = _lastMouthBlend = _lastBrowBlend = float.NaN;
    }

    private static CharacterMorphChannel Channel(CharacterMorphMode mode)
    {
        return mode switch
        {
            CharacterMorphMode.Eyes or CharacterMorphMode.AlternateEyes => CharacterMorphChannel.Eyes,
            CharacterMorphMode.Mouth => CharacterMorphChannel.Mouth,
            CharacterMorphMode.Brows => CharacterMorphChannel.Brows,
            _ => CharacterMorphChannel.None
        };
    }

    private int ExpressionIndex(CharacterMorphChannel channel, bool previous)
    {
        return channel switch
        {
            CharacterMorphChannel.Eyes => previous && _expression.PreviousEyes >= 0 ? _expression.PreviousEyes : _expression.Eyes,
            CharacterMorphChannel.Mouth => previous && _expression.PreviousMouth >= 0 ? _expression.PreviousMouth : _expression.Mouth,
            CharacterMorphChannel.None or CharacterMorphChannel.Brows => _browStyle * BrowExpressionsPerStyle + (previous && _expression.PreviousBrow >= 0 ? _expression.PreviousBrow : _expression.Brow),
            _ => _browStyle * BrowExpressionsPerStyle + (previous && _expression.PreviousBrow >= 0 ? _expression.PreviousBrow : _expression.Brow),
        };
    }

    private MorphInterval? TransitionKeys(MorphTrack track, float coordinate, bool previous)
    {
        var channel = Channel(track.Mode);
        int current = ExpressionIndex(channel, false);
        float currentTime = current * ChannelSampleCount + coordinate;
        var interval = Interval(track.Keys, current, currentTime);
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
        if (!previous)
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
        XxSurface source)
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
                    global::Godot.ArrayMesh receiverMesh3 = mesh;
                    global::Godot.StringName computedName2 = $"NativeChannel{channel}_{endpoint}_{knot}";
                    receiverMesh3.AddBlendShape(computedName2);
                }
            }
        }

        using var arrays = original.SurfaceGetArrays(0);
        // Three channel weights sum to three. With normalized absolute shapes
        // the base contributes -2*canonical, retaining each channel's delta once.
        arrays[(int)Mesh.ArrayType.Vertex] = source.Vertices.Select(
            vertex => vertex.Position).ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = source.Vertices.Select(
            vertex => vertex.Normal.Normalized()).ToArray();
        var owners = Enumerable.Repeat((int)CharacterMorphChannel.None, source.Vertices.Length).ToArray();
        foreach (var track in _tracks.Where(
            track => track.Mesh == name))
        {
            foreach (int vertex in track.MeshIndices)
            {
                if (vertex < owners.Length)
                {
                    owners[vertex] = (int)Channel(track.Mode);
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
                        ? Coordinate(openness, _expression.MouthOpenness, _expression.MouthMinimum)
                        : Coordinate(openness, _expression.EyeOpenness);
                    var vertices = (XxVertex[])source.Vertices.Clone();
                    foreach (var track in _tracks.Where(
                        track => track.Mesh == name && Channel(track.Mode) == morphChannel))
                    {
                        bool previous = endpoint == 0;
                        if (TransitionKeys(track, coordinate, previous) is not { } interval)
                        {
                            continue;
                        }

                        var (first, last, blend) = interval;
                        for (int j = 0; j < track.MeshIndices.Length; j++)
                        {
                            int vertex = track.MeshIndices[j], morph = track.MorphIndices[j];
                            if (vertex >= vertices.Length || owners[vertex] != channel ||
                                morph >= first.Positions.Length || morph >= last.Positions.Length)
                            {
                                continue;
                            }

                            vertices[vertex] = vertices[vertex] with
                            {
                                Position = first.Positions[morph].Lerp(last.Positions[morph], blend),
                                Normal = source.MorphNormals ? first.Normals[morph].Lerp(last.Normals[morph], blend)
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
        global::Godot.ArrayMesh receiverMesh4 = mesh;
        global::Godot.Material computedMaterial2 = original.SurfaceGetMaterial(0);
        receiverMesh4.SurfaceSetMaterial(0, computedMaterial2);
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
        var source = _source[mesh][surfaceIndex];
        var vertices = (XxVertex[])source.Vertices.Clone();
        foreach (var track in _tracks.Where(
            track => track.Mesh == mesh))
        {
            var channel = Channel(track.Mode);
            float coordinate = channel == CharacterMorphChannel.Mouth ? Coordinate(mouth, _expression.MouthOpenness, _expression.MouthMinimum)
                : Coordinate(eyes, _expression.EyeOpenness);
            if (TransitionKeys(track, coordinate, false) is not { } interval ||
                TransitionKeys(track, coordinate, true) is not { } previousInterval)
            {
                continue;
            }

            var (first, last, fraction) = interval;
            var (previousFirst, previousLast, previousFraction) = previousInterval;
            float channelProgress = channel switch
            {
                CharacterMorphChannel.Eyes => eyeBlend,
                CharacterMorphChannel.Mouth => mouthBlend,
                CharacterMorphChannel.None or CharacterMorphChannel.Brows => browBlend,
                _ => browBlend
            };
            float progress = Mathf.Clamp(channelProgress, 0, 1);
            for (int j = 0; j < track.MeshIndices.Length; j++)
            {
                int vertex = track.MeshIndices[j], morph = track.MorphIndices[j];
                if (vertex >= vertices.Length || morph >= first.Positions.Length || morph >= last.Positions.Length ||
                    morph >= previousFirst.Positions.Length || morph >= previousLast.Positions.Length)
                {
                    continue;
                }

                var previousPosition = previousFirst.Positions[morph].Lerp(previousLast.Positions[morph], previousFraction);
                var currentPosition = first.Positions[morph].Lerp(last.Positions[morph], fraction);
                var position = previousPosition.Lerp(currentPosition, progress);
                var normal = vertices[vertex].Normal;
                if (source.MorphNormals)
                {
                    var previousNormal = previousFirst.Normals[morph].Lerp(previousLast.Normals[morph], previousFraction);
                    var currentNormal = first.Normals[morph].Lerp(last.Normals[morph], fraction);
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
        var surface = _source[mesh][surfaceIndex];
        var vertices = (XxVertex[])surface.Vertices.Clone();
        foreach (var track in _tracks)
        {
            if (track.Mesh != mesh)
            {
                continue;
            }

            int expression = track.Mode switch
            {
                CharacterMorphMode.Eyes or CharacterMorphMode.AlternateEyes => _expression.Eyes,
                CharacterMorphMode.Mouth => _expression.Mouth,
                CharacterMorphMode.Brows => _browStyle * BrowExpressionsPerStyle + _expression.Brow,
                _ => 0,
            };
            float coordinate = track.Mode == CharacterMorphMode.Mouth
                ? Coordinate(mouthOpenness, _expression.MouthOpenness, _expression.MouthMinimum)
                : Coordinate(eyeOpenness, _expression.EyeOpenness);
            float time = expression * ChannelSampleCount + coordinate;
            var interval = Interval(track.Keys, expression, time);
            if (interval is null)
            {
                // Match the static loader's neutral fallback for unsupported expression blocks.
                int neutral = track.Mode == CharacterMorphMode.Brows ? _browStyle * BrowExpressionsPerStyle : 0;
                int neutralOpenness = track.Mode == CharacterMorphMode.Mouth ? 0 : MaximumOpenness;
                float neutralTime = neutral * ChannelSampleCount + Coordinate(neutralOpenness);
                interval = Interval(track.Keys, neutral, neutralTime);
                if (interval is null)
                {
                    continue;
                }
            }
            var (first, last, blend) = interval;
            for (int j = 0; j < track.MeshIndices.Length; j++)
            {
                int index = track.MeshIndices[j], morph = track.MorphIndices[j];
                if (index >= vertices.Length || morph >= first.Positions.Length || morph >= last.Positions.Length)
                {
                    continue;
                }

                var vertex = vertices[index];
                vertices[index] = vertex with
                {
                    Position = first.Positions[morph].Lerp(last.Positions[morph], blend),
                    Normal = surface.MorphNormals ? first.Normals[morph].Lerp(last.Normals[morph], blend) : vertex.Normal,
                };
            }
        }

        return vertices;
    }

    private static MorphInterval? Interval(
        SortedDictionary<int, MorphKey> keys,
        int expression,
        float time)
    {
        MorphKey first;
        MorphKey last;
        float blend = 0;
        var block = keys.Where(
            pair => pair.Key / ChannelSampleCount == expression).ToArray();
        if (block.Length == 0)
        {
            return null;
        }

        first = last = block[0].Value;
        for (int i = 0; i < block.Length - 1; i++)
        {
            if (time >= block[i].Key && time <= block[i + 1].Key)
            {
                first = block[i].Value;
                last = block[i + 1].Value;
                blend = (time - block[i].Key) / (block[i + 1].Key - block[i].Key);

                return new MorphInterval(first, last, blend);
            }
        }

        if (time >= block[^1].Key)
        {
            first = last = block[^1].Value;
        }

        return new MorphInterval(first, last, blend);
    }

    public void Apply(
        float eyeOpenness,
        float mouthOpenness,
        float eyeBlend = 1,
        float mouthBlend = 1,
        float browBlend = 1)
    {
        float eyes = Mathf.Clamp(eyeOpenness, 0, MaximumOpenness), mouth = Mathf.Clamp(mouthOpenness, 0, MaximumOpenness);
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
                    global::Godot.MeshInstance3D computedMesh = mesh;
                    int computedStart = channel * ChannelBlendShapeCount;
                    float computedValue = openness;
                    float[] computedTimes = times;
                    float computedWeight = 1 - progress;
                    SetWeights(
                        computedMesh,
                        computedStart,
                        computedValue,
                        computedTimes,
                        computedWeight);
                    global::Godot.MeshInstance3D computedMesh2 = mesh;
                    int computedStart2 = channel * ChannelBlendShapeCount + ChannelSampleCount;
                    SetWeights(
                        computedMesh2,
                        computedStart2,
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
        int start,
        float value,
        float[] times,
        float weight = 1)
    {
        int first = 0;
        while (first < ChannelSampleCount - 2 && value > times[first + 1])
        {
            first++;
        }

        float range = times[first + 1] - times[first];
        float blend = range > 0 ? (value - times[first]) / range : 0;
        for (int i = 0; i < ChannelSampleCount; i++)
        {
            global::Godot.MeshInstance3D receiverMesh5 = mesh;
            int computedBlendShapeIdx = start + i;
            float computedValue2 = weight * (i == first ? 1 - blend : i == first + 1 ? blend : 0);
            receiverMesh5.SetBlendShapeValue(computedBlendShapeIdx, computedValue2);
        }
    }

    private static BakedVertices Bake(
        XxVertex[] vertices,
        Dictionary<int, Transform3D> bones,
        Transform3D frame)
    {
        var positions = new Vector3[vertices.Length];
        var normals = new Vector3[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            var vertex = vertices[i];
            float total = 0;
            for (int j = 0; j < MaximumBoneInfluences; j++)
            {
                int bone = (byte)(vertex.BoneIndices >> (BoneIndexBits * j));
                float weight = j == MaximumBoneInfluences - 1 ? 1 - vertex.Weights.X - vertex.Weights.Y - vertex.Weights.Z : vertex.Weights[j];
                if (bone == byte.MaxValue || weight <= 0 || !bones.TryGetValue(bone, out var transform))
                {
                    continue;
                }

                positions[i] += (transform * vertex.Position) * weight;
                normals[i] += (transform.Basis * vertex.Normal) * weight;
                total += weight;
            }
            positions[i] = total > 0 ? positions[i] / total : frame * vertex.Position;
            normals[i] = (total > 0 ? normals[i] : frame.Basis * vertex.Normal).Normalized();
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
        _random = random ?? CampusRandom.Shared.Draw;
        _duration = NextDuration();
        _due = _duration;
        _repeat = _random() / RepeatDivisor + 1;
    }

    public float Update(double delta)
    {
        _clock += Math.Max(0, delta) * MillisecondsPerSecond;
        int now = (int)Math.Min(_clock, int.MaxValue);
        int remaining = _due - now;
        float fraction = Math.Max(remaining, 0) / (float)_duration;
        float rawOpenness = _state switch
        {
            BlinkState.Waiting => MaximumOpenness,
            BlinkState.Closing => MaximumOpenness * fraction,
            BlinkState.Opening => MaximumOpenness * (1 - fraction),
            _ => MaximumOpenness * (1 - fraction)
        };
        float openness = Mathf.Clamp(rawOpenness, 0, MaximumOpenness);
        if (now <= _due)
        {
            return openness;
        }

        switch (_state)
        {
            case BlinkState.Opening:
                ScheduleWait(now);
                break;
            case BlinkState.Waiting:
                BeginClosing(now);
                break;
            case BlinkState.Closing:
                if (--_repeat < 1)
                {
                    BeginOpening(now);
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
        int q = _random() / (RandomMaximum / scale);
        float u = q / (float)scale;
        _due = now + (int)((2 - u) * u * scale) * waitMultiplierMilliseconds;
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
