using System.Collections.Immutable;

namespace AAReborn.Poser;

internal enum SequenceSource : byte
{
    Gltf = 0,
    Vmd = 1,
    Encounter = 2
}

internal enum SequenceChannel : byte
{
    Transform = 0,
    Light = 1,
    Lens = 2,
    Cut = 3,
    Face = 4,
    Pose = 5,
    Joint = 6,
    Clothing = 7,
    Enabled = 8,
    Visible = 9,
    Animation = 10,
    Collision = 11,
    Sky = 12,
    Volume = 13,
    Audio = 14,
    Eyes = 15,
    Lips = 16,
    Gaze = 17,
    Position = 18,
    Rotation = 19,
    Scale = 20,
    LightColor = 21,
    Intensity = 22,
    LightRange = 23,
    CastShadows = 24,
    Fov = 25,
    FocusDistance = 26,
    BlurStrength = 27,
    Outfit = 28,
    ClothingState = 29,
    Blush = 30,
    BlushLines = 31,
    Tears = 32,
    Shimmer = 33,
    EyeExpression = 34,
    LeftEye = 35,
    RightEye = 36,
    HorizontalGaze = 37,
    VerticalGaze = 38,
    Brow = 39,
    MouthExpression = 40,
    Backdrop = 41,
    SkyRotation = 42,
    SkyBrightness = 43,
    StarTwinkle = 44,
    Bloom = 45,
    LensFlare = 46,
    SunAzimuth = 47,
    SunElevation = 48,
    SunDiameter = 49,
    SunCover = 50,
    SunStrength = 51,
    MoonAzimuth = 52,
    MoonElevation = 53,
    MoonDiameter = 54,
    MoonCover = 55,
    MoonStrength = 56
}

internal static class SequenceChannels
{
    internal static bool IsSky(this SequenceChannel channel)
    {
        return channel is SequenceChannel.Sky or (>= SequenceChannel.Backdrop and <= SequenceChannel.MoonStrength);
    }
}

internal enum JointBlend : byte
{
    Override = 0,
    Additive = 1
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

internal sealed record SequenceRole(Guid Target, PoserItemKind Kind, string Name)
{
    internal PoserPerformerTracks? Pending { get; init; }
}

internal sealed record SequenceClip(Guid Role, string Source, int Take, double Start)
{
    internal SequenceSource Kind { get; init; }
    internal Guid Partner { get; init; }
    internal double Length { get; init; }
    internal double In { get; init; }
    internal double Out { get; init; }
    internal double Speed { get; init; } = 1;
    internal bool Repeat { get; init; }
    internal MotionChannels Channels { get; init; } = MotionChannels.All;

    internal bool Contains(double seconds, bool final)
    {
        double remaining = Start + Length - seconds;

        return seconds + PoserSequence.TimeTolerance >= Start && (remaining > PoserSequence.TimeTolerance || (final && remaining >= -PoserSequence.TimeTolerance));
    }

    internal float SampleTime(double seconds)
    {
        double elapsed = Math.Clamp(seconds - Start, 0, Length) * Speed;
        double span = Out - In;

        return (float)(In + (Repeat ? AssignmentTiming.RepeatOffset(elapsed, span, Length * Speed) : Math.Min(elapsed, span)));
    }
}

internal readonly record struct SequenceTrack(Guid Role, SequenceChannel Channel, string Joint = "");

internal sealed record SequenceKey(SequenceTrack Track, double Time)
{
    internal PoserItem? Item { get; init; }
    internal PoserEnvironment? Sky { get; init; }
    internal float Amount { get; init; } = 1;
    internal JointBlend Blend { get; init; }
}

internal sealed record PoserSequence
{
    // Allow for rounding when converting a playhead position to fractional VMD frames and back.
    internal const double TimeTolerance = 1e-9;
    internal static readonly PoserSequence Empty = new();
    internal ImmutableDictionary<Guid, SequenceRole> Roles { get; init; } = ImmutableDictionary<Guid, SequenceRole>.Empty;
    internal ImmutableArray<SequenceClip> Clips { get; init; } = [];
    internal ImmutableArray<SequenceKey> Keys { get; init; } = [];
    internal double Duration { get; init; }
    internal double Speed { get; init; } = 1;
    internal bool Loop { get; init; }

    internal double End()
    {
        double end = Duration;

        foreach (SequenceClip clip in Clips)
            end = Math.Max(end, clip.Start + clip.Length);

        if (!Keys.IsEmpty)
            end = Math.Max(end, Keys[^1].Time);

        return end;
    }

    internal PoserSequence Put(SequenceKey key)
    {
        int index = 0;

        while (index < Keys.Length && Keys[index].Time <= key.Time + TimeTolerance)
        {
            if (Math.Abs(Keys[index].Time - key.Time) <= TimeTolerance && (Keys[index].Track == key.Track || (key.Track.Channel == SequenceChannel.Cut && Keys[index].Track.Channel == SequenceChannel.Cut)))
                return this with { Keys = Keys.SetItem(index, key with { Time = Keys[index].Time }) };

            index++;
        }

        while (index > 0 && Keys[index - 1].Time > key.Time)
            index--;

        return this with { Keys = Keys.Insert(index, key) };
    }
}