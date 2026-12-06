using System.Collections.Frozen;
using Godot;

namespace AAReborn.Poser;

internal sealed record PoserPose
{
    internal int Clip { get; init; }
    internal float Frame { get; init; }
    internal int Eyes { get; init; }
    internal int Brow { get; init; }
    internal int Mouth { get; init; }
    internal Vector2 GazeDegrees { get; init; }
    internal IReadOnlyDictionary<string, Vector3> JointDegrees { get; init; } = FrozenDictionary<string, Vector3>.Empty;
}
