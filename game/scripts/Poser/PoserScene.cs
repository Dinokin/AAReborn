using Godot;

namespace AAReborn.Poser;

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