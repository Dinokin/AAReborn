using AAReborn.Formats.Mmd;
using AAReborn.Poser;
using AAReborn.Rendering.Characters.HighDetail.Encounter;
using AAReborn.Rendering.Characters.Mmd;
using AAReborn.Rendering.Poser.Actors;
using AAReborn.Rendering.Poser.Playback;

namespace AAReborn.Rendering.Poser.Motion;

internal sealed class MotionBinding
{
    internal PoserGltfMotion.Binding? Binding;
    internal MmdBodyMotion? Body;
    internal EncounterMotion.PositionClock? Clock;
    internal MotionChannels Continuous;
    internal string[] Coverage = [];
    internal PoserEncounterFace? EncounterFace;
    internal MmdFaceMotion? Face;
    internal PoserGltfMotion? Model;
    internal EncounterMotion.PositionCycle? Position;
    internal bool HasBody => Body != null || Binding != null || Position != null;

    internal static MmdFaceMotion NewFace(PoserCharacter actor, PoserItem item) => new(actor.SequenceRig.Face, actor.SequenceRig.FaceAnimation, item.Pose.Face, actor.SequenceRig);

    internal static MotionChannels Channel(PerformanceTrack track)
    {
        return track switch
        {
            PerformanceTrack.Body => MotionChannels.Body,
            PerformanceTrack.Lips => MotionChannels.Lips,
            PerformanceTrack.Expression => MotionChannels.Expression,
            PerformanceTrack.Gaze => MotionChannels.Gaze,
            _ => throw new ArgumentOutOfRangeException(nameof(track))
        };
    }

    internal static int BindChannel(MmdFaceMotion face, PerformanceTrack layer, MmdTrackLookup lookup)
    {
        return layer switch
        {
            PerformanceTrack.Lips => face.BindLip(lookup) ? face.LipLastFrame : -1,
            PerformanceTrack.Expression => face.BindExpression(lookup) ? face.ExpressionLastFrame : -1,
            PerformanceTrack.Gaze => face.BindGaze(lookup) ? face.GazeLastFrame : -1,
            _ => throw new ArgumentOutOfRangeException(nameof(layer))
        };
    }

    internal static double FaceDuration(PoserMotionSources sources, PoserCharacter actor, PoserItem item, PoserPerformerTracks tracks)
    {
        MmdFaceMotion? face = null;
        MmdTrackLookup? lookup = null;
        VmdMotion? previous = null;
        double duration = 0;

        foreach (PerformanceTrack layer in PoserPerformerTracks.Layers)
        {
            if ((tracks.Channels & Channel(layer)) == 0 || sources.Motion(tracks.Source(layer))?.Motion is not { } motion)
                continue;

            if (tracks.Timing(layer) is { } timing)
            {
                duration = Math.Max(duration, timing.End);

                continue;
            }

            if (motion != previous)
            {
                previous = motion;
                lookup = new MmdTrackLookup(motion);
            }

            face ??= NewFace(actor, item);
            int last = BindChannel(face, layer, lookup!);
            duration = Math.Max(duration, last / (double)VmdMotion.FramesPerSecond);
        }

        return duration;
    }

    internal static void ValidateFace(PoserCharacter actor, PoserItem item, PerformanceTrack track, PoserTrackAsset asset)
    {
        if (BindChannel(NewFace(actor, item), track, new MmdTrackLookup(asset.Motion!)) < 0)
            throw new InvalidDataException($"No supported {track.ToString().ToLowerInvariant()} tracks for this face.");
    }

    internal sealed class Builder(PoserMotionSources sources, Performer player)
    {
        private Dictionary<VmdMotion, BoundBody>? _bodies;

        private Dictionary<PoserGltfMotion, PoserGltfMotion.Binding>? _models;
        private Dictionary<MmdSources, MotionBinding>? _motions;
        private Dictionary<EncounterRole, EncounterMotion.PositionCycle>? _positions;
        private HashSet<NativeSequence.ObjectJoint>? _targets;

        internal NativeSequence.ObjectJoint[] Objects => _targets == null ? [] : [.. _targets];

        internal void Bind(MotionBinding binding, SequenceClip? clip)
        {
            if (clip?.Kind == SequenceSource.Gltf && sources.Model(clip) is { } model)
            {
                binding.Model = model;

                if (player.DrivesBody && model.Body)
                    binding.Binding = BindModel(model);
            }

            if (player.Actor is not { } actor)
                return;

            if (clip?.Kind != SequenceSource.Encounter || !player.DrivesBody)
            {
                BindMmd(actor, binding, clip);

                return;
            }

            var source = EncounterMotion.PositionSource.Decode(sources.Positions, clip.Take);
            binding.Position = BindPosition(actor, clip, source);
            binding.Clock = new EncounterMotion.PositionClock(clip.Link);
            BindMmd(actor, binding, clip);

            // VMD morphs own the entire face mesh. Gaze-only tracks can coexist with the encounter shapes.
            if (clip.EncounterFace && (player.Tracks.Channels & MotionChannels.Expression) != 0 && binding.Face?.UsesPalette != true)
                binding.EncounterFace = new PoserEncounterFace(sources, player, clip, source);
        }

        private PoserGltfMotion.Binding BindModel(PoserGltfMotion model)
        {
            if (_models != null && _models.TryGetValue(model, out PoserGltfMotion.Binding? existing))
                return existing;

            PoserGltfMotion.Binding binding = model.Bind(player.Entry);

            if (player.Tracks.Clips.Length > 1)
                (_models ??= []).Add(model, binding);

            if (player.Actor is null)
                binding.AddObjects(_targets ??= []);

            return binding;
        }

        private EncounterMotion.PositionCycle BindPosition(PoserCharacter actor, SequenceClip clip, EncounterMotion.PositionSource source)
        {
            var role = new EncounterRole(source.Style.Category, source.Style.Stem, source.HeightVariant, clip.Secondary);

            if (_positions != null && _positions.TryGetValue(role, out EncounterMotion.PositionCycle? position))
                return position;

            position = new EncounterMotion.PositionCycle(actor.Rig, source, clip.Secondary);

            if (player.Tracks.Clips.Length > 1)
                (_positions ??= []).Add(role, position);

            return position;
        }

        private void BindMmd(PoserCharacter actor, MotionBinding binding, SequenceClip? clip)
        {
            if (!player.Tracks.HasFaceFiles && clip?.HasVmd != true)
                return;

            PoserTrackAsset? embedded = clip?.Kind == SequenceSource.Vmd ? sources.Motion(clip.Source) : null;
            var channels = new MmdSources(player.DrivesBody ? embedded : null, Resolve(PerformanceTrack.Lips), Resolve(PerformanceTrack.Expression), Resolve(PerformanceTrack.Gaze));

            if (channels == default)
                return;

            // Transitions use entry identity because two trims of the same motion can have different endpoints.
            if (_motions != null && _motions.TryGetValue(channels, out MotionBinding? bound))
            {
                binding.Body = bound.Body;
                binding.Face = bound.Face;
                binding.Coverage = bound.Coverage;

                return;
            }

            var coverage = new MmdCoverage();

            if (channels.Body?.Motion is { } motion)
            {
                if (_bodies == null || !_bodies.TryGetValue(motion, out BoundBody body))
                {
                    var lookup = new MmdTrackLookup(motion);
                    var sampled = new MmdBodyMotion(actor.Rig, lookup);
                    body = new BoundBody(sampled.BoundTrackCount > 0 ? sampled : null, lookup);

                    if (player.Tracks.Clips.Length > 1)
                        (_bodies ??= []).Add(motion, body);
                }

                binding.Body = body.Body;
                coverage.UseBody(channels.Body, body.Lookup);
            }

            var faceBound = false;
            BindFace(PerformanceTrack.Lips, channels.Lips);
            BindFace(PerformanceTrack.Expression, channels.Expression);
            BindFace(PerformanceTrack.Gaze, channels.Gaze);

            if (!faceBound)
                binding.Face = null;

            binding.Coverage = coverage.Report();

            if (player.Tracks.Clips.Length > 1 || (player.Tracks.HasFaceFiles && !player.Tracks.Clips.IsEmpty))
                (_motions ??= []).Add(channels, binding);

            PoserTrackAsset? Resolve(PerformanceTrack track)
            {
                MotionChannels channel = Channel(track);

                if ((player.Tracks.Channels & channel) == 0)
                    return null;

                if (clip?.Override(track) is { Length: > 0 } path)
                    return sources.Motion(path);

                if (sources.Motion(player.Tracks.Source(track)) is not { } continuous)
                    return embedded;

                binding.Continuous |= channel;

                return continuous;
            }

            void BindFace(PerformanceTrack track, PoserTrackAsset? asset)
            {
                if (asset == null)
                    return;

                binding.Face ??= NewFace(actor, player.Entry.Item);
                faceBound |= BindChannel(binding.Face, track, coverage.UseFace(asset, Channel(track))) >= 0;
            }
        }

        private readonly record struct EncounterRole(int Category, string Stem, int HeightVariant, bool Secondary);
        private readonly record struct MmdSources(PoserTrackAsset? Body, PoserTrackAsset? Lips, PoserTrackAsset? Expression, PoserTrackAsset? Gaze);
        private readonly record struct BoundBody(MmdBodyMotion? Body, MmdTrackLookup Lookup);
    }
}