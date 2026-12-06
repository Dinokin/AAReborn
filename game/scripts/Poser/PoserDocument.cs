using Godot;

namespace AAReborn.Poser;

internal enum PoserItemKind : byte
{
    Object = 0,
    Character = 1,
    Light = 2,
    Camera = 3
}

internal enum PoserLightKind : byte
{
    Directional = 0,
    Point = 1
}

internal sealed record PoserItem
{
    internal const int MinimumOutputDimension = 2;
    internal const int MaximumOutputDimension = 8192;

    internal Guid Id { get; init; } = Guid.NewGuid();
    internal PoserItemKind Kind { get; init; }
    internal string Name { get; init; } = "";
    internal Vector3 Position { get; init; }
    internal Vector3 Rotation { get; init; }
    internal Vector3 Scale { get; init; } = Vector3.One;
    internal string Source { get; init; } = "";
    internal string HostSource { get; init; } = "";
    internal PoserPose Pose { get; init; } = new();
    internal PoserLightKind LightKind { get; init; }
    internal Color LightColor { get; init; } = Colors.White;
    internal float Intensity { get; init; } = 1f;
    internal float Fov { get; init; } = 45f;
    internal Vector2I Output { get; init; } = new(1920, 1080);

    internal static bool IsDocumentSource(string source)
    {
        return source.StartsWith("content://", StringComparison.Ordinal);
    }
}
