using System.Collections.Immutable;
using AAReborn.Poser;

namespace AAReborn.Formats.Reborn.Poser;

internal static partial class PoserSceneFormat
{
    private static void WriteSequence(BinaryWriter writer, PoserSequence sequence)
    {
        writer.Write(sequence.Duration);
        writer.Write(sequence.Speed);
        writer.Write(sequence.Loop);
    }

    private static PoserSequence ReadSequence(BinaryReader reader)
    {
        double duration = reader.ReadDouble();
        double speed = reader.ReadDouble();

        if (duration is not (>= 0 and <= 86400) || speed is not (>= .1 and <= 4))
            throw new InvalidDataException("Invalid playback settings.");

        return new PoserSequence
        {
            Duration = duration,
            Speed = speed,
            Loop = reader.ReadBoolean()
        };
    }

    private static PoserPerformerTracks ImportBody(PoserPerformerTracks tracks, string body, AssignmentTiming? timing)
    {
        // Untimed body assignments have no duration on disk. Resolve them against the character on load.
        var clip = new SequenceClip(SequenceSource.Vmd, body, timing?.Out ?? 0);

        if (timing is not null)
            clip = clip with
            {
                In = timing.In,
                Out = Math.Min(timing.Out, timing.In + timing.Length * timing.Speed),
                Speed = timing.Speed
            };

        return tracks with
        {
            Clips = [clip],
            Delay = timing?.Start ?? 0,
            EndBehavior = timing?.Repeat == true ? PlaylistEnd.LoopLast : PlaylistEnd.Hold
        };
    }

    private static void ImportTimelineMotions(BinaryReader reader, Directories directories, ImmutableDictionary<Guid, PoserPerformerTracks>.Builder performers)
    {
        int roleCount = CheckCount(reader.ReadInt32(), MaximumItems);
        var targets = new Dictionary<Guid, Guid>(roleCount);

        for (var index = 0; index < roleCount; index++)
        {
            Guid role = ReadId();
            Guid target = ReadId();
            var kind = (PoserItemKind)reader.ReadByte();
            reader.ReadString();

            if (role == Guid.Empty || !Enum.IsDefined(kind) || !targets.TryAdd(role, target))
                throw new InvalidDataException("Invalid timeline role.");

            if (reader.ReadBoolean())
                ReadPerformer(reader, directories, PerformanceFlags.HasFocusReferences | PerformanceFlags.Sequence);
        }

        int count = CheckCount(reader.ReadInt32(), MaximumItems);
        var assignments = new Dictionary<Guid, List<ScheduledMotion>>();

        for (var index = 0; index < count; index++)
        {
            Guid role = ReadId();
            var kind = (SequenceSource)reader.ReadByte();
            Guid partner = ReadId();
            string source = ReadSource(reader, directories);
            int take = reader.ReadInt32();
            var timing = new AssignmentTiming(reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble(), reader.ReadBoolean());
            ValidateTiming(timing);
            var channels = (MotionChannels)reader.ReadByte();
            bool paired = kind == SequenceSource.Encounter;

            if (!Enum.IsDefined(kind) || paired != (source.Length == 0) || take < 0 || (channels & ~MotionChannels.All) != 0 || !targets.TryGetValue(role, out Guid actor))
                throw new InvalidDataException("Invalid timeline motion.");

            var clip = new SequenceClip(kind, source, timing.Out)
            {
                Take = take,
                Link = paired ? Guid.NewGuid() : Guid.Empty,
                In = timing.In,
                Out = Math.Min(timing.Out, timing.In + timing.Length * timing.Speed),
                Speed = timing.Speed,
                Blend = 0
            };

            Add(actor, new ScheduledMotion(clip, timing.Start, timing.Repeat, channels));

            if (paired)
            {
                if (partner == role || !targets.TryGetValue(partner, out Guid other))
                    throw new InvalidDataException("Invalid motion partner.");

                Add(other, new ScheduledMotion(clip with
                {
                    Secondary = true
                }, timing.Start, timing.Repeat, channels));
            }
        }

        // Keyframes are the final section of a legacy scene. They have no equivalent in the player.
        int keys = CheckCount(reader.ReadInt32(), MaximumItems);

        if (keys > 0)
        {
            const int minimumKeyBytes = GuidBytes + sizeof(byte) + sizeof(byte) + sizeof(double) + sizeof(float) + sizeof(byte) + 2 * sizeof(bool);

            if (reader.BaseStream.Length - reader.BaseStream.Position < keys * minimumKeyBytes)
                throw new EndOfStreamException();

            reader.BaseStream.Position = reader.BaseStream.Length;
        }

        foreach ((Guid actor, List<ScheduledMotion> motions) in assignments)
        {
            PoserPerformerTracks tracks = performers.GetValueOrDefault(actor) ?? new PoserPerformerTracks();
            motions.Sort(static (left, right) => left.Start.CompareTo(right.Start));
            ImmutableArray<SequenceClip>.Builder clips = ImmutableArray.CreateBuilder<SequenceClip>(tracks.Clips.Length + motions.Count);
            clips.AddRange(tracks.Clips);
            double end = tracks.Clips.IsEmpty ? 0 : tracks.Delay + tracks.Clips[0].Length;
            MotionChannels enabled = tracks.HasTracks ? tracks.Channels : 0;
            bool vmd = tracks.HasTracks;
            var avatar = false;
            var repeat = false;

            foreach (ScheduledMotion motion in motions)
            {
                if ((vmd && motion.Clip.IsAvatar) || (avatar && motion.Clip.HasVmd))
                    continue;

                vmd |= motion.Clip.HasVmd;
                avatar |= motion.Clip.IsAvatar;
                repeat = motion.Repeat;
                double delay = Math.Max(0, motion.Start - end);

                clips.Add(motion.Clip with
                {
                    Delay = delay
                });

                enabled |= motion.Channels;
                end += delay + motion.Clip.Length;
            }

            if (clips.Count == tracks.Clips.Length)
                continue;

            performers[actor] = tracks with
            {
                Clips = clips.DrainToImmutable(),
                Channels = enabled,
                EndBehavior = repeat ? PlaylistEnd.LoopLast : PlaylistEnd.Hold
            };
        }

        Guid ReadId()
        {
            Span<byte> bytes = stackalloc byte[GuidBytes];
            reader.BaseStream.ReadExactly(bytes);

            return new Guid(bytes);
        }

        void Add(Guid actor, ScheduledMotion motion)
        {
            if (actor == Guid.Empty)
                return;

            if (!assignments.TryGetValue(actor, out List<ScheduledMotion>? list))
            {
                list = [];
                assignments.Add(actor, list);
            }

            list.Add(motion);
        }
    }

    private static void WritePlaylist(BinaryWriter writer, PoserPerformerTracks tracks, IReadOnlySet<string> files)
    {
        writer.Write(tracks.Enabled);
        writer.Write((byte)tracks.Channels);
        writer.Write((byte)tracks.EndBehavior);
        writer.Write(tracks.Delay);
        writer.Write(CheckCount(tracks.Clips.Length, MaximumItems));
        Span<byte> link = stackalloc byte[16];

        foreach (SequenceClip clip in tracks.Clips)
        {
            writer.Write((byte)clip.Kind);
            WriteSource(writer, clip.Source, files);
            writer.Write(clip.Duration);
            writer.Write(clip.Take);
            clip.Link.TryWriteBytes(link);
            writer.Write(link);
            EncounterFlags role = clip.Secondary ? EncounterFlags.Secondary : EncounterFlags.None;

            if (clip.EncounterFace)
                role |= EncounterFlags.Face;

            writer.Write((byte)role);
            writer.Write(clip.Delay);
            writer.Write(clip.Blend);
            writer.Write(clip.In);
            writer.Write(clip.Out);
            writer.Write(clip.Speed);
            WriteSource(writer, clip.Lips, files);
            WriteSource(writer, clip.Expression, files);
            WriteSource(writer, clip.Gaze, files);
        }
    }

    private static PoserPerformerTracks ReadPlaylist(BinaryReader reader, Directories directories)
    {
        bool enabled = reader.ReadBoolean();
        var channels = (MotionChannels)reader.ReadByte();
        var end = (PlaylistEnd)reader.ReadByte();
        double delay = reader.ReadDouble();

        if (!Enum.IsDefined(end) || (channels & ~MotionChannels.All) != 0 || delay is not (>= 0 and <= 86400))
            throw new InvalidDataException("Invalid playlist settings.");

        ImmutableArray<SequenceClip>.Builder clips = ImmutableArray.CreateBuilder<SequenceClip>(CheckCount(reader.ReadInt32(), MaximumItems));
        Span<byte> link = stackalloc byte[16];

        while (clips.Count < clips.Capacity)
        {
            var kind = (SequenceSource)reader.ReadByte();
            string source = ReadSource(reader, directories);
            double duration = reader.ReadDouble();
            int take = reader.ReadInt32();
            reader.BaseStream.ReadExactly(link);
            var role = (EncounterFlags)reader.ReadByte();

            var clip = new SequenceClip(kind, source, duration)
            {
                Take = take,
                Link = new Guid(link),
                Secondary = (role & EncounterFlags.Secondary) != 0,
                EncounterFace = (role & EncounterFlags.Face) != 0,
                Delay = reader.ReadDouble(),
                Blend = reader.ReadDouble(),
                In = reader.ReadDouble(),
                Out = reader.ReadDouble(),
                Speed = reader.ReadDouble(),
                Lips = ReadSource(reader, directories),
                Expression = ReadSource(reader, directories),
                Gaze = ReadSource(reader, directories)
            };

            if (!Enum.IsDefined(kind) || take < 0 || kind == SequenceSource.Encounter != (source.Length == 0) || (role & ~(EncounterFlags.Face | EncounterFlags.Secondary)) != 0 || (kind != SequenceSource.Encounter && (clip.Link != Guid.Empty || role != EncounterFlags.None)))
                throw new InvalidDataException("Invalid animation source.");

            if (!double.IsFinite(duration) || !(clip.In >= 0 && clip.Out <= duration && clip.Out - clip.In >= SequenceClip.MinimumLength - PoserSequence.TimeTolerance) || clip.Speed is not (>= .1 and <= 4) || clip.Delay is not (>= 0 and <= 86400) || clip.Blend is not (>= 0 and <= 86400))
                throw new InvalidDataException("Invalid playlist timing.");

            clips.Add(clip);
        }

        return new PoserPerformerTracks
        {
            Enabled = enabled,
            Channels = channels,
            EndBehavior = end,
            Delay = delay,
            Clips = clips.MoveToImmutable()
        };
    }

    [Flags]
    private enum EncounterFlags : byte
    {
        None = 0,
        Secondary = 1,
        Face = 2
    }

    private readonly record struct ScheduledMotion(SequenceClip Clip, double Start, bool Repeat, MotionChannels Channels);
}