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
    private const float FirstTimedMouthFrame = 200;
    private const float SecondTimedMouthFrame = 250;
    private const int ChannelSampleCount = 10;
    private const int ChannelBlendShapeCount = 20;
    private const int MaximumOpenness = 9;
    private const int BrowExpressionsPerStyle = 7;
    private const int TransitionEndpointCount = 2;
    private const int MeshExpressionCacheLimit = 32;
    private const int PlainOffset = 3 * ChannelBlendShapeCount;
    private const int WeightCount = PlainOffset + ChannelBlendShapeCount;
    private readonly int _browStyle;
    private readonly KeyValuePair<int, Vector3>[] _brows;
    private readonly List<AnimatedMesh> _meshes = [];
    private readonly List<SkinnedSurface> _skinnedSurfaces = [];

    private readonly System.Collections.Generic.Dictionary<string, XxSurface[]> _sourceSurfacesByMesh;
    private readonly System.Collections.Generic.Dictionary<string, MorphTrack[]> _tracksByMesh;
    private CharacterFaceExpression _expression;
    private float[] _eyeSamples = [];
    private float[] _mouthSamples = [];
    private NativeFace.ExpressionSelection _selection;
    private NativeFace.WeightState _weights;

    internal CharacterFaceAnimation(IEnumerable<XxFrame> frames, Motion motion, int browStyle, CharacterFaceExpression expression)
    {
        _sourceSurfacesByMesh = frames.GroupBy(frame => frame.Name, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First().Surfaces.Select(surface => surface with
        {
            Vertices = (XxVertex[])surface.Vertices.Clone()
        }).ToArray(), StringComparer.Ordinal);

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
            _mouthSamples = expression.TimedMouthStart is { } start ? SampleTimes(0, 0, start) : SampleTimes(expression.MouthOpenness, expression.MouthMinimum);

        _expression = expression;
        _selection = NativeFace.SelectChannels(expression, _browStyle);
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

    private static unsafe float[] SampleTimes(float maximum, float minimum, float? start = null)
    {
        var times = new float[ChannelSampleCount];
        var cycle = new Vector2(start.GetValueOrDefault(), TimedMouthCycleFrames);

        fixed (float* output = times)
        {
            NativeFace.Runtime->SampleTimes(output, maximum, minimum, start.HasValue ? &cycle : null);
        }

        return times;
    }

    internal static unsafe float Coordinate(float openness, float maximumOpenness = MaximumOpenness, float minimumOpenness = 0) => NativeFace.Runtime->Coordinate(openness, maximumOpenness, minimumOpenness);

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

    private MorphInterval? TransitionKeys(MorphTrack track, float coordinate, bool usePreviousExpression)
    {
        CharacterMorphChannel channel = Channel(track.MorphMode);
        NativeFace.ExpressionMode mode = track.MorphMode == CharacterMorphMode.TimedMouth ? NativeFace.ExpressionMode.Timed : usePreviousExpression ? NativeFace.ExpressionMode.Previous : NativeFace.ExpressionMode.Current;

        return Interval(track, new NativeFace.ExpressionRequest(ChannelPose(channel), coordinate, mode, channel)
        {
            Style = _browStyle
        });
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

                    WriteInterval(track, interval, new MorphTarget(positions, normals, layout.VertexOwners, surface.Source.MorphNormals), new SurfaceSide(surface.Positions, side));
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

    private static unsafe void WriteInterval(MorphTrack track, MorphInterval interval, MorphTarget target, SurfaceSide surface = default)
    {
        fixed (ushort* vertices = track.MeshIndices, indices = track.MorphIndices)
        {
            fixed (CharacterMorphChannel* owners = target.VertexOwners)
            {
                fixed (Vector3* positions = target.Positions, normals = target.Normals, fitted = surface.Positions)
                {
                    fixed (Vector3* start = interval.First.Positions, end = interval.Last.Positions, startNormals = interval.First.Normals, endNormals = interval.Last.Normals)
                    {
                        var batch = new NativeFace.Mapping
                        {
                            Vertices = vertices,
                            Indices = indices,
                            Owners = owners,
                            Fitted = fitted,
                            Count = track.MeshIndices.Length,
                            Channel = Channel(track.MorphMode),
                            Limit = Math.Min(interval.First.Positions.Length, interval.Last.Positions.Length),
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
                            Count = target.Positions.Length,
                            First = start,
                            Last = end,
                            FirstNormals = startNormals,
                            LastNormals = endNormals,
                            Amount = interval.Blend
                        };

                        NativeFace.Runtime->Interpolate(mesh, batch);
                    }
                }
            }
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

            CharacterMorphChannel channel = Channel(track.MorphMode);
            NativeFace.ExpressionMode mode = track.MorphMode == CharacterMorphMode.TimedMouth ? NativeFace.ExpressionMode.Timed : NativeFace.ExpressionMode.Static;

            var request = new NativeFace.ExpressionRequest(ChannelPose(channel), channel == CharacterMorphChannel.Mouth ? mouthOpenness : eyeOpenness, mode, channel)
            {
                Style = _browStyle
            };

            if (Interval(track, request) is not { } selected)
                continue;

            var first = new NativeFace.MorphVectors(selected.First.Positions, selected.First.Normals);
            var last = new NativeFace.MorphVectors(selected.Last.Positions, selected.Last.Normals);
            NativeFace.WriteVertices(vertices, new NativeFace.VertexMap(track.MeshIndices, track.MorphIndices, surface.MorphNormals, selected.Blend), first, last);
        }

        return vertices;
    }

    private float MouthCoordinate(float mouth) => _expression.TimedMouthStart.HasValue ? mouth : Coordinate(mouth, _expression.MouthOpenness, _expression.MouthMinimum);

    private static unsafe MorphInterval? Interval(MorphTrack track, in NativeFace.ExpressionRequest request)
    {
        NativeFace.Key selection;

        fixed (int* times = track.Times)
        {
            NativeFace.Runtime->ResolveExpression(times, track.Times.Length, request, &selection);
        }

        return selection.First < 0 ? null : new MorphInterval(track.Samples[selection.First], track.Samples[selection.Last], selection.Fraction);
    }

    private unsafe bool SampleWeights(in NativeFace.Morph openness, NativeFace.SamplingMode mode, Span<float> pose)
    {
        fixed (float* eyes = _eyeSamples, mouth = _mouthSamples, weights = pose)
        {
            var request = new NativeFace.WeightRequest(openness, mode, (nint)eyes, (nint)mouth);

            return NativeFace.Runtime->MorphWeights(ref _weights, request, weights) != 0;
        }
    }

    public unsafe void Apply(float eyeOpenness, float mouthOpenness, float eyeBlend = 1, float mouthBlend = 1, float browBlend = 1)
    {
        if (PhotoRightEye is { } right)
        {
            ApplyPhoto(eyeOpenness, right, mouthOpenness);

            return;
        }

        Span<float> pose = stackalloc float[WeightCount];
        var request = new NativeFace.Morph(eyeOpenness, mouthOpenness, eyeBlend, mouthBlend, browBlend);

        if (!SampleWeights(request, NativeFace.SamplingMode.Playback, pose))
            return;

        foreach ((MeshInstance3D mesh, CharacterMorphChannel[] channels, KeyframeMesh? keyframes) in _meshes)
        {
            if (keyframes is not null)
            {
                keyframes.Apply(mesh, pose);

                continue;
            }

            if (channels.Length == 0)
            {
                NativeFace.SetWeights(mesh, 0, pose[PlainOffset..]);

                continue;
            }

            for (var slot = 0; slot < channels.Length; slot++)
            {
                int offset = ChannelOffset(channels[slot]);
                NativeFace.SetWeights(mesh, slot * ChannelBlendShapeCount, pose.Slice(offset, ChannelBlendShapeCount));
            }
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

    private static BakedVertices Bake(XxVertex[] vertices, System.Collections.Generic.Dictionary<int, Transform3D> bones, Transform3D frame)
    {
        var positions = new Vector3[vertices.Length];
        var normals = new Vector3[vertices.Length];

        var arrays = new CharacterModel.SurfaceArrays(positions, normals, [], [], [], [], []);
        CharacterModel.PrepareVertices(vertices, new CharacterModel.SurfacePose(bones, frame), default, new CharacterModel.SurfaceOutput(arrays, default));

        return new BakedVertices(positions, normals);
    }

    private readonly record struct SurfaceSide(Vector3[] Positions, PhotoSide Side);

    private enum TimedMouthExpression
    {
        FirstCycle = 20,
        SecondCycle = 21
    }

    private readonly record struct MorphInterval(MorphKey First, MorphKey Last, float Blend);
    private sealed record BakedVertices(Vector3[] Positions, Vector3[] Normals);
    private readonly record struct AnimatedMesh(MeshInstance3D Mesh, CharacterMorphChannel[] Channels, KeyframeMesh? Keyframes = null);

    internal sealed record MorphKey(Vector3[] Positions, Vector3[] Normals);

    internal sealed record MorphTrack
    {
        internal MorphTrack(SortedDictionary<int, MorphKey> keys)
        {
            Times = new int[keys.Count];
            Samples = new MorphKey[keys.Count];
            var slot = 0;

            foreach ((int time, MorphKey key) in keys)
            {
                Times[slot] = time;
                Samples[slot] = key;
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