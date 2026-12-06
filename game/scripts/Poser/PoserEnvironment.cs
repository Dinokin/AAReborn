namespace AAReborn.Poser;

internal enum PoserSkyKind : byte
{
    Solid = 0,
    Daylight = 1,
    Night = 2,
    Panorama = 3
}

internal sealed record PoserEnvironment
{
    internal const float MaximumBrightness = 8f;
    internal static readonly PoserEnvironment Default = new();
    internal PoserSkyKind Sky { get; init; }
    internal string PanoramaSource { get; init; } = "";
    internal float RotationDegrees { get; init; }
    internal float Brightness { get; init; } = 1f;
}

internal sealed record PoserScene(IReadOnlyList<PoserItem> Items, PoserEnvironment Environment);
