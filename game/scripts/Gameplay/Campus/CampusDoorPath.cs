using Godot;

namespace AAReborn.Gameplay.Campus;

internal readonly record struct CampusDoorPath(IReadOnlyList<Vector3> Points, string? ExitFrame);
