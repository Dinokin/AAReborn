using Godot;

namespace AAReborn.Poser;

internal enum PoserEffectKind : byte
{
    Rain = 0,
    Fire = 1,
    Sparkles = 2,
    Snow = 3,
    Fireflies = 4,
    Fog = 5,
    Mist = 6,
    Smoke = 7,
    Embers = 8,
    HandheldSparkler = 9,
    Fountain = 10,
    Peony = 11,
    Ring = 12,
    Willow = 13
}

internal sealed record PoserEffectSettings(PoserEffectKind Kind, int Seed)
{
    internal const float MinimumSize = .02f;
    internal const float MaximumSize = 32;
    internal const float MinimumExtent = .1f;
    private const float MaximumLocalExtent = 100;
    private const float MaximumAerialExtent = 2000;
    internal const float MaximumSpeed = 10;
    internal const float MaximumWind = 20;
    internal const float MinimumLifetime = .1f;
    internal const float MaximumLifetime = 12;
    internal const float MaximumPulse = 10;
    internal const float MaximumGlowBrightness = 8;
    internal const float MaximumLightEnergy = 16;

    internal int Count { get; init; }
    internal float Size { get; init; }
    internal float Spread { get; init; }
    internal float Height { get; init; }
    internal float Speed { get; init; } = 1;
    internal float Wind { get; init; }
    internal float Lifetime { get; init; } = 1;
    internal float Pulse { get; init; } = 1;
    internal float Flicker { get; init; }
    internal float GlowBrightness { get; init; } = 1;
    internal float LightEnergy { get; init; }
    internal Color Tint { get; init; }
    internal bool Frozen { get; init; }
    internal float Time { get; init; }
    internal float MotionTime { get; init; }
    internal Guid SurfaceTarget { get; init; }
    internal const float DefaultBuildupRate = .035f;
    internal float BuildupRate { get; init; } = DefaultBuildupRate;

    internal float MaximumExtent => Kind is PoserEffectKind.Peony or PoserEffectKind.Ring or PoserEffectKind.Willow ? MaximumAerialExtent : MaximumLocalExtent;

    internal int MaximumCount => Kind switch
    {
        PoserEffectKind.Rain or PoserEffectKind.Snow => 2048,
        PoserEffectKind.Sparkles => 100,
        PoserEffectKind.Fire or PoserEffectKind.Fireflies => 256,
        PoserEffectKind.Fog or PoserEffectKind.Mist or PoserEffectKind.Smoke => 128,
        PoserEffectKind.Embers or PoserEffectKind.HandheldSparkler or PoserEffectKind.Fountain or PoserEffectKind.Peony or PoserEffectKind.Ring or PoserEffectKind.Willow => 512,
        _ => throw new ArgumentOutOfRangeException(nameof(Kind))
    };

    internal static string Caption(PoserEffectKind kind)
    {
        return kind switch
        {
            PoserEffectKind.Rain => "Rain",
            PoserEffectKind.Fire => "Fire",
            PoserEffectKind.Sparkles => "Sparkles",
            PoserEffectKind.Snow => "Snow",
            PoserEffectKind.Fireflies => "Fireflies",
            PoserEffectKind.Fog => "Fog",
            PoserEffectKind.Mist => "Mist",
            PoserEffectKind.Smoke => "Smoke",
            PoserEffectKind.Embers => "Embers",
            PoserEffectKind.HandheldSparkler => "Handheld sparkler",
            PoserEffectKind.Fountain => "Fountain",
            PoserEffectKind.Peony => "Peony",
            PoserEffectKind.Ring => "Ring",
            PoserEffectKind.Willow => "Willow",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    internal static PoserEffectSettings Create(PoserEffectKind kind)
    {
        int seed = Random.Shared.Next();

        return kind switch
        {
            PoserEffectKind.Rain => new(kind, seed) { Count = 600, Size = .12f, Spread = 16, Height = 21, Wind = 1, Tint = new("9ebfdb") },
            PoserEffectKind.Fire => new(kind, seed) { Count = 60, Size = 2, Spread = 1.25f, Height = 5, Flicker = .65f, LightEnergy = 3, Tint = new("ff922e") },
            PoserEffectKind.Sparkles => new(kind, seed) { Count = 25, Size = .75f, Spread = 4, Height = 6, Lifetime = 2.2f, LightEnergy = 1, Tint = new("ffe1a6") },
            PoserEffectKind.Snow => new(kind, seed) { Count = 260, Size = .19f, Spread = 14, Height = 18, Wind = .4f, Tint = new("e9f4ff") },
            PoserEffectKind.Fireflies => new(kind, seed) { Count = 32, Size = .58f, Spread = 7, Height = 5, Pulse = .65f, LightEnergy = 1, Tint = new("d9ff72") },
            PoserEffectKind.Fog => new(kind, seed) { Count = 28, Size = 9, Spread = 12, Height = 5, Wind = .45f, Tint = new("a9b4c3") },
            PoserEffectKind.Mist => new(kind, seed) { Count = 22, Size = 7, Spread = 10, Height = 1.5f, Wind = .6f, Tint = new("b9d2dc") },
            PoserEffectKind.Smoke => new(kind, seed) { Count = 32, Size = 3, Spread = 1.25f, Height = 9, Wind = .55f, Tint = new("77747a") },
            PoserEffectKind.Embers => new(kind, seed) { Count = 38, Size = .14f, Spread = 1.7f, Height = 6, Wind = .35f, Lifetime = 3.4f, LightEnergy = .4f, Tint = new("ff8e44") },
            PoserEffectKind.HandheldSparkler => new(kind, seed) { Count = 65, Size = .07f, Spread = 1.65f, Height = 2.8f, Lifetime = .52f, LightEnergy = .8f, Tint = new("ffd292") },
            PoserEffectKind.Fountain => new(kind, seed) { Count = 135, Size = .14f, Spread = 3, Height = 8.5f, Lifetime = 1.65f, LightEnergy = 2, Tint = new("ffb65a") },
            PoserEffectKind.Peony => new(kind, seed) { Count = 100, Size = .23f, Spread = 8, Height = 16, Lifetime = 3.5f, Pulse = .55f, LightEnergy = 4, Tint = new("ff709e") },
            PoserEffectKind.Ring => new(kind, seed) { Count = 80, Size = .26f, Spread = 8.5f, Height = 17, Lifetime = 3.8f, Pulse = .6f, LightEnergy = 4, Tint = new("72d7ff") },
            PoserEffectKind.Willow => new(kind, seed) { Count = 76, Size = .22f, Spread = 10, Height = 19, Lifetime = 5, Pulse = .8f, LightEnergy = 4, Tint = new("ffcd70") },
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }
}
