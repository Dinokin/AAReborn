using AAReborn.Rendering.Characters.Shared.Native;
using Godot;
using Godot.Collections;
using Array = Godot.Collections.Array;
using Range = System.Range;

namespace AAReborn.Rendering.Characters.Shared.Face;

internal sealed partial class CharacterFaceAnimation
{
    private sealed class KeyframeMesh
    {
        private readonly KeyframeTrack[] _ordinary;
        private readonly int _shapeCount;
        private readonly KeyframeTrack[] _timed;
        private KeyframeTrack[] _active = [];

        private KeyframeMesh(ArrayMesh mesh, KeyframeTrack[] ordinary, KeyframeTrack[] timed, int shapeCount)
        {
            Mesh = mesh;
            _ordinary = ordinary;
            _timed = timed;
            _shapeCount = shapeCount;
        }

        internal ArrayMesh Mesh { get; }

        internal static KeyframeMesh? Create(SkinnedSurface surface, CharacterFaceAnimation animation)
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
                IEnumerable<Range> blocks = track.MorphMode == CharacterMorphMode.TimedMouth ? [Range.All] : track.ExpressionBlocks.Values;

                foreach (Range range in blocks)
                {
                    ReadOnlySpan<MorphKey> block = track.Samples.AsSpan(range);

                    if (block.IsEmpty || (track.MorphMode == CharacterMorphMode.Brows && track.Times[range.Start] / ChannelSampleCount / BrowExpressionsPerStyle != animation._browStyle))
                        continue;

                    MorphKey first = block[0];

                    foreach (MorphKey entry in block)
                    {
                        // Normalizing between different authored normals makes the path curved. Keep the sampled mesh for those tracks.
                        if (surface.Source.MorphNormals && entry != first && !entry.Normals.SequenceEqual(first.Normals))
                            return null;

                        if (slots.TryAdd(entry, sources.Count))
                        {
                            if (sources.Count == shapeBudget)
                                return null;

                            sources.Add(new ShapeSource(track, entry));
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

            var keyMesh = new ArrayMesh
            {
                BlendShapeMode = Godot.Mesh.BlendShapeMode.Normalized
            };

            var shapes = new Array<Array>();

            var series = new ShapeSeries(surface, surface.Ordinary, shapes, PhotoSide.Playback);
            var keys = new NativeFace.MorphSource[sources.Count];

            for (var first = 0; first < sources.Count;)
            {
                MorphTrack track = sources[first].Track;
                int end = first;

                do
                {
                    keys[end] = sources[end].Key.Source;
                    keyMesh.AddBlendShape($"NativeKey{end}");
                    end++;
                } while (end < sources.Count && ReferenceEquals(sources[end].Track, track));

                animation.CompileSeries(series, [track], end - first, keys.AsSpan(first, end - first));
                first = end;
            }

            keyMesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, surface.Arrays, shapes);
            shapes.Clear();
            keyMesh.SurfaceSetMaterial(0, surface.Original.SurfaceGetMaterial(0));

            return new KeyframeMesh(keyMesh, System.Array.ConvertAll(surface.Ordinary.Groups, FindTrack), System.Array.ConvertAll(surface.Timed.Groups, FindTrack), sources.Count);

            KeyframeTrack FindTrack(ChannelTracks group) => tracks[group.Tracks[0]];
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

        internal void Bind(CharacterFaceAnimation animation, ulong instance)
        {
            if (animation._scratch.Length < _shapeCount)
                animation._scratch = new float[_shapeCount];

            animation._bindings.Add(new NativeFace.WeightBinding(instance, 0, animation._tracks.Count, _shapeCount, _active.Length));

            foreach (KeyframeTrack track in _active)
                animation._tracks.Add(track.Binding);
        }

        private readonly record struct ShapeSource(MorphTrack Track, MorphKey Key);

        private sealed class KeyframeTrack(MorphTrack track, System.Collections.Generic.Dictionary<MorphKey, int> slots)
        {
            private readonly CharacterMorphChannel _channel = Channel(track.MorphMode);
            internal NativeFace.WeightTrack Binding;
            private ChannelExpression? _selection;

            internal unsafe bool Select(CharacterFaceAnimation animation)
            {
                if (_channel == CharacterMorphChannel.Brows && (animation._expression.Brow is < 0 or >= BrowExpressionsPerStyle || animation._expression.PreviousBrow >= BrowExpressionsPerStyle))
                    return false;

                ChannelExpression selection = animation.ChannelPose(_channel);

                if (selection == _selection)
                    return true;

                _selection = null;

                NativeFace.ExpressionRequest request = animation.TransitionRequest(track);
                NativeFace.Key* keys = stackalloc NativeFace.Key[ChannelBlendShapeCount];

                fixed (int* times = track.Times)
                {
                    fixed (float* openness = _channel == CharacterMorphChannel.Mouth ? animation._mouthSamples : animation._eyeSamples)
                    {
                        var sampling = new NativeFace.ChannelSampling
                        {
                            Times = times,
                            Openness = openness,
                            Request = request,
                            Count = track.Times.Length,
                            Length = ChannelBlendShapeCount
                        };

                        NativeFace.Runtime->SampleChannel(sampling, keys, null, null);
                    }
                }

                for (var sample = 0; sample < ChannelBlendShapeCount; sample++)
                {
                    NativeFace.Key key = keys[sample];

                    if (key.First < 0)
                    {
                        Binding.Samples[sample] = key;

                        continue;
                    }

                    if (!slots.TryGetValue(track.Samples[key.First], out int first) || !slots.TryGetValue(track.Samples[key.Last], out int last))
                        return false;

                    Binding.Samples[sample] = new NativeFace.Key(first, last, key.Fraction);
                }

                Binding.ChannelOffset = ChannelOffset(_channel);
                _selection = selection;

                return true;
            }
        }
    }
}