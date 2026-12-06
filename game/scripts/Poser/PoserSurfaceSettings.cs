using Godot;

namespace AAReborn.Poser;

internal enum PoserSurfaceKind : byte
{
    Water = 0,
    Puddle = 1,
    GroundSnow = 2,
    Ice = 3
}

internal enum PoserReflectionResolution : ushort
{
    Pixels128 = 128,
    Pixels256 = 256,
    Pixels512 = 512,
    Pixels1024 = 1024,
    Pixels2048 = 2048,
    Pixels4096 = 4096
}

internal sealed record PoserSurfaceSettings(PoserSurfaceKind Kind)
{
    internal const int MapSize = 32;
    internal const int MapBytes = MapSize * MapSize;
    internal const float MinimumRippleScale = .1f;
    internal const float MaximumRippleScale = 12;
    internal const float MaximumRippleSpeed = 5;
    internal float Coverage { get; init; } = 1;
    internal Color Tint { get; init; }
    internal float Reflection { get; init; } = .8f;
    internal PoserReflectionResolution ReflectionResolution { get; init; } = PoserReflectionResolution.Pixels512;
    internal float RippleStrength { get; init; } = .2f;
    internal float RippleScale { get; init; } = 1;
    internal float RippleSpeed { get; init; } = 1;
    internal bool Frozen { get; init; }
    internal float Phase { get; init; }
    internal byte[] Deposit { get; init; } = [];
    internal bool IsWater => Kind is PoserSurfaceKind.Water or PoserSurfaceKind.Puddle;

    internal static bool CanAccumulate(PoserEffectKind weather, PoserSurfaceKind patch)
    {
        return weather switch
        {
            PoserEffectKind.Rain => patch == PoserSurfaceKind.Puddle,
            PoserEffectKind.Snow => patch is PoserSurfaceKind.GroundSnow or PoserSurfaceKind.Ice,
            _ => false
        };
    }

    internal static string Caption(PoserSurfaceKind kind)
    {
        return kind == PoserSurfaceKind.GroundSnow ? "Ground snow" : kind.ToString();
    }

    internal static PoserSurfaceSettings Create(PoserSurfaceKind kind)
    {
        return new(kind)
        {
            Tint = kind switch
            {
                PoserSurfaceKind.Water => new("247482"),
                PoserSurfaceKind.Puddle => new("616f73"),
                PoserSurfaceKind.GroundSnow => new("e0e7ea"),
                PoserSurfaceKind.Ice => new("a9cfd7"),
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            }
        };
    }
}
