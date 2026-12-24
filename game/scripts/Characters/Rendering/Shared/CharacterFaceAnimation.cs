using System.Buffers;
using System.Runtime.InteropServices;
using AAReborn.Formats.Original.Models;
using Godot;
using Godot.Collections;
using Range = System.Range;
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
    private const int VertexBudget = 65536;
    private const float FirstTimedMouthFrame = 200;
    private const float SecondTimedMouthFrame = 250;
    private const int ChannelSampleCount = 10;
    internal const int ChannelBlendShapeCount = 20;
    private const int MaximumOpenness = 9;
    private const int BrowExpressionsPerStyle = 7;
    private const int TransitionEndpointCount = 2;
    private const int MeshExpressionCacheLimit = 32;
    private const int PlainOffset = 3 * ChannelBlendShapeCount;
    private readonly List<NativeFace.WeightBinding> _bindings = [];
    private readonly int _browStyle;
    private readonly KeyValuePair<int, Vector3>[] _brows;
    private readonly float[] _eyeSamples = new float[ChannelSampleCount];
    private readonly List<AnimatedMesh> _meshes = [];
    private readonly float[] _mouthSamples = new float[ChannelSampleCount];
    private readonly List<SkinnedSurface> _skinnedSurfaces = [];

    private readonly System.Collections.Generic.Dictionary<string, XxSurface[]> _sourceSurfacesByMesh;
    private readonly List<NativeFace.WeightTrack> _tracks = [];
    private readonly System.Collections.Generic.Dictionary<string, MorphTrack[]> _tracksByMesh;
    private CharacterFaceExpression _expression;
    private float[] _scratch = [];
    private NativeFace.ExpressionSelection _selection;
    private NativeFace.WeightState _weights;

    internal CharacterFaceAnimation(IEnumerable<XxFrame> frames, Motion motion, int browStyle, CharacterFaceExpression expression)
    {
        _tracksByMesh = motion.Tracks.GroupBy(track => track.Mesh, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
        _sourceSurfacesByMesh = new System.Collections.Generic.Dictionary<string, XxSurface[]>(_tracksByMesh.Count, StringComparer.Ordinal);

        foreach (XxFrame frame in frames)
        {
            if (!_tracksByMesh.ContainsKey(frame.Name) || _sourceSurfacesByMesh.ContainsKey(frame.Name))
                continue;

            _sourceSurfacesByMesh.Add(frame.Name, frame.Surfaces is [XxSurface source]
                ?
                [
                    source with
                    {
                        Vertices = (XxVertex[])source.Vertices.Clone()
                    }
                ]
                : []);

            if (_sourceSurfacesByMesh.Count == _tracksByMesh.Count)
                break;
        }

        _brows = motion.Brows;
        _browStyle = browStyle;
        SelectSamples(expression, true);
    }

    internal byte[]? ExpressionMotion { private get; set; }

    private void SelectSamples(CharacterFaceExpression expression, bool initialize = false)
    {
        bool eyes = initialize || expression.EyeOpenness != _expression.EyeOpenness;
        bool mouth = initialize || expression.TimedMouthStart != _expression.TimedMouthStart || expression.MouthOpenness != _expression.MouthOpenness || expression.MouthMinimum != _expression.MouthMinimum;
        _expression = expression;
        _selection = NativeFace.SelectChannels(expression, _browStyle, eyes ? _eyeSamples : null, mouth ? _mouthSamples : null);
    }

    public void SelectExpression(CharacterFaceExpression expression)
    {
        SelectSamples(expression);
        _meshes.Clear();

        foreach (SkinnedSurface surface in _skinnedSurfaces)
            AttachSkinned(surface);

        _weights = default;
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

    internal unsafe void ApplyBrow(CharacterSkeleton rig, int bone, float openness)
    {
        var request = new NativeFace.Brow(rig.Handle, bone, openness, _expression.EyeOpenness)
        {
            Expression = _expression.Eyes
        };

        fixed (KeyValuePair<int, Vector3>* keys = _brows)
        {
            NativeFace.Runtime->ApplyBrow(keys, _brows.Length, request);
        }
    }

    internal bool NeedsChannels(XxFrame frame) => frame.Surfaces.Length == 1 && _sourceSurfacesByMesh.TryGetValue(frame.Name, out XxSurface[]? sources) && sources.Length == 1;

    public unsafe void Attach(MeshInstance3D instance, XxFrame frame, System.Collections.Generic.Dictionary<int, Transform3D> bones, Transform3D openFrame, Godot.Collections.Array? channels)
    {
        if (instance.Mesh is not ArrayMesh original || !_sourceSurfacesByMesh.TryGetValue(frame.Name, out XxSurface[]? surfaces) || surfaces.Length != 1 || original.GetSurfaceCount() != 1)
            return;

        MorphTrack[] tracks = _tracksByMesh.GetValueOrDefault(frame.Name) ?? [];

        if (instance.Skin is not null)
        {
            if (tracks.Length > 0)
            {
                var surface = new SkinnedSurface(instance, original, surfaces[0], tracks, channels);

                if (Palette is { } palette)
                {
                    AttachPalette(surface, palette);

                    return;
                }

                if (ExpressionMotion is not null)
                    surface.Keyframes = KeyframeMesh.Create(surface, this);

                _skinnedSurfaces.Add(surface);
                _weights = default;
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
        var mesh = new ArrayMesh
        {
            BlendShapeMode = Mesh.BlendShapeMode.Normalized
        };

        for (var blendShapeIndex = 0; blendShapeIndex < ChannelBlendShapeCount; blendShapeIndex++)
        {
            StringName blendShapeName = blendShapeIndex < ChannelSampleCount ? $"NativeEye{blendShapeIndex}" : $"NativeMouth{blendShapeIndex - ChannelSampleCount}";
            mesh.AddBlendShape(blendShapeName);
        }

        using Godot.Collections.Array arrays = original.SurfaceGetArrays(0);
        var shapes = new Array<Godot.Collections.Array>();

        XxSurface source = surfaces[0];
        int count = source.Vertices.Length;
        int capacity = Math.Min(ChannelBlendShapeCount, Math.Max(1, VertexBudget / Math.Max(1, count)));
        const int boneLimit = byte.MaxValue;
        int* slots = stackalloc int[boneLimit];
        Transform3D* transforms = stackalloc Transform3D[Math.Min(bones.Count, boneLimit)];
        new Span<int>(slots, boneLimit).Fill(-1);
        var next = 0;

        foreach ((int bone, Transform3D transform) in bones)
        {
            if ((uint)bone >= boneLimit)
                continue;

            slots[bone] = next;
            transforms[next++] = transform;
        }

        var input = new NativeFace.SurfaceInput
        {
            Open = new NativeFace.Geometry
            {
                Frame = openFrame
            },
            Slots = next == 0 ? null : slots,
            Bones = transforms,
            Count = count
        };

        NativeFace.MorphVertex[] vertices = ArrayPool<NativeFace.MorphVertex>.Shared.Rent(checked(count * capacity));
        Vector3[] geometry = ArrayPool<Vector3>.Shared.Rent(checked(count * 2));

        try
        {
            Span<Vector3> baked = geometry.AsSpan(0, count * 2);

            for (var first = 0; first < ChannelBlendShapeCount; first += capacity)
            {
                int batch = Math.Min(capacity, ChannelBlendShapeCount - first);

                for (var i = 0; i < count; i++)
                    vertices[i] = new NativeFace.MorphVertex(source.Vertices[i].Position, source.Vertices[i].Normal);

                for (var i = 1; i < batch; i++)
                    vertices.AsSpan(0, count).CopyTo(vertices.AsSpan(i * count, count));

                SampleVertices(source, tracks, vertices, first..(first + batch));

                for (var i = 0; i < batch; i++)
                {
                    Bake(source.Vertices, vertices.AsSpan(i * count, count), ref input, baked);
                    using var shape = new Godot.Collections.Array();
                    shape.Resize((int)Mesh.ArrayType.Max);
                    shape[(int)Mesh.ArrayType.Vertex] = baked[..count];
                    shape[(int)Mesh.ArrayType.Normal] = baked[count..];
                    shapes.Add(shape);
                }
            }
        }
        finally
        {
            ArrayPool<Vector3>.Shared.Return(geometry);
            ArrayPool<NativeFace.MorphVertex>.Shared.Return(vertices);
        }

        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, shapes);
        shapes.Clear();
        Material sourceMaterial = original.SurfaceGetMaterial(0);
        mesh.SurfaceSetMaterial(0, sourceMaterial);
        instance.Mesh = mesh;
        _meshes.Add(new AnimatedMesh(instance, []));
        _weights = default;
    }

    public void Retarget(IReadOnlyDictionary<string, MeshInstance3D> liveMeshes)
    {
        if (_paletteSurfaces is not null)
            for (int index = _paletteSurfaces.Count - 1; index >= 0; index--)
            {
                SkinnedSurface surface = _paletteSurfaces[index];

                if (liveMeshes.TryGetValue(surface.Instance.Name, out MeshInstance3D? live))
                {
                    NativeFace.CopyWeights(surface.Instance, live);
                    surface.Instance = live;

                    _paletteBindings[index] = _paletteBindings[index] with
                    {
                        Instance = live.GetInstanceId()
                    };
                }
                else
                {
                    _paletteSurfaces.RemoveAt(index);
                    _paletteBindings.RemoveAt(index);
                }
            }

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
                NativeFace.CopyWeights(animated.Mesh, live);

                _meshes[index] = animated with
                {
                    Mesh = live
                };
            }
            else
            {
                _meshes.RemoveAt(index);
            }
        }

        _weights = default;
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

    private NativeFace.ExpressionRequest TransitionRequest(MorphTrack track)
    {
        CharacterMorphChannel channel = Channel(track.MorphMode);
        NativeFace.ExpressionMode mode = track.MorphMode == CharacterMorphMode.TimedMouth ? NativeFace.ExpressionMode.Timed : NativeFace.ExpressionMode.Previous;

        return new NativeFace.ExpressionRequest(ChannelPose(channel), 0, mode, channel)
        {
            Style = _browStyle
        };
    }

    private static BakedVertices VertexGeometry(XxVertex[] vertices)
    {
        var positions = new Vector3[vertices.Length];
        var normals = new Vector3[vertices.Length];

        NativeFace.CopyGeometry(vertices, positions, normals);

        return new BakedVertices(positions, normals);
    }

    private ChannelExpression ChannelPose(CharacterMorphChannel channel)
    {
        return channel switch
        {
            CharacterMorphChannel.Eyes => _selection.Eyes,
            CharacterMorphChannel.Mouth => _selection.Mouth,
            CharacterMorphChannel.Brows or CharacterMorphChannel.None => _selection.Brows,
            _ => throw new ArgumentOutOfRangeException(nameof(channel))
        };
    }

    private void AttachSkinned(SkinnedSurface surface)
    {
        MorphLayout layout = _expression.TimedMouthStart.HasValue ? surface.Timed : surface.Ordinary;

        if (surface.Keyframes is { } keyframes && keyframes.Select(this))
        {
            if (surface.Instance.Mesh != keyframes.Mesh)
                surface.Instance.Mesh = keyframes.Mesh;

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

        var mesh = new ArrayMesh
        {
            BlendShapeMode = surface.Original.BlendShapeMode
        };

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
        var mesh = new ArrayMesh
        {
            BlendShapeMode = Mesh.BlendShapeMode.Normalized
        };

        var shapes = new Array<Godot.Collections.Array>();

        foreach (ChannelTracks group in layout.Groups)
        {
            for (var endpoint = 0; endpoint < TransitionEndpointCount; endpoint++)
            {
                for (var knot = 0; knot < ChannelSampleCount; knot++)
                    mesh.AddBlendShape($"NativeChannel{(int)group.Channel}_{endpoint}_{knot}");
            }

            if (ExpressionMotion is null || layout.Groups.Length == 1)
            {
                CompileSeries(new ShapeSeries(surface, layout, shapes, PhotoSide.Playback), group.Tracks, ChannelBlendShapeCount, default);

                continue;
            }

            ChannelExpression pose = ChannelPose(group.Channel);
            Array<Godot.Collections.Array>? targets = group.LastShapes;

            if (targets is null || group.LastExpression != pose)
            {
                targets = new Array<Godot.Collections.Array>();
                CompileSeries(new ShapeSeries(surface, layout, targets, PhotoSide.Playback), group.Tracks, ChannelBlendShapeCount, default);
                group.LastExpression = pose;
                group.LastShapes = targets;
            }

            shapes.AddRange(targets);
        }

        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, surface.Arrays, shapes);
        shapes.Clear();
        mesh.SurfaceSetMaterial(0, surface.Original.SurfaceGetMaterial(0));

        return mesh;
    }

    private unsafe void CompileSeries(ShapeSeries series, ReadOnlySpan<MorphTrack> tracks, int length, ReadOnlySpan<NativeFace.MorphSource> keys)
    {
        // Bound scratch use for large replacement faces while keeping a full channel in one batch for regular meshes.
        SkinnedSurface surface = series.Surface;
        int count = surface.Positions.Length;
        int capacity = Math.Min(length, Math.Max(1, VertexBudget / Math.Max(1, count)));
        int size = checked(capacity * count);
        Vector3[] positions = ArrayPool<Vector3>.Shared.Rent(size);
        bool morphNormals = surface.Source.MorphNormals;
        Vector3[] normals = morphNormals ? ArrayPool<Vector3>.Shared.Rent(size) : surface.Normals;

        try
        {
            using Variant fixedNormals = morphNormals ? default : surface.Arrays[(int)Mesh.ArrayType.Normal];
            var target = new MorphTarget(positions, normals, series.Layout.VertexOwners, morphNormals);
            var fitted = new SurfaceSide(surface.Positions, series.Side);

            for (var first = 0; first < length; first += capacity)
            {
                int batch = Math.Min(capacity, length - first);

                for (var i = 0; i < batch; i++)
                {
                    surface.Positions.CopyTo(positions, i * count);

                    if (morphNormals)
                        surface.Normals.CopyTo(normals, i * count);
                }

                foreach (MorphTrack track in tracks)
                {
                    if (track.Times.Length == 0)
                        continue;

                    NativeFace.ExpressionRequest request = TransitionRequest(track);

                    fixed (int* times = track.Times)
                    {
                        fixed (NativeFace.MorphSource* sources = keys.IsEmpty ? track.Sources.AsSpan() : keys)
                        {
                            fixed (float* openness = request.Kind == CharacterMorphChannel.Mouth ? _mouthSamples : _eyeSamples)
                            {
                                var sampling = new NativeFace.ChannelSampling
                                {
                                    Times = keys.IsEmpty ? times : null,
                                    Keys = sources,
                                    Openness = openness,
                                    Request = request,
                                    Count = track.Times.Length,
                                    First = first,
                                    Length = batch
                                };

                                SampleShapes(track, target, fitted, sampling);
                            }
                        }
                    }
                }

                for (var i = 0; i < batch; i++)
                {
                    using var shape = new Godot.Collections.Array();
                    shape.Resize((int)Mesh.ArrayType.Max);
                    shape[(int)Mesh.ArrayType.Vertex] = positions.AsSpan(i * count, count);
                    shape[(int)Mesh.ArrayType.Normal] = morphNormals ? normals.AsSpan(i * count, count) : fixedNormals;
                    series.Shapes.Add(shape);
                }
            }
        }
        finally
        {
            ArrayPool<Vector3>.Shared.Return(positions);

            if (morphNormals)
                ArrayPool<Vector3>.Shared.Return(normals);
        }
    }

    private static unsafe void SampleShapes(MorphTrack track, MorphTarget target, SurfaceSide surface, in NativeFace.ChannelSampling sampling)
    {
        fixed (ushort* vertices = track.MeshIndices, indices = track.MorphIndices)
        {
            fixed (CharacterMorphChannel* owners = target.VertexOwners)
            {
                fixed (Vector3* positions = target.Positions, normals = target.Normals, fitted = surface.Positions)
                {
                    var mapping = new NativeFace.Mapping
                    {
                        Vertices = vertices,
                        Indices = indices,
                        Owners = owners,
                        Fitted = fitted,
                        Count = track.MeshIndices.Length,
                        Channel = Channel(track.MorphMode),
                        Side = surface.Side switch
                        {
                            PhotoSide.Left => Side.Left,
                            PhotoSide.Right => Side.Right,
                            PhotoSide.Both or PhotoSide.Playback => Side.Both,
                            _ => throw new ArgumentOutOfRangeException(nameof(surface))
                        }
                    };

                    var mesh = new NativeFace.ShapeMesh
                    {
                        Positions = positions,
                        Normals = target.MorphNormals ? normals : null,
                        Count = target.VertexOwners.Length
                    };

                    NativeFace.Runtime->SampleChannel(sampling, null, &mesh, &mapping);
                }
            }
        }

        GC.KeepAlive(track);
    }

    private unsafe void SampleVertices(XxSurface source, MorphTrack[] tracks, NativeFace.MorphVertex[] vertices, Range range)
    {
        fixed (NativeFace.MorphVertex* output = vertices)
        {
            var series = new NativeFace.VertexSeries((nint)output, source.Vertices.Length, source.MorphNormals ? 1 : 0);

            foreach (MorphTrack track in tracks)
            {
                if (!UsesTrack(track) || track.Times.Length == 0)
                    continue;

                CharacterMorphChannel channel = Channel(track.MorphMode);
                NativeFace.ExpressionMode mode = track.MorphMode == CharacterMorphMode.TimedMouth ? NativeFace.ExpressionMode.Timed : NativeFace.ExpressionMode.Static;

                fixed (int* times = track.Times)
                {
                    fixed (NativeFace.MorphSource* keys = track.Sources)
                    {
                        fixed (ushort* mesh = track.MeshIndices, indices = track.MorphIndices)
                        {
                            fixed (float* openness = channel == CharacterMorphChannel.Mouth ? _mouthSamples : _eyeSamples)
                            {
                                var sampling = new NativeFace.ChannelSampling
                                {
                                    Times = times,
                                    Keys = keys,
                                    Openness = openness,
                                    Request = new NativeFace.ExpressionRequest(ChannelPose(channel), 0, mode, channel)
                                    {
                                        Style = _browStyle
                                    },
                                    Count = track.Times.Length,
                                    First = range.Start.Value,
                                    Length = range.End.Value - range.Start.Value
                                };

                                var mapping = new NativeFace.Mapping
                                {
                                    Vertices = mesh,
                                    Indices = indices,
                                    Count = track.MeshIndices.Length
                                };

                                NativeFace.Runtime->SampleVertices(sampling, ref mapping, series);
                            }
                        }
                    }
                }

                GC.KeepAlive(track);
            }
        }
    }

    private unsafe void ApplyWeights(in NativeFace.Morph openness, NativeFace.SamplingMode mode, NativeFace.FaceFrame frame)
    {
        if (_weights.Mode != mode)
        {
            _bindings.Clear();
            _tracks.Clear();

            if (mode == NativeFace.SamplingMode.Photo)
                BindPhotoWeights();
            else
                BindPlaybackWeights();
        }

        fixed (float* eyes = _eyeSamples, mouth = _mouthSamples, scratch = _scratch)
        {
            fixed (NativeFace.WeightBinding* bindings = CollectionsMarshal.AsSpan(_bindings))
            {
                fixed (NativeFace.WeightTrack* tracks = CollectionsMarshal.AsSpan(_tracks))
                {
                    fixed (KeyValuePair<int, Vector3>* keys = _brows)
                    {
                        frame.Keys = keys;
                        frame.KeyCount = _brows.Length;
                        var request = new NativeFace.WeightRequest(openness, mode, (nint)eyes, (nint)mouth);
                        var batch = new NativeFace.WeightBatch((nint)bindings, (nint)tracks, (nint)scratch, _bindings.Count);
                        NativeFace.Runtime->MorphWeights(ref _weights, ref request, batch, frame);
                    }
                }
            }
        }
    }

    internal unsafe void Advance(ref CharacterExpressionTransition transition, in NativeFace.FaceTick tick, ulong rig, int bone)
    {
        fixed (CharacterExpressionTransition* state = &transition)
        {
            var frame = new NativeFace.FaceFrame
            {
                Transition = state,
                Timing = tick.Timing,
                Delta = tick.Delta,
                Brow = new NativeFace.Brow(rig, bone, tick.Eyes, _expression.EyeOpenness)
                {
                    Expression = _expression.Eyes
                }
            };

            ApplyFrame(tick.Eyes, 0, frame);
        }
    }

    internal void Apply(float eyes, float mouth, ulong rig = 0, int bone = -1)
    {
        var frame = new NativeFace.FaceFrame
        {
            Brow = new NativeFace.Brow(rig, bone, PhotoRightEye.HasValue ? OpennessCap : eyes, _expression.EyeOpenness)
            {
                Expression = _expression.Eyes
            }
        };

        ApplyFrame(eyes, mouth, frame);
    }

    private void ApplyFrame(float eyes, float mouth, NativeFace.FaceFrame frame)
    {
        if (PhotoRightEye is { } right)
            ApplyWeights(new NativeFace.Morph(eyes, mouth, 0, 0, 0)
            {
                RightEye = right
            }, NativeFace.SamplingMode.Photo, frame);
        else
            ApplyWeights(new NativeFace.Morph(eyes, mouth, 1, 1, 1), NativeFace.SamplingMode.Playback, frame);
    }

    private void BindPlaybackWeights()
    {
        foreach ((MeshInstance3D mesh, CharacterMorphChannel[] channels, KeyframeMesh? keyframes) in _meshes)
        {
            ulong instance = mesh.GetInstanceId();

            if (keyframes is not null)
            {
                keyframes.Bind(this, instance);

                continue;
            }

            if (channels.Length == 0)
                _bindings.Add(new NativeFace.WeightBinding(instance, 0, PlainOffset, ChannelBlendShapeCount, NativeFace.DirectWeights));

            for (var slot = 0; slot < channels.Length; slot++)
                _bindings.Add(new NativeFace.WeightBinding(instance, slot * ChannelBlendShapeCount, ChannelOffset(channels[slot]), ChannelBlendShapeCount, NativeFace.DirectWeights));
        }
    }

    private static int ChannelOffset(CharacterMorphChannel channel)
    {
        return channel switch
        {
            CharacterMorphChannel.Eyes => 0,
            CharacterMorphChannel.Mouth => ChannelBlendShapeCount,
            CharacterMorphChannel.None or CharacterMorphChannel.Brows => 2 * ChannelBlendShapeCount,
            _ => throw new ArgumentOutOfRangeException(nameof(channel))
        };
    }

    private static unsafe void Bake(XxVertex[] source, ReadOnlySpan<NativeFace.MorphVertex> vertices, ref NativeFace.SurfaceInput input, Span<Vector3> geometry)
    {
        // Weighted transforms accumulate into both channels. Rigid transforms overwrite them.
        if (input.Slots != null)
            geometry.Clear();

        fixed (XxVertex* attributes = source)
        {
            fixed (NativeFace.MorphVertex* sampled = vertices)
            {
                fixed (Vector3* points = geometry)
                {
                    input.Open.Vertices = attributes;
                    input.Open.Positions = points;
                    input.Open.Normals = points + vertices.Length;
                    input.Sampled = sampled;
                    NativeFace.Runtime->PrepareSurface(input);
                }
            }
        }
    }

    private readonly record struct ShapeSeries(SkinnedSurface Surface, MorphLayout Layout, Array<Godot.Collections.Array> Shapes, PhotoSide Side);

    private readonly record struct SurfaceSide(Vector3[] Positions, PhotoSide Side);

    private enum TimedMouthExpression
    {
        FirstCycle = 20,
        SecondCycle = 21
    }

    private sealed record BakedVertices(Vector3[] Positions, Vector3[] Normals);
    private readonly record struct AnimatedMesh(MeshInstance3D Mesh, CharacterMorphChannel[] Channels, KeyframeMesh? Keyframes = null);

    internal sealed class MorphKey
    {
        private readonly Vector3[] _vectors;

        internal unsafe MorphKey(ReadOnlySpan<Vector3> positions, ReadOnlySpan<Vector3> normals)
        {
            // Multiple track slots can reference one key. The native table borrows its stable storage during sampling.
            _vectors = GC.AllocateUninitializedArray<Vector3>(positions.Length + normals.Length, true);
            positions.CopyTo(_vectors);
            normals.CopyTo(_vectors.AsSpan(positions.Length));

            fixed (Vector3* start = _vectors)
            {
                Source = new NativeFace.MorphSource((nint)start, positions.Length);
            }
        }

        internal NativeFace.MorphSource Source { get; }
        internal ReadOnlySpan<Vector3> Positions => _vectors.AsSpan(0, Source.Count);
        internal ReadOnlySpan<Vector3> Normals => _vectors.AsSpan(Source.Count);
    }

    internal sealed record MorphTrack
    {
        internal MorphTrack(SortedDictionary<int, MorphKey> keys)
        {
            Times = new int[keys.Count];
            Samples = new MorphKey[keys.Count];
            Sources = new NativeFace.MorphSource[keys.Count];
            var slot = 0;

            foreach ((int time, MorphKey key) in keys)
            {
                Times[slot] = time;
                Samples[slot] = key;
                Sources[slot] = key.Source;
                slot++;
            }

            var start = 0;

            while (start < Times.Length)
            {
                int expression = Times[start] / ChannelSampleCount;
                int end = start + 1;

                while (end < Times.Length && Times[end] / ChannelSampleCount == expression)
                    end++;

                ExpressionBlocks.Add(expression, start..end);
                start = end;
            }
        }

        internal required string Mesh { get; init; }
        internal required ushort[] MeshIndices { get; init; }
        internal required ushort[] MorphIndices { get; init; }
        internal required CharacterMorphMode MorphMode { get; init; }
        internal int[] Times { get; }
        internal MorphKey[] Samples { get; }
        internal NativeFace.MorphSource[] Sources { get; }
        internal System.Collections.Generic.Dictionary<int, Range> ExpressionBlocks { get; } = [];
    }

    internal sealed record Motion(List<MorphTrack> Tracks, KeyValuePair<int, Vector3>[] Brows);

    internal readonly record struct ChannelExpression(int Current, int Previous, float Maximum, float Minimum);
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
        internal SkinnedSurface(MeshInstance3D instance, ArrayMesh original, XxSurface source, MorphTrack[] tracks, Godot.Collections.Array? channels)
        {
            Instance = instance;
            Original = original;
            Source = source;
            FrameName = tracks[0].Mesh;
            BakedVertices geometry = VertexGeometry(source.Vertices);
            Positions = geometry.Positions;
            Normals = geometry.Normals;
            Arrays = channels ?? original.SurfaceGetArrays(0);
            using Variant positions = Positions;
            using Variant normals = Normals;
            Arrays[(int)Mesh.ArrayType.Vertex] = positions;
            Arrays[(int)Mesh.ArrayType.Normal] = normals;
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
}

internal sealed unsafe class NativeBlink
{
    private NativeFace.Blink _state;

    public NativeBlink()
    {
        NativeFace.Runtime->InitializeBlink(ref _state, 0);
    }

    public float Update(double delta) => NativeFace.Runtime->UpdateBlink(ref _state, delta);
}