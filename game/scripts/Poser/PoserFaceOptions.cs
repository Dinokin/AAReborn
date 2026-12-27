using System.Collections.Immutable;

namespace AAReborn.Poser;

internal enum PoserGazeMode : byte
{
    Manual = 0,
    Viewport = 1,
    Camera = 2,
    Character = 3,
    Object = 4,
    Bone = 5
}

internal sealed record PoserFaceOptions
{
    internal static readonly PoserFaceOptions Default = new();
    internal PoserGazeMode Gaze { get; init; }
    internal Guid Target { get; init; }
    internal string Bone { get; init; } = "";
    internal bool HideIrises { get; init; }
    internal bool HideEyelids { get; init; }
    internal ImmutableHashSet<string> Emotes { get; init; } = ImmutableHashSet<string>.Empty;

    internal static PoserItemKind? TargetKind(PoserGazeMode mode)
    {
        return mode switch
        {
            PoserGazeMode.Manual or PoserGazeMode.Viewport => null,
            PoserGazeMode.Camera => PoserItemKind.Camera,
            PoserGazeMode.Character or PoserGazeMode.Bone => PoserItemKind.Character,
            PoserGazeMode.Object => PoserItemKind.Object,
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
    }
}