using System.Collections.Immutable;
using AAReborn.Characters.Rendering.Shared;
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

internal sealed record AssignmentTiming(double Start, double Length, double In, double Out, double Speed, bool Repeat)
{
    internal double End => Start + Length;

    internal NativeSequence.Timing Timing => new(Start, Length, In, Out)
    {
        Speed = Speed,
        Repeat = Repeat ? 1 : 0
    };
}

internal sealed record PoserPerformerTracks
{
    internal static readonly PerformanceTrack[] Layers = [PerformanceTrack.Lips, PerformanceTrack.Expression, PerformanceTrack.Gaze];

    internal ImmutableArray<SequenceClip> Clips { get; init; } = [];
    internal bool Enabled { get; init; } = true;
    internal MotionChannels Channels { get; init; } = MotionChannels.All;
    internal double Delay { get; init; }
    internal PlaylistEnd EndBehavior { get; init; }
    internal bool Active => Enabled && Channels != 0;
    internal bool HasFaceFiles => Lips.Length + Expression.Length + Gaze.Length != 0;
    internal AssignmentTiming? LipsTiming { get; init; }
    internal AssignmentTiming? ExpressionTiming { get; init; }
    internal AssignmentTiming? GazeTiming { get; init; }
    internal string Lips { get; init; } = "";
    internal string Expression { get; init; } = "";
    internal string Gaze { get; init; } = "";
    internal Vector3? FocusOffset { get; init; }
    internal Vector3? FocusReferencePosition { get; init; }
    internal bool ExcludeFromFocus { get; init; }
    internal bool HasTracks => !Clips.IsEmpty || HasFaceFiles;

    internal void ValidateSources()
    {
        var avatar = false;
        bool vmd = HasFaceFiles;

        foreach (SequenceClip clip in Clips)
        {
            avatar |= clip.IsAvatar;
            vmd |= clip.HasVmd;

            if (avatar && vmd)
                throw new InvalidDataException("VMD and VRMA cannot be assigned to the same item. Replace the existing motion or remove its facial assignments.");
        }
    }

    internal string Source(PerformanceTrack track)
    {
        return track switch
        {
            PerformanceTrack.Lips => Lips,
            PerformanceTrack.Expression => Expression,
            PerformanceTrack.Gaze => Gaze,
            _ => throw new ArgumentOutOfRangeException(nameof(track))
        };
    }

    internal AssignmentTiming? Timing(PerformanceTrack track)
    {
        return track switch
        {
            PerformanceTrack.Lips => LipsTiming,
            PerformanceTrack.Expression => ExpressionTiming,
            PerformanceTrack.Gaze => GazeTiming,
            _ => throw new ArgumentOutOfRangeException(nameof(track))
        };
    }

    internal PoserPerformerTracks WithTiming(PerformanceTrack track, AssignmentTiming? timing)
    {
        return track switch
        {
            PerformanceTrack.Lips => this with
            {
                LipsTiming = timing
            },
            PerformanceTrack.Expression => this with
            {
                ExpressionTiming = timing
            },
            PerformanceTrack.Gaze => this with
            {
                GazeTiming = timing
            },
            _ => throw new ArgumentOutOfRangeException(nameof(track))
        };
    }

    internal PoserPerformerTracks WithSource(PerformanceTrack track, string path)
    {
        return track switch
        {
            PerformanceTrack.Lips => this with
            {
                Lips = path,
                LipsTiming = null
            },
            PerformanceTrack.Expression => this with
            {
                Expression = path,
                ExpressionTiming = null
            },
            PerformanceTrack.Gaze => this with
            {
                Gaze = path,
                GazeTiming = null
            },
            _ => throw new ArgumentOutOfRangeException(nameof(track))
        };
    }
}

internal sealed record PoserPerformance
{
    internal PoserSequence Sequence { get; init; } = PoserSequence.Empty;
    internal ImmutableDictionary<Guid, PoserPerformerTracks> Performers { get; init; } = ImmutableDictionary<Guid, PoserPerformerTracks>.Empty;
    internal bool AvoidObstructions { get; init; }
    internal bool CharacterRelativeCamera { get; init; }
    internal float CameraScale { get; init; }
    internal AssignmentTiming? CameraTiming { get; init; }
    internal AssignmentTiming? AudioTiming { get; init; }
    internal string CameraMotion { get; init; } = "";
    internal string Audio { get; init; } = "";
    internal bool HasTracks => Sequence != PoserSequence.Empty || Performers.Count != 0 || CameraMotion.Length != 0 || Audio.Length != 0;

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
        if (Source(actor, track) == path)
            return this;

        switch (track)
        {
            case PerformanceTrack.Camera:
                return this with
                {
                    CameraMotion = path,
                    CameraTiming = null
                };
            case PerformanceTrack.Audio:
                return this with
                {
                    Audio = path,
                    AudioTiming = null
                };
            case PerformanceTrack.Lips:
            case PerformanceTrack.Expression:
            case PerformanceTrack.Gaze:
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(track));
        }

        PoserPerformerTracks layers = (Performers.GetValueOrDefault(actor) ?? new PoserPerformerTracks()).WithSource(track, path);

        return this with
        {
            Performers = layers.HasTracks ? Performers.SetItem(actor, layers) : Performers.Remove(actor)
        };
    }
}