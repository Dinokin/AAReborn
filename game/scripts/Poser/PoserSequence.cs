namespace AAReborn.Poser;

internal enum SequenceSource : byte
{
    Gltf = 0,
    Vmd = 1,
    Encounter = 2
}

[Flags]
internal enum MotionChannels : byte
{
    Body = 1,
    Lips = 2,
    Expression = 4,
    Gaze = 8,
    All = Body | Lips | Expression | Gaze
}

internal enum PlaylistEnd : byte
{
    Hold = 0,
    LoopPlaylist = 1,
    LoopLast = 2,
    Restore = 3
}

internal sealed record SequenceClip(SequenceSource Kind, string Source, double Duration)
{
    internal const double MinimumLength = .001;
    internal int Take { get; init; }
    internal Guid Link { get; init; }
    internal bool EncounterFace { get; init; }
    internal bool Secondary { get; init; }
    internal double Delay { get; init; }
    internal double Blend { get; init; } = .25;
    internal double In { get; init; }
    internal double Out { get; init; } = Duration;
    internal double Speed { get; init; } = 1;
    internal string Lips { get; init; } = "";
    internal string Expression { get; init; } = "";
    internal string Gaze { get; init; } = "";
    internal double Length => (Out - In) / Speed;
    internal bool IsAvatar => Source.EndsWith(".vrma", StringComparison.OrdinalIgnoreCase);
    internal bool HasVmd => Kind == SequenceSource.Vmd || Lips.Length + Expression.Length + Gaze.Length != 0;

    internal string Override(PerformanceTrack track)
    {
        return track switch
        {
            PerformanceTrack.Lips => Lips,
            PerformanceTrack.Expression => Expression,
            PerformanceTrack.Gaze => Gaze,
            _ => throw new ArgumentOutOfRangeException(nameof(track))
        };
    }
}

internal sealed record PoserSequence
{
    internal const double TimeTolerance = 1e-9;
    internal static readonly PoserSequence Empty = new();
    internal double Duration { get; init; }
    internal double Speed { get; init; } = 1;
    internal bool Loop { get; init; }
}