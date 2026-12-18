using Godot;
using Godot.Collections;
using Array = Godot.Collections.Array;

namespace AAReborn.Characters.Rendering.Shared;

internal sealed partial class CharacterFaceAnimation
{
    private sealed class KeyframeMesh
    {
        private readonly float[] _applied;
        private readonly KeyframeTrack[] _ordinary;
        private readonly KeyframeTrack[] _timed;
        private readonly float[] _weights;
        private KeyframeTrack[] _active = [];

        private KeyframeMesh(ArrayMesh mesh, KeyframeTrack[] ordinary, KeyframeTrack[] timed, int shapeCount)
        {
            Mesh = mesh;
            _ordinary = ordinary;
            _timed = timed;
            _weights = new float[shapeCount];
            _applied = new float[shapeCount];
        }

        internal ArrayMesh Mesh { get; }

        internal static KeyframeMesh? Create(SkinnedSurface surface, int browStyle)
        {
            if (!surface.Ordinary.Channels.SequenceEqual(surface.Timed.Channels) || !surface.Ordinary.VertexOwners.SequenceEqual(surface.Timed.VertexOwners))
                return null;

            // Limit upfront vertex storage to the size of two sampled transitions, including for replacement assets.
            const int maximumTransitionMeshes = 2;
            int shapeBudget = surface.Ordinary.Groups.Length * ChannelBlendShapeCount * maximumTransitionMeshes;
            var tracks = new System.Collections.Generic.Dictionary<MorphTrack, KeyframeTrack>();
            var sources = new List<ShapeSource>();

            foreach (ChannelTracks group in surface.Ordinary.Groups.Concat(surface.Timed.Groups))
            {
                if (group.Tracks.Length != 1)
                    return null;

                MorphTrack track = group.Tracks[0];

                if (tracks.ContainsKey(track))
                    continue;

                var slots = new System.Collections.Generic.Dictionary<MorphKey, int>();
                IEnumerable<KeyValuePair<int, MorphKey>[]> blocks = track.MorphMode == CharacterMorphMode.TimedMouth ? [track.Samples] : track.ExpressionBlocks.Values;

                foreach (KeyValuePair<int, MorphKey>[] block in blocks)
                {
                    if (block.Length == 0 || (track.MorphMode == CharacterMorphMode.Brows && block[0].Key / ChannelSampleCount / BrowExpressionsPerStyle != browStyle))
                        continue;

                    MorphKey first = block[0].Value;

                    foreach (KeyValuePair<int, MorphKey> entry in block)
                    {
                        // Normalizing between different authored normals makes the path curved. Keep the sampled mesh for those tracks.
                        if (surface.Source.MorphNormals && entry.Value != first && !entry.Value.Normals.AsSpan().SequenceEqual(first.Normals))
                            return null;

                        if (slots.TryAdd(entry.Value, sources.Count))
                        {
                            if (sources.Count == shapeBudget)
                                return null;

                            sources.Add(new ShapeSource(track, entry.Value));
                        }
                    }
                }

                if (slots.Count == 0)
                    return null;

                int vertexCount = slots.Keys.First().Positions.Length;

                if (slots.Keys.Any(key => key.Positions.Length != vertexCount))
                    return null;

                tracks.Add(track, new KeyframeTrack(track, slots));
            }

            if (sources.Count == 0)
                return null;

            var keyMesh = new ArrayMesh { BlendShapeMode = Godot.Mesh.BlendShapeMode.Normalized };
            var shapes = new Array<Array>();

            var positions = new Vector3[surface.Positions.Length];
            Vector3[] normals = surface.Source.MorphNormals ? new Vector3[surface.Normals.Length] : surface.Normals;

            foreach (ShapeSource source in sources)
            {
                keyMesh.AddBlendShape($"NativeKey{shapes.Count}");
                using Array shape = BuildShape(surface, source, positions, normals);
                shapes.Add(shape);
            }

            keyMesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, surface.Arrays, shapes);
            shapes.Clear();
            keyMesh.SurfaceSetMaterial(0, surface.Original.SurfaceGetMaterial(0));

            return new KeyframeMesh(keyMesh, System.Array.ConvertAll(surface.Ordinary.Groups, FindTrack), System.Array.ConvertAll(surface.Timed.Groups, FindTrack), sources.Count);

            KeyframeTrack FindTrack(ChannelTracks group) => tracks[group.Tracks[0]];
        }

        private static Array BuildShape(SkinnedSurface surface, ShapeSource source, Vector3[] positions, Vector3[] normals)
        {
            (MorphTrack track, MorphKey key) = source;
            surface.Positions.CopyTo(positions, 0);

            if (surface.Source.MorphNormals)
                surface.Normals.CopyTo(normals, 0);

            CharacterMorphChannel channel = Channel(track.MorphMode);

            for (var i = 0; i < track.MeshIndices.Length; i++)
            {
                int vertex = track.MeshIndices[i];
                int morph = track.MorphIndices[i];

                if (vertex >= positions.Length || surface.Ordinary.VertexOwners[vertex] != channel || morph >= key.Positions.Length)
                    continue;

                positions[vertex] = key.Positions[morph];

                if (surface.Source.MorphNormals)
                    normals[vertex] = key.Normals[morph].Normalized();
            }

            var shape = new Array();
            shape.Resize((int)Godot.Mesh.ArrayType.Max);
            shape[(int)Godot.Mesh.ArrayType.Vertex] = positions;
            shape[(int)Godot.Mesh.ArrayType.Normal] = normals;

            return shape;
        }

        internal bool Select(CharacterFaceAnimation animation)
        {
            _active = animation._expression.TimedMouthStart.HasValue ? _timed : _ordinary;

            foreach (KeyframeTrack track in _active)
            {
                if (!track.Select(animation))
                    return false;
            }

            return true;
        }

        internal void ResetWeights()
        {
            System.Array.Fill(_applied, float.NaN);
        }

        internal void Apply(MeshInstance3D instance, FaceBlend pose)
        {
            System.Array.Clear(_weights);

            foreach (KeyframeTrack track in _active)
                track.Accumulate(_weights, pose);

            for (var slot = 0; slot < _weights.Length; slot++)
            {
                if (_applied[slot] != _weights[slot])
                {
                    instance.SetBlendShapeValue(slot, _weights[slot]);
                    _applied[slot] = _weights[slot];
                }
            }
        }

        private readonly record struct ShapeSource(MorphTrack Track, MorphKey Key);
        private readonly record struct KeyframeBlend(int First, int Last, float Fraction);

        private sealed class KeyframeTrack(MorphTrack track, System.Collections.Generic.Dictionary<MorphKey, int> slots)
        {
            private readonly CharacterMorphChannel _channel = Channel(track.MorphMode);
            private readonly KeyframeBlend?[] _samples = new KeyframeBlend?[ChannelBlendShapeCount];
            private ChannelExpression? _selection;

            internal bool Select(CharacterFaceAnimation animation)
            {
                if (_channel == CharacterMorphChannel.Brows && (animation._expression.Brow is < 0 or >= BrowExpressionsPerStyle || animation._expression.PreviousBrow >= BrowExpressionsPerStyle))
                    return false;

                ChannelExpression selection = animation.ChannelPose(_channel);

                if (selection == _selection)
                    return true;

                _selection = null;

                for (var knot = 0; knot < ChannelSampleCount; knot++)
                {
                    float coordinate = _channel == CharacterMorphChannel.Mouth ? animation.MouthCoordinate(animation._mouthSamples[knot]) : Coordinate(animation._eyeSamples[knot], animation._expression.EyeOpenness);

                    for (var endpoint = 0; endpoint < TransitionEndpointCount; endpoint++)
                    {
                        int sample = endpoint * ChannelSampleCount + knot;

                        if (animation.TransitionKeys(track, coordinate, endpoint == 0) is not { } interval)
                        {
                            _samples[sample] = null;

                            continue;
                        }

                        if (!slots.TryGetValue(interval.First, out int first) || !slots.TryGetValue(interval.Last, out int last))
                            return false;

                        _samples[sample] = new KeyframeBlend(first, last, interval.Blend);
                    }
                }

                _selection = selection;

                return true;
            }

            internal void Accumulate(float[] weights, FaceBlend pose)
            {
                (SampleBlend sample, float blend) = pose.For(_channel);
                AddWeights(weights, sample.Lower, (1 - sample.Fraction) * (1 - blend));
                AddWeights(weights, sample.Lower + 1, sample.Fraction * (1 - blend));
                AddWeights(weights, ChannelSampleCount + sample.Lower, (1 - sample.Fraction) * blend);
                AddWeights(weights, ChannelSampleCount + sample.Lower + 1, sample.Fraction * blend);
            }

            private void AddWeights(float[] weights, int sample, float weight)
            {
                if (_samples[sample] is not { } key)
                    return;

                weights[key.First] += (1 - key.Fraction) * weight;
                weights[key.Last] += key.Fraction * weight;
            }
        }
    }
}