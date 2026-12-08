using AAReborn.Characters.Rendering.HighDetail;
using System.Collections.Frozen;
using Godot;

namespace AAReborn.Poser;

internal sealed record PoserPose
{
    internal int Clip { get; init; }
    internal float Frame { get; init; }
    internal PhotoFaceSettings Face { get; init; } = PhotoFaceSettings.Neutral;
    internal bool PhysicsPaused { get; init; } = true;
    internal IReadOnlyDictionary<string, Transform3D> Joints { get; init; } = FrozenDictionary<string, Transform3D>.Empty;
}
