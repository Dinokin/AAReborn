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

internal sealed record PoserPerformance(Guid Performer)
{
    internal Guid Camera { get; init; }
    internal bool AvoidObstructions { get; init; }
    internal string Body { get; init; } = "";
    internal string Lips { get; init; } = "";
    internal string Expression { get; init; } = "";
    internal string Gaze { get; init; } = "";
    internal string CameraMotion { get; init; } = "";
    internal string Audio { get; init; } = "";

    internal string Source(PerformanceTrack track)
    {
        return track switch
        {
            PerformanceTrack.Body => Body,
            PerformanceTrack.Lips => Lips,
            PerformanceTrack.Expression => Expression,
            PerformanceTrack.Gaze => Gaze,
            PerformanceTrack.Camera => CameraMotion,
            PerformanceTrack.Audio => Audio,
            _ => throw new ArgumentOutOfRangeException(nameof(track))
        };
    }

    internal PoserPerformance WithSource(PerformanceTrack track, string path)
    {
        return track switch
        {
            PerformanceTrack.Body => this with { Body = path },
            PerformanceTrack.Lips => this with { Lips = path },
            PerformanceTrack.Expression => this with { Expression = path },
            PerformanceTrack.Gaze => this with { Gaze = path },
            PerformanceTrack.Camera => this with { CameraMotion = path },
            PerformanceTrack.Audio => this with { Audio = path },
            _ => throw new ArgumentOutOfRangeException(nameof(track))
        };
    }
}
