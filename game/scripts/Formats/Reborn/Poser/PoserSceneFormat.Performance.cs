using System.Collections.Immutable;
using AAReborn.Poser;

namespace AAReborn.Formats.Reborn.Poser;

internal static partial class PoserSceneFormat
{
    private static void WritePerformance(BinaryWriter writer, PoserPerformance performance, IReadOnlySet<string> embeddedFiles, Span<byte> id)
    {
        PerformanceFlags flags = PerformanceFlags.Playlists;

        if (performance.AvoidObstructions)
            flags |= PerformanceFlags.AvoidObstructions;

        if (performance.CharacterRelativeCamera)
            flags |= PerformanceFlags.CharacterRelativeCamera;

        writer.Write((byte)flags);
        writer.Write(performance.CameraScale);
        WriteSource(writer, performance.CameraMotion, embeddedFiles);
        WriteSource(writer, performance.Audio, embeddedFiles);
        WriteTiming(writer, performance.CameraTiming);
        WriteTiming(writer, performance.AudioTiming);
        writer.Write(CheckCount(performance.Performers.Count, MaximumItems));

        foreach ((Guid actor, PoserPerformerTracks tracks) in performance.Performers)
        {
            actor.TryWriteBytes(id);
            writer.Write(id);

            WritePerformer(writer, tracks, embeddedFiles);
        }

        WriteSequence(writer, performance.Sequence);
    }

    private static PoserPerformance ReadPerformance(BinaryReader reader, Directories directories, PoserItem[] items, Span<byte> id)
    {
        var flags = (PerformanceFlags)reader.ReadByte();
        bool timed = (flags & (PerformanceFlags.Playlists | PerformanceFlags.Sequence)) != 0;
        float scale = reader.ReadSingle();
        string camera = ReadSource(reader, directories);
        string audio = ReadSource(reader, directories);
        AssignmentTiming? cameraTiming = timed ? ReadTiming(reader) : null;
        AssignmentTiming? audioTiming = timed ? ReadTiming(reader) : null;
        int count = CheckCount(reader.ReadInt32(), items.Length);
        ImmutableDictionary<Guid, PoserPerformerTracks>.Builder performers = ImmutableDictionary.CreateBuilder<Guid, PoserPerformerTracks>();

        for (var index = 0; index < count; index++)
        {
            reader.BaseStream.ReadExactly(id);
            PoserPerformerTracks tracks = ReadPerformer(reader, directories, flags);

            if (!performers.TryAdd(new Guid(id), tracks))
                throw new InvalidDataException("Duplicate MMD performer.");
        }

        PoserSequence sequence = timed ? ReadSequence(reader) : PoserSequence.Empty;

        if ((flags & PerformanceFlags.Playlists) == 0 && (flags & PerformanceFlags.Sequence) != 0)
            ImportTimelineMotions(reader, directories, performers);

        var performance = new PoserPerformance
        {
            Sequence = sequence,
            Performers = performers.ToImmutable(),
            AvoidObstructions = (flags & PerformanceFlags.AvoidObstructions) != 0,
            CharacterRelativeCamera = (flags & PerformanceFlags.CharacterRelativeCamera) != 0,
            CameraScale = scale,
            CameraMotion = camera,
            Audio = audio,
            CameraTiming = cameraTiming,
            AudioTiming = audioTiming
        };

        ValidatePerformance(performance, items);

        return performance;
    }

    private static void WriteTiming(BinaryWriter writer, AssignmentTiming? timing)
    {
        writer.Write(timing is not null);

        if (timing is null)
            return;

        ValidateTiming(timing);
        writer.Write(timing.Start);
        writer.Write(timing.Length);
        writer.Write(timing.In);
        writer.Write(timing.Out);
        writer.Write(timing.Speed);
        writer.Write(timing.Repeat);
    }

    private static AssignmentTiming? ReadTiming(BinaryReader reader)
    {
        if (!reader.ReadBoolean())
            return null;

        var timing = new AssignmentTiming(reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble(), reader.ReadBoolean());
        ValidateTiming(timing);

        return timing;
    }

    private static void ValidateTiming(AssignmentTiming timing)
    {
        if (!double.IsFinite(timing.End + timing.Out) || timing.Start < 0 || timing.Length <= 0 || !(timing.In >= 0 && timing.Out > timing.In) || timing.Speed is not (>= .1 and <= 4))
            throw new InvalidDataException("Invalid track timing.");
    }

    private static void WritePerformer(BinaryWriter writer, PoserPerformerTracks tracks, IReadOnlySet<string> embeddedFiles)
    {
        WritePlaylist(writer, tracks, embeddedFiles);

        foreach (PerformanceTrack layer in PoserPerformerTracks.Layers)
            WriteSource(writer, tracks.Source(layer), embeddedFiles);

        FocusPointState focus = tracks.ExcludeFromFocus ? FocusPointState.Excluded : tracks.FocusOffset.HasValue ? FocusPointState.Offset : FocusPointState.Default;
        writer.Write((byte)focus);

        if (tracks.FocusOffset is { } offset)
            WriteVector(writer, offset);

        writer.Write(tracks.FocusReferencePosition.HasValue);

        if (tracks.FocusReferencePosition is { } reference)
            WriteVector(writer, reference);

        foreach (PerformanceTrack layer in PoserPerformerTracks.Layers)
            WriteTiming(writer, tracks.Timing(layer));
    }

    private static PoserPerformerTracks ReadPerformer(BinaryReader reader, Directories directories, PerformanceFlags flags)
    {
        bool playlists = (flags & PerformanceFlags.Playlists) != 0;
        string body = playlists ? "" : ReadSource(reader, directories);
        PoserPerformerTracks tracks = playlists ? ReadPlaylist(reader, directories) : new PoserPerformerTracks();

        tracks = tracks with
        {
            Lips = ReadSource(reader, directories),
            Expression = ReadSource(reader, directories),
            Gaze = ReadSource(reader, directories)
        };

        tracks = (FocusPointState)reader.ReadByte() switch
        {
            FocusPointState.Default => tracks,
            FocusPointState.Offset => tracks with
            {
                FocusOffset = ReadVector(reader)
            },
            FocusPointState.Excluded => tracks with
            {
                ExcludeFromFocus = true
            },
            _ => throw new InvalidDataException("Invalid MMD focus point state.")
        };

        if ((flags & (PerformanceFlags.Playlists | PerformanceFlags.HasFocusReferences)) != 0 && reader.ReadBoolean())
            tracks = tracks with
            {
                FocusReferencePosition = ReadVector(reader)
            };

        bool timed = (flags & (PerformanceFlags.Playlists | PerformanceFlags.Sequence)) != 0;

        if (!playlists)
        {
            AssignmentTiming? timing = timed ? ReadTiming(reader) : null;

            if (body.Length > 0)
                tracks = ImportBody(tracks, body, timing);
            else if (timing is not null)
                throw new InvalidDataException("Missing timed body motion.");
        }

        if (!timed)
            return tracks;

        foreach (PerformanceTrack layer in PoserPerformerTracks.Layers)
        {
            if (ReadTiming(reader) is not { } timing)
                continue;

            if (tracks.Source(layer).Length == 0)
                throw new InvalidDataException("Missing timed performer track source.");

            tracks = tracks.WithTiming(layer, timing);
        }

        return tracks;
    }

    private static void ValidatePerformance(PoserPerformance performance, IReadOnlyList<PoserItem> items)
    {
        if ((performance.CameraTiming is not null && performance.CameraMotion.Length == 0) || (performance.AudioTiming is not null && performance.Audio.Length == 0))
            throw new InvalidDataException("Missing timed track source.");

        if (!float.IsFinite(performance.CameraScale) || performance.CameraScale < 0 || (performance.CameraMotion.Length != 0 && performance.CameraScale == 0))
            throw new InvalidDataException("Invalid VMD camera scale.");

        var targets = new Dictionary<Guid, PoserItemKind>(items.Count);

        foreach (PoserItem item in items)
            targets.Add(item.Id, item.Kind);

        try
        {
            _ = new PlaylistSchedule(performance);
        }
        catch (PlaylistConflict error)
        {
            throw new InvalidDataException("Circular playlist links.", error);
        }

        foreach ((Guid actor, PoserPerformerTracks tracks) in performance.Performers)
        {
            if (!targets.TryGetValue(actor, out PoserItemKind kind) || kind is not (PoserItemKind.Character or PoserItemKind.Object) || !tracks.HasTracks || (tracks.FocusOffset is { } offset && !offset.IsFinite()) || (tracks.FocusReferencePosition is { } reference && !reference.IsFinite()))
                throw new InvalidDataException("Invalid performer or focus point.");

            tracks.ValidateSources();

            if (kind == PoserItemKind.Object && (tracks.HasFaceFiles || tracks.Clips.Any(static clip => clip.Kind != SequenceSource.Gltf || clip.IsAvatar || clip.HasVmd)))
                throw new InvalidDataException("Invalid object animation.");
        }
    }

    private enum FocusPointState : byte
    {
        Default = 0,
        Offset = 1,
        Excluded = 2
    }

    [Flags]
    private enum PerformanceFlags : byte
    {
        None = 0,
        AvoidObstructions = 1 << 1, // Bit zero was used by the experimental character physics toggle.
        CharacterRelativeCamera = 1 << 2,
        HasFocusReferences = 1 << 3,
        Sequence = 1 << 4,
        Playlists = 1 << 5
    }
}