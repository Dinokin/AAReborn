using Godot;

namespace AAReborn.Poser;

internal enum PoserSkyKind : byte
{
    Solid = 0,
    Daylight = 1,
    Night = 2,
    Panorama = 3,
    Cubemap = 4
}

internal sealed record PoserEnvironment
{
    internal const float MaximumBrightness = 8f;
    internal static readonly PoserEnvironment Default = new();
    internal PoserCelestialSettings Sun { get; init; } = PoserCelestialSettings.Daylight;
    internal PoserCelestialSettings Moon { get; init; } = PoserCelestialSettings.Night;
    internal float StarTwinkle { get; init; } = 0.3f;
    internal bool IsPreset => Sky is PoserSkyKind.Daylight or PoserSkyKind.Night;
    internal PoserCelestialSettings Celestial => Sky == PoserSkyKind.Night ? Moon : Sun;
    internal PoserSkyKind Sky { get; init; }
    internal string PanoramaSource { get; init; } = "";
    internal PoserCubeSources? CubeSources { get; init; }
    internal float RotationDegrees { get; init; }
    internal float Brightness { get; init; } = 1f;
}

internal readonly record struct PoserCelestialSettings
{
    internal const float MaximumDiameter = 45;
    internal const float MaximumStrength = 8;

    internal static readonly PoserCelestialSettings Daylight = new()
    {
        Azimuth = 24,
        Elevation = 32,
        Diameter = 2,
        Cover = 0.38f,
        Strength = 0.85f
    };

    internal static readonly PoserCelestialSettings Night = new()
    {
        Azimuth = 338,
        Elevation = 24,
        Diameter = 3.2f,
        Cover = 0.24f,
        Strength = 0.22f
    };

    internal float Azimuth { get; init; }
    internal float Elevation { get; init; }
    internal float Diameter { get; init; }
    internal float Cover { get; init; }
    internal float Strength { get; init; }
}

internal sealed record PoserPage(int Chapter, int Number, float Delay, PoserScene Still)
{
    internal const int MaximumNumber = 9999;
    internal const int MaximumDelay = 3600;
    internal const float MinimumDelay = 0.1f;

    internal static PageSpace? FindSpace(List<PoserPage> album, int chapter, int number)
    {
        var index = 0;
        int end = album.Count;

        while (index < end)
        {
            int middle = index + (end - index) / 2;
            PoserPage candidate = album[middle];

            if (candidate.Chapter < chapter || (candidate.Chapter == chapter && candidate.Number < number))
                index = middle + 1;
            else
                end = middle;
        }

        while (index < album.Count && album[index].Chapter == chapter && album[index].Number == number)
        {
            number++;
            index++;
        }

        return number <= MaximumNumber ? new PageSpace(index, number) : null;
    }

    internal readonly record struct PageSpace(int Index, int Number);
}

internal sealed record PoserScene(IReadOnlyList<PoserItem> Items, PoserEnvironment Environment, PoserPerformance? Performance = null)
{
    internal IReadOnlyList<PoserPage> Album { get; init; } = [];
    internal IReadOnlyList<PoserOutfit> Outfits { get; init; } = [];
    internal byte[] Preview { get; init; } = [];
    internal PoserSession? Session { get; init; }
}

internal sealed record PoserSession(Transform3D View, float Fov, double Frame, bool Previewing, bool Watching, Guid Cover, Guid Selection, Dictionary<Guid, byte[]> Physics)
{
    internal CameraRecovery Recovery { get; init; }
}

internal readonly record struct CameraRecovery(double Frame, double Obstructed, float Source, float Fraction);