using System.Collections.Frozen;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;
using Godot;

namespace AAReborn.Poser;

internal sealed record PoserPose
{
    internal int Clip { get; init; }
    internal float Frame { get; init; }
    internal bool PhysicsPaused { get; init; } = true;
    internal IReadOnlyDictionary<string, Transform3D> Joints { get; init; } = FrozenDictionary<string, Transform3D>.Empty;

    internal IReadOnlySet<string> LockedBones { get; init; } = FrozenSet<string>.Empty;
    internal PoserFaceSample? FaceSample { get; init; }
    internal PoserFaceAdjustments Adjustments { get; init; }

    internal PhotoFaceSettings Face
    {
        get;
        init => field = value with
        {
            LeftEye = Math.Min(value.LeftEye, CharacterFaceAnimation.MaximumOpenness),
            RightEye = Math.Min(value.RightEye, CharacterFaceAnimation.MaximumOpenness)
        };
    } = PhotoFaceSettings.Neutral;
}