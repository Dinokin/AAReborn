namespace AAReborn.Poser;

// Layer order of Godot.Cubemap, in world axes (Y+ is up and Z− is forward).
internal enum PoserCubeFace
{
    PositiveX = 0,
    NegativeX = 1,
    PositiveY = 2,
    NegativeY = 3,
    PositiveZ = 4,
    NegativeZ = 5
}

internal sealed record PoserCubeSources
{
    internal static ReadOnlySpan<PoserCubeFace> Faces =>
    [
        PoserCubeFace.PositiveX,
        PoserCubeFace.NegativeX,
        PoserCubeFace.PositiveY,
        PoserCubeFace.NegativeY,
        PoserCubeFace.PositiveZ,
        PoserCubeFace.NegativeZ
    ];

    internal string PositiveX { get; init; } = "";
    internal string NegativeX { get; init; } = "";
    internal string PositiveY { get; init; } = "";
    internal string NegativeY { get; init; } = "";
    internal string PositiveZ { get; init; } = "";
    internal string NegativeZ { get; init; } = "";

    internal string this[PoserCubeFace face] => face switch
    {
        PoserCubeFace.PositiveX => PositiveX,
        PoserCubeFace.NegativeX => NegativeX,
        PoserCubeFace.PositiveY => PositiveY,
        PoserCubeFace.NegativeY => NegativeY,
        PoserCubeFace.PositiveZ => PositiveZ,
        PoserCubeFace.NegativeZ => NegativeZ,
        _ => throw new ArgumentOutOfRangeException(nameof(face))
    };

    internal PoserCubeSources Assign(PoserCubeFace face, string source)
    {
        return face switch
        {
            PoserCubeFace.PositiveX => this with
            {
                PositiveX = source
            },
            PoserCubeFace.NegativeX => this with
            {
                NegativeX = source
            },
            PoserCubeFace.PositiveY => this with
            {
                PositiveY = source
            },
            PoserCubeFace.NegativeY => this with
            {
                NegativeY = source
            },
            PoserCubeFace.PositiveZ => this with
            {
                PositiveZ = source
            },
            PoserCubeFace.NegativeZ => this with
            {
                NegativeZ = source
            },
            _ => throw new ArgumentOutOfRangeException(nameof(face))
        };
    }

    internal static string Label(PoserCubeFace face)
    {
        return face switch
        {
            PoserCubeFace.PositiveX => "X+",
            PoserCubeFace.NegativeX => "X−",
            PoserCubeFace.PositiveY => "Y+",
            PoserCubeFace.NegativeY => "Y−",
            PoserCubeFace.PositiveZ => "Z+",
            PoserCubeFace.NegativeZ => "Z−",
            _ => throw new ArgumentOutOfRangeException(nameof(face))
        };
    }
}