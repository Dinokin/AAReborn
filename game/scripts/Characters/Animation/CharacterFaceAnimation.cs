using Godot;

// Native morph samples are compiled once; playback changes only GPU blend weights.
internal sealed class CharacterFaceAnimation
{
    internal const float OpennessCap = 8.99899959564209f;
    internal sealed record MorphKey(Vector3[] Positions, Vector3[] Normals);
    internal sealed record MorphTrack(
        string Mesh,
        ushort[] MeshIndices,
        ushort[] MorphIndices,
        int Mode,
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
            9
        };
        if (range != 0)
        {
            for (int key = 1; key <= 8; key++)
            {
                float time = (key - minimum) * 9 / range;
                if (time > 0 && time < 9)
                {
                    times.Add(time);
                }
            }
        }

        var result = times.ToList();
        while (result.Count < 10)
        {
            int largest = 0;
            for (int i = 1; i < result.Count - 1; i++)
            {
                if (result[i + 1] - result[i] > result[largest + 1] - result[largest])
                {
                    largest = i;
                }
            }

            result.Insert(largest + 1, (result[largest] + result[largest + 1]) * 0.5f);
        }

        return result.ToArray();
    }

    internal static float Coordinate(float openness, float maximum = 9, float minimum = 0)
    {
        return minimum + (Math.Min(maximum, OpennessCap) - minimum) *
            Mathf.Clamp(float.IsFinite(openness) ? openness : 0, 0, 9) * (1f / 9f);
    }

    public Transform3D GetBrowPose(float openness, Transform3D basePose)
    {
        if (_brows.Length == 0)
        {
            return basePose;
        }

        float time = _expression.Eyes is >= 4 and <= 7 ? Math.Min(_expression.EyeOpenness, OpennessCap)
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
                return _brows[i].Value.Lerp(_brows[i + 1].Value,
                    (time - _brows[i].Key) / (_brows[i + 1].Key - _brows[i].Key));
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
        Func<float, (Dictionary<int, Transform3D> Bones, Transform3D Frame)>? transformsForEye = null)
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
        for (int i = 0; i < 20; i++)
        {
            mesh.AddBlendShape(i < 10 ? $"NativeEye{i}" : $"NativeMouth{i - 10}");
        }

        using var arrays = original.SurfaceGetArrays(0);
        var shapes = new Godot.Collections.Array<Godot.Collections.Array>();
        for (int i = 0; i < 20; i++)
        {
            float eyes = i < 10 ? _eyeSamples[i] : 9;
            float mouth = i >= 10 ? _mouthSamples[i - 10] : 0;
            var vertices = Sample(
                frame.Name,
                0,
                eyes,
                mouth);
            var transforms = i < 10 && transformsForEye is not null
                ? transformsForEye(eyes) : (bones, openFrame);
            Vector3[] positions, normals;
            if (skinned)
            {
                positions = vertices.Select(
                    vertex => vertex.Position).ToArray();
                normals = vertices.Select(
                    vertex => vertex.Normal.Normalized()).ToArray();
            }
            else
            {
                Bake(
                    vertices,
                    transforms.Item1,
                    transforms.Item2,
                    out positions,
                    out normals);
            }

            var shape = new Godot.Collections.Array();
            shape.Resize((int)Mesh.ArrayType.Max);
            shape[(int)Mesh.ArrayType.Vertex] = positions;
            shape[(int)Mesh.ArrayType.Normal] = normals;
            shapes.Add(shape);
        }
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, shapes);
        mesh.SurfaceSetMaterial(0, original.SurfaceGetMaterial(0));
        instance.Mesh = mesh;
        _meshes.Add(instance);
        _meshNames.Add(instance.Name);
        _lastEye = _lastMouth = float.NaN;
    }

    public void Retarget(IEnumerable<MeshInstance3D> meshes)
    {
        _meshes.Clear();
        _meshes.AddRange(
            meshes.Where(
                mesh => _meshNames.Contains(mesh.Name) && mesh.GetBlendShapeCount() is 20 or 60));
        _lastEye = _lastMouth = float.NaN;
        _lastEyeBlend = _lastMouthBlend = _lastBrowBlend = float.NaN;
    }

    private static int Channel(int mode)
    {
        return mode switch
        {
            3 or 4 => 0,
            5 => 1,
            6 => 2,
            _ => -1
        };
    }

    private int ExpressionIndex(int channel, bool previous)
    {
        return channel switch
        {
            0 => previous && _expression.PreviousEyes >= 0 ? _expression.PreviousEyes : _expression.Eyes,
            1 => previous && _expression.PreviousMouth >= 0 ? _expression.PreviousMouth : _expression.Mouth,
            _ => _browStyle * 7 + (previous && _expression.PreviousBrow >= 0 ? _expression.PreviousBrow : _expression.Brow),
        };
    }

    private bool TransitionKeys(
        MorphTrack track,
        float coordinate,
        bool previous,
        out MorphKey first,
        out MorphKey last,
        out float blend)
    {
        int channel = Channel(track.Mode);
        int current = ExpressionIndex(channel, false);
        if (!Interval(
            track.Keys,
            current,
            current * 10 + coordinate,
            out first,
            out last,
            out blend))
        {
            int neutral = channel == 2 ? _browStyle * 7 : 0;
            if (!Interval(
                track.Keys,
                neutral,
                neutral * 10 + coordinate,
                out first,
                out last,
                out blend))
            {
                return false;
            }
        }
        if (!previous)
        {
            return true;
        }

        int old = ExpressionIndex(channel, true);
        // Native 610B60/610350/60FD00 reuse the CURRENT interval fraction
        // when interpolating the previous expression's pair of keys.
        if (Interval(
            track.Keys,
            old,
            old * 10 + coordinate,
            out var oldFirst,
            out var oldLast,
            out _))
        {
            first = oldFirst;
            last = oldLast;
        }

        return true;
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
        for (int channel = 0; channel < 3; channel++)
        {
            for (int endpoint = 0; endpoint < 2; endpoint++)
            {
                for (int knot = 0; knot < 10; knot++)
                {
                    mesh.AddBlendShape($"NativeChannel{channel}_{endpoint}_{knot}");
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
        var owners = Enumerable.Repeat(-1, source.Vertices.Length).ToArray();
        foreach (var track in _tracks.Where(
            track => track.Mesh == name))
        {
            foreach (int vertex in track.MeshIndices)
            {
                if (vertex < owners.Length)
                {
                    owners[vertex] = Channel(track.Mode);
                }
            }
        }

        var shapes = new Godot.Collections.Array<Godot.Collections.Array>();
        for (int channel = 0; channel < 3; channel++)
        {
            for (int endpoint = 0; endpoint < 2; endpoint++)
            {
                for (int knot = 0; knot < 10; knot++)
                {
                    float openness = (channel == 1 ? _mouthSamples : _eyeSamples)[knot];
                    float coordinate = channel == 1
                        ? Coordinate(openness, _expression.MouthOpenness, _expression.MouthMinimum)
                        : Coordinate(openness, _expression.EyeOpenness);
                    var vertices = (XxVertex[])source.Vertices.Clone();
                    foreach (var track in _tracks.Where(
                        track => track.Mesh == name && Channel(track.Mode) == channel))
                    {
                        if (!TransitionKeys(
                            track,
                            coordinate,
                            endpoint == 0,
                            out var first,
                            out var last,
                            out float blend))
                        {
                            continue;
                        }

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
        mesh.SurfaceSetMaterial(0, original.SurfaceGetMaterial(0));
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
            int channel = Channel(track.Mode);
            float coordinate = channel == 1 ? Coordinate(mouth, _expression.MouthOpenness, _expression.MouthMinimum)
                : Coordinate(eyes, _expression.EyeOpenness);
            if (!TransitionKeys(
                track,
                coordinate,
                false,
                out var first,
                out var last,
                out float fraction) ||
                !TransitionKeys(
                    track,
                    coordinate,
                    true,
                    out var previousFirst,
                    out var previousLast,
                    out float previousFraction))
            {
                continue;
            }

            float progress = Mathf.Clamp(channel switch
            {
                0 => eyeBlend,
                1 => mouthBlend,
                _ => browBlend
            }, 0, 1);
            for (int j = 0; j < track.MeshIndices.Length; j++)
            {
                int vertex = track.MeshIndices[j], morph = track.MorphIndices[j];
                if (vertex >= vertices.Length || morph >= first.Positions.Length || morph >= last.Positions.Length ||
                    morph >= previousFirst.Positions.Length || morph >= previousLast.Positions.Length)
                {
                    continue;
                }

                vertices[vertex] = vertices[vertex] with
                {
                    Position = previousFirst.Positions[morph].Lerp(previousLast.Positions[morph], previousFraction)
                        .Lerp(first.Positions[morph].Lerp(last.Positions[morph], fraction), progress),
                    Normal = source.MorphNormals ? previousFirst.Normals[morph].Lerp(previousLast.Normals[morph], previousFraction)
                        .Lerp(first.Normals[morph].Lerp(last.Normals[morph], fraction), progress) : vertices[vertex].Normal,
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
                3 or 4 => _expression.Eyes,
                5 => _expression.Mouth,
                6 => _browStyle * 7 + _expression.Brow,
                _ => 0,
            };
            float coordinate = track.Mode == 5
                ? Coordinate(mouthOpenness, _expression.MouthOpenness, _expression.MouthMinimum)
                : Coordinate(eyeOpenness, _expression.EyeOpenness);
            float time = expression * 10 + coordinate;
            if (!Interval(
                track.Keys,
                expression,
                time,
                out var first,
                out var last,
                out float blend))
            {
                // Match the static loader's neutral fallback for unsupported expression blocks.
                int neutral = track.Mode == 6 ? _browStyle * 7 : 0;
                if (!Interval(
                    track.Keys,
                    neutral,
                    neutral * 10 + Coordinate(track.Mode == 5 ? 0 : 9),
                    out first,
                    out last,
                    out blend))
                {
                    continue;
                }
            }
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

    private static bool Interval(
        SortedDictionary<int, MorphKey> keys,
        int expression,
        float time,
        out MorphKey first,
        out MorphKey last,
        out float blend)
    {
        first = last = null!;
        blend = 0;
        var block = keys.Where(
            pair => pair.Key / 10 == expression).ToArray();
        if (block.Length == 0)
        {
            return false;
        }

        first = last = block[0].Value;
        for (int i = 0; i < block.Length - 1; i++)
        {
            if (time >= block[i].Key && time <= block[i + 1].Key)
            {
                first = block[i].Value;
                last = block[i + 1].Value;
                blend = (time - block[i].Key) / (block[i + 1].Key - block[i].Key);

                return true;
            }
        }

        if (time >= block[^1].Key)
        {
            first = last = block[^1].Value;
        }

        return true;
    }

    public void Apply(
        float eyeOpenness,
        float mouthOpenness,
        float eyeBlend = 1,
        float mouthBlend = 1,
        float browBlend = 1)
    {
        float eyes = Mathf.Clamp(eyeOpenness, 0, 9), mouth = Mathf.Clamp(mouthOpenness, 0, 9);
        bool eyeChanged = eyes != _lastEye, mouthChanged = mouth != _lastMouth;
        bool blendsChanged = eyeBlend != _lastEyeBlend || mouthBlend != _lastMouthBlend || browBlend != _lastBrowBlend;
        if (!eyeChanged && !mouthChanged && !blendsChanged)
        {
            return;
        }

        foreach (var mesh in _meshes)
        {
            if (mesh.GetBlendShapeCount() == 60)
            {
                for (int channel = 0; channel < 3; channel++)
                {
                    float progress = Mathf.Clamp(channel switch
                    {
                        0 => eyeBlend,
                        1 => mouthBlend,
                        _ => browBlend
                    }, 0, 1);
                    float openness = channel == 1 ? mouth : eyes;
                    float[] times = channel == 1 ? _mouthSamples : _eyeSamples;
                    SetWeights(
                        mesh,
                        channel * 20,
                        openness,
                        times,
                        1 - progress);
                    SetWeights(
                        mesh,
                        channel * 20 + 10,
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
                    10,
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
        while (first < 8 && value > times[first + 1])
        {
            first++;
        }

        float range = times[first + 1] - times[first];
        float blend = range > 0 ? (value - times[first]) / range : 0;
        for (int i = 0; i < 10; i++)
        {
            mesh.SetBlendShapeValue(start + i, weight * (i == first ? 1 - blend : i == first + 1 ? blend : 0));
        }
    }

    private static void Bake(
        XxVertex[] vertices,
        Dictionary<int, Transform3D> bones,
        Transform3D frame,
        out Vector3[] positions,
        out Vector3[] normals)
    {
        positions = new Vector3[vertices.Length];
        normals = new Vector3[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            var vertex = vertices[i];
            float total = 0;
            for (int j = 0; j < 4; j++)
            {
                int bone = (byte)(vertex.BoneIndices >> (8 * j));
                float weight = j == 3 ? 1 - vertex.Weights.X - vertex.Weights.Y - vertex.Weights.Z : vertex.Weights[j];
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
    }
}

// 0x60EFC0/0x60F010 defaults and 0x611220/0x611330 scheduler. Random values retain
// the original CRT range; the replacement's seed and invocation cadence may differ.
internal sealed class NativeBlink
{
    private readonly Func<int> _random;
    private double _clock;
    private int _state = 1;
    private int _duration;
    private int _due;
    private int _repeat;

    public NativeBlink(Func<int>? random = null)
    {
        _random = random ?? CampusRandom.Shared.Draw;
        _duration = NextDuration();
        _due = _duration;
        _repeat = _random() / 0x2aaa + 1;
    }

    public float Update(double delta)
    {
        _clock += Math.Max(0, delta) * 1000;
        int now = (int)Math.Min(_clock, int.MaxValue);
        float fraction = Math.Max(_due - now, 0) / (float)_duration;
        float openness = Mathf.Clamp(_state switch
        {
            0 => 9,
            1 => 9 * fraction,
            _ => 9 * (1 - fraction)
        }, 0, 9);
        if (now <= _due)
        {
            return openness;
        }

        switch (_state)
        {
            case -1:
                const int scale = 30;
                int q = _random() / (0x7fff / scale);
                float u = q / (float)scale;
                _due = now + (int)((2 - u) * u * scale) * 200;
                _state = 0;
                break;
            case 0:
                _duration = NextDuration();
                _due = now + _duration;
                _repeat = _random() / 0x2aaa + 1;
                _state = 1;
                break;
            case 1:
                if (--_repeat >= 1)
                {
                    break;
                }

                _duration = NextDuration();
                _due = now + _duration;
                _state = -1;
                break;
        }

        return openness;
    }

    private int NextDuration()
    {
        return _random() / 0x28f + 150;
    }
}
