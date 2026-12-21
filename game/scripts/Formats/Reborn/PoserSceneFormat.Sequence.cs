using System.Collections.Immutable;
using AAReborn.Characters.Appearance;
using AAReborn.Poser;
using Godot;

namespace AAReborn.Formats.Reborn;

internal static partial class PoserSceneFormat
{
    private static void WriteSequence(BinaryWriter writer, PoserSequence sequence, IReadOnlySet<string> files)
    {
        writer.Write(sequence.Duration);
        writer.Write(sequence.Speed);
        writer.Write(sequence.Loop);
        writer.Write(CheckCount(sequence.Roles.Count, MaximumItems));

        foreach ((Guid id, SequenceRole role) in sequence.Roles)
        {
            writer.Write(id.ToByteArray());
            writer.Write(role.Target.ToByteArray());
            writer.Write((byte)role.Kind);
            writer.Write(role.Name);
            writer.Write(role.Pending is not null);

            if (role.Pending is { } pending)
                WritePerformer(writer, pending, files);
        }

        writer.Write(CheckCount(sequence.Clips.Length, MaximumItems));

        foreach (SequenceClip clip in sequence.Clips)
        {
            writer.Write(clip.Role.ToByteArray());
            writer.Write((byte)clip.Kind);
            writer.Write(clip.Partner.ToByteArray());
            WriteSource(writer, clip.Source, files);
            writer.Write(clip.Take);
            writer.Write(clip.Start);
            writer.Write(clip.Length);
            writer.Write(clip.In);
            writer.Write(clip.Out);
            writer.Write(clip.Speed);
            writer.Write(clip.Repeat);
            writer.Write((byte)clip.Channels);
        }

        writer.Write(CheckCount(sequence.Keys.Length, MaximumItems));

        foreach (SequenceKey key in sequence.Keys)
        {
            ValidateJointKey(key);
            writer.Write(key.Track.Role.ToByteArray());
            writer.Write((byte)key.Track.Channel);
            writer.Write(key.Track.Joint);
            writer.Write(key.Time);
            writer.Write(key.Amount);
            writer.Write((byte)key.Blend);

            if (key.Sky is { } sky)
                WriteSky(writer, sky, files);

            if (key.Item is not { } item)
                continue;

            ValidateItem(item);
            WriteVector(writer, item.Position);
            WriteVector(writer, item.Rotation);
            WriteVector(writer, item.Scale);
            WriteVector(writer, item.Shear);
            writer.Write(item.LightColor.ToRgba32());
            writer.Write(item.Intensity);
            writer.Write(item.LightRange);
            writer.Write(item.CastShadows);
            writer.Write(item.Fov);
            writer.Write(item.FocusDistance);
            writer.Write(item.BlurStrength);
            writer.Write((byte)item.Outfit);
            writer.Write((byte)item.Clothing);

            if (item.Kind == PoserItemKind.Character)
                WritePose(writer, item.Pose);
        }
    }

    private static void ValidateJointKey(SequenceKey key)
    {
        if (key.Track.Channel == SequenceChannel.Joint)
        {
            if (key.Track.Joint.Length == 0 || key.Item?.Pose.Joints is not { Count: 1 } joints || !joints.ContainsKey(key.Track.Joint))
                throw new InvalidDataException("Invalid joint key.");
        }
        else if (key.Track.Joint.Length != 0)
        {
            throw new InvalidDataException("Invalid sequence joint selection.");
        }
    }

    private static PoserSequence ReadSequence(BinaryReader reader, Directories directories)
    {
        double duration = reader.ReadDouble();
        double speed = reader.ReadDouble();
        bool loop = reader.ReadBoolean();

        if (!double.IsFinite(duration) || duration < 0 || speed is not (>= 0.1 and <= 4))
            throw new InvalidDataException("Invalid playback timing.");

        ImmutableDictionary<Guid, SequenceRole>.Builder roles = ImmutableDictionary.CreateBuilder<Guid, SequenceRole>();
        int count = CheckCount(reader.ReadInt32(), MaximumItems);

        for (var i = 0; i < count; i++)
        {
            Guid id = ReadId();
            var role = new SequenceRole(ReadId(), (PoserItemKind)reader.ReadByte(), reader.ReadString());

            if (reader.ReadBoolean())
                role = role with
                {
                    Pending = ReadPerformer(reader, directories, true)
                };

            if (id == Guid.Empty || !Enum.IsDefined(role.Kind) || !roles.TryAdd(id, role))
                throw new InvalidDataException("Invalid sequence role.");
        }

        ImmutableArray<SequenceClip>.Builder clips = ImmutableArray.CreateBuilder<SequenceClip>(CheckCount(reader.ReadInt32(), MaximumItems));

        while (clips.Count < clips.Capacity)
        {
            Guid primary = ReadId();
            var kind = (SequenceSource)reader.ReadByte();
            Guid partner = ReadId();

            var clip = new SequenceClip(primary, ReadSource(reader, directories), reader.ReadInt32(), reader.ReadDouble())
            {
                Kind = kind,
                Partner = partner,
                Length = reader.ReadDouble(),
                In = reader.ReadDouble(),
                Out = reader.ReadDouble(),
                Speed = reader.ReadDouble(),
                Repeat = reader.ReadBoolean(),
                Channels = (MotionChannels)reader.ReadByte()
            };

            if (!Enum.IsDefined(kind) || kind == SequenceSource.Encounter != (clip.Source.Length == 0) || (kind == SequenceSource.Encounter && (partner == primary || !roles.ContainsKey(partner))))
                throw new InvalidDataException("Invalid sequence motion source.");

            if (!roles.ContainsKey(clip.Role) || clip.Take < 0 || !double.IsFinite(clip.Start + clip.Length + clip.Out) || clip.Start < 0 || clip.Length <= 0 || !(clip.In >= 0 && clip.Out > clip.In) || clip.Speed is not (>= 0.1 and <= 4) || (clip.Channels & ~MotionChannels.All) != 0)
                throw new InvalidDataException("Invalid motion clip.");

            if (roles[primary].Kind != PoserItemKind.Character && (kind != SequenceSource.Gltf || roles[primary].Kind != PoserItemKind.Object))
                throw new InvalidDataException("Incompatible motion target.");

            if (kind == SequenceSource.Encounter ? roles[partner].Kind != PoserItemKind.Character : partner != Guid.Empty)
                throw new InvalidDataException("Invalid motion partner.");

            clips.Add(clip);
        }

        ImmutableArray<SequenceKey>.Builder keys = ImmutableArray.CreateBuilder<SequenceKey>(CheckCount(reader.ReadInt32(), MaximumItems));

        var simultaneous = new HashSet<SequenceTrack>();

        while (keys.Count < keys.Capacity)
        {
            var track = new SequenceTrack(ReadId(), (SequenceChannel)reader.ReadByte(), reader.ReadString());

            var key = new SequenceKey(track, reader.ReadDouble())
            {
                Amount = ReadAmount(reader, 1),
                Blend = (JointBlend)reader.ReadByte()
            };

            if (!Enum.IsDefined(track.Channel) || !Enum.IsDefined(key.Blend) || !double.IsFinite(key.Time) || key.Time < (keys.Count == 0 ? 0 : keys[^1].Time))
                throw new InvalidDataException("Invalid sequence key.");

            if (keys.Count != 0 && key.Time != keys[^1].Time)
                simultaneous.Clear();

            if (!simultaneous.Add(track.Channel == SequenceChannel.Cut
                ? track with
                {
                    Role = Guid.Empty
                }
                : track))
                throw new InvalidDataException("Duplicate key at the same time.");

            bool global = track.Channel.IsSky() || track.Channel is SequenceChannel.Volume or SequenceChannel.Audio;

            if (global != (track.Role == Guid.Empty))
                throw new InvalidDataException("Invalid sequence track target.");

            if (track.Channel.IsSky())
            {
                key = key with
                {
                    Sky = ReadSky(reader, directories, true)
                };
            }
            else if (track.Channel is not (SequenceChannel.Audio or SequenceChannel.Volume))
            {
                if (!roles.TryGetValue(track.Role, out SequenceRole? role))
                    throw new InvalidDataException("Missing sequence role.");

                bool compatible = track.Channel switch
                {
                    SequenceChannel.Transform or SequenceChannel.Position or SequenceChannel.Rotation or SequenceChannel.Visible => true,
                    SequenceChannel.Scale => role.Kind is PoserItemKind.Object or PoserItemKind.Character or PoserItemKind.Group,
                    SequenceChannel.Fov => role.Kind is PoserItemKind.Light or PoserItemKind.Camera,
                    SequenceChannel.Light or SequenceChannel.LightColor or SequenceChannel.Intensity or SequenceChannel.LightRange or SequenceChannel.CastShadows => role.Kind == PoserItemKind.Light,
                    SequenceChannel.Cut or SequenceChannel.Lens or SequenceChannel.FocusDistance or SequenceChannel.BlurStrength => role.Kind == PoserItemKind.Camera,
                    SequenceChannel.Pose or SequenceChannel.Joint or SequenceChannel.Face or SequenceChannel.Eyes or SequenceChannel.Lips or SequenceChannel.Gaze or SequenceChannel.Clothing or >= SequenceChannel.Outfit and <= SequenceChannel.MouthExpression => role.Kind == PoserItemKind.Character,
                    SequenceChannel.Enabled or SequenceChannel.Animation or SequenceChannel.Collision => role.Kind == PoserItemKind.Object,
                    _ => false
                };

                if (!compatible)
                    throw new InvalidDataException("Incompatible sequence key.");

                var item = new PoserItem
                {
                    Kind = role.Kind,
                    Position = ReadVector(reader),
                    Rotation = ReadVector(reader),
                    Scale = ReadVector(reader),
                    Shear = ReadVector(reader),
                    LightColor = new Color(reader.ReadUInt32()),
                    Intensity = reader.ReadSingle(),
                    LightRange = reader.ReadSingle(),
                    CastShadows = reader.ReadBoolean(),
                    Fov = reader.ReadSingle(),
                    FocusDistance = reader.ReadSingle(),
                    BlurStrength = reader.ReadSingle(),
                    Outfit = (WardrobeSlot)reader.ReadByte(),
                    Clothing = (ClothingPreviewState)reader.ReadByte(),
                    Pose = role.Kind == PoserItemKind.Character ? ReadPose(reader) : new PoserPose()
                };

                ValidateItem(item);

                if (track.Channel is SequenceChannel.Light or SequenceChannel.Fov && item.Fov is not (>= PoserItem.MinimumFov and <= PoserItem.MaximumFov))
                    throw new InvalidDataException("Invalid sequence light or camera angle.");

                key = key with
                {
                    Item = item
                };
            }

            ValidateJointKey(key);
            keys.Add(key);
        }

        return new PoserSequence
        {
            Duration = duration,
            Speed = speed,
            Loop = loop,
            Roles = roles.ToImmutable(),
            Clips = clips.MoveToImmutable(),
            Keys = keys.MoveToImmutable()
        };

        Guid ReadId()
        {
            Span<byte> id = stackalloc byte[GuidBytes];
            reader.BaseStream.ReadExactly(id);

            return new Guid(id);
        }
    }
}