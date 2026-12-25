using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Mmd;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Mmd;
using AAReborn.Poser;

namespace AAReborn.Rendering.Poser;

internal sealed class MotionBinding
{
    internal bool HasBody => Body != null || Binding != null || Segment != null;
    internal PoserMotion? Model;
    internal PoserMotion.Binding? Binding;
    internal MmdBodyMotion? Body;
    internal MmdFaceMotion? Face;
    internal MotionChannels Continuous;
    internal EncounterMotion.PositionSegment? Segment;
    internal string[] Coverage = [];

    internal static MmdFaceMotion NewFace(PoserCharacter actor, PoserItem item)
    {
        return new MmdFaceMotion(actor.SequenceRig.Face, actor.SequenceRig.FaceAnimation, item.Pose.Face, actor.SequenceRig);
    }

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

    internal static void ValidateFace(PoserCharacter actor, PoserItem item, PerformanceTrack track, PoserTrackAsset asset)
    {
        if (BindChannel(NewFace(actor, item), track, new MmdTrackLookup(asset.Motion!)) < 0)
            throw new InvalidDataException($"No supported {track.ToString().ToLowerInvariant()} tracks for this face.");
    }

    internal sealed class Builder(PoserMotionSources sources, Performer player)
    {
        private readonly record struct EncounterRole(int Take, bool Secondary);
        private readonly record struct MmdSources(PoserTrackAsset? Body, PoserTrackAsset? Lips, PoserTrackAsset? Expression, PoserTrackAsset? Gaze);
        private readonly record struct BoundBody(MmdBodyMotion? Body, MmdTrackLookup Lookup);

        private Dictionary<PoserMotion, PoserMotion.Binding>? _models;
        private Dictionary<EncounterRole, EncounterMotion.PositionSegment>? _segments;
        private Dictionary<VmdMotion, BoundBody>? _bodies;
        private Dictionary<MmdSources, MotionBinding>? _motions;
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

            if (clip?.Kind == SequenceSource.Encounter && player.DrivesBody)
                binding.Segment = BindSegment(actor, clip);

            BindMmd(actor, binding, clip);
        }

        private PoserMotion.Binding BindModel(PoserMotion model)
        {
            if (_models != null && _models.TryGetValue(model, out PoserMotion.Binding? existing))
                return existing;

            PoserMotion.Binding binding = model.Bind(player.Entry.Visual!);
            if (player.Tracks.Clips.Length > 1)
                (_models ??= []).Add(model, binding);

            if (player.Actor is null)
                binding.AddObjects(_targets ??= []);

            return binding;
        }

        private EncounterMotion.PositionSegment BindSegment(PoserCharacter actor, SequenceClip clip)
        {
            var role = new EncounterRole(clip.Take, clip.Secondary);
            if (_segments != null && _segments.TryGetValue(role, out EncounterMotion.PositionSegment? segment))
                return segment;

            segment = EncounterMotion.PositionSource.Decode(sources.Positions, clip.Take).Bind(clip.Take, clip.Secondary ? null : actor.Rig, clip.Secondary ? actor.Rig : null);
            if (player.Tracks.Clips.Length > 1)
                (_segments ??= []).Add(role, segment);

            return segment;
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

            bool faceBound = false;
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
    }
}