using System.Collections.Immutable;
using Godot;

namespace AAReborn.Poser;

internal enum PerformanceTrack : byte
{
    Body = 0,
    Lips = 1,
    Expression = 2,
    Gaze = 3,
    Camera = 4,
    Audio = 5
}

internal sealed record PoserPerformerTracks
{
    internal static readonly PerformanceTrack[] Layers = [PerformanceTrack.Body, PerformanceTrack.Lips, PerformanceTrack.Expression, PerformanceTrack.Gaze];

    internal string Body { get; init; } = "";
    internal string Lips { get; init; } = "";
    internal string Expression { get; init; } = "";
    internal string Gaze { get; init; } = "";
    internal Vector3? FocusOffset { get; init; }
    internal Vector3? FocusReferencePosition { get; init; }
    internal bool ExcludeFromFocus { get; init; }
    internal bool HasTracks => Body.Length != 0 || Lips.Length != 0 || Expression.Length != 0 || Gaze.Length != 0;

    internal string Source(PerformanceTrack track)
    {
        return track switch
        {
            PerformanceTrack.Body => Body,
            PerformanceTrack.Lips => Lips,
            PerformanceTrack.Expression => Expression,
            PerformanceTrack.Gaze => Gaze,
            _ => throw new ArgumentOutOfRangeException(nameof(track))
        };
    }

    internal PoserPerformerTracks WithSource(PerformanceTrack track, string path)
    {
        return track switch
        {
            PerformanceTrack.Body => this with { Body = path },
            PerformanceTrack.Lips => this with { Lips = path },
            PerformanceTrack.Expression => this with { Expression = path },
            PerformanceTrack.Gaze => this with { Gaze = path },
            _ => throw new ArgumentOutOfRangeException(nameof(track))
        };
    }
}

internal sealed record PoserPerformance
{
    internal ImmutableDictionary<Guid, PoserPerformerTracks> Performers { get; init; } = ImmutableDictionary<Guid, PoserPerformerTracks>.Empty;
    internal bool AvoidObstructions { get; init; }
    internal bool CharacterRelativeCamera { get; init; }
    internal float CameraScale { get; init; }
    internal string CameraMotion { get; init; } = "";
    internal string Audio { get; init; } = "";
    internal bool HasTracks => Performers.Count != 0 || CameraMotion.Length != 0 || Audio.Length != 0;

    internal Vector3? CameraFocusOffset(PoserPerformerTracks tracks)
    {
        if (tracks.ExcludeFromFocus)
            return null;

        return tracks.FocusOffset ?? (Performers.Count > 1 ? Vector3.Zero : null);
    }

    internal string Source(Guid actor, PerformanceTrack track)
    {
        return track switch
        {
            PerformanceTrack.Camera => CameraMotion,
            PerformanceTrack.Audio => Audio,
            _ => Performers.GetValueOrDefault(actor)?.Source(track) ?? ""
        };
    }

    internal PoserPerformance WithSource(Guid actor, PerformanceTrack track, string path)
    {
        if (track == PerformanceTrack.Camera)
            return this with { CameraMotion = path };

        if (track == PerformanceTrack.Audio)
            return this with { Audio = path };

        PoserPerformerTracks layers = (Performers.GetValueOrDefault(actor) ?? new PoserPerformerTracks()).WithSource(track, path);

        return this with { Performers = layers.HasTracks ? Performers.SetItem(actor, layers) : Performers.Remove(actor) };
    }
}