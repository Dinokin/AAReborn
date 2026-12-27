using System.Collections.Frozen;
using AAReborn.Rendering.Characters.HighDetail;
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

    internal static PoserPose Blend(PoserPose start, PoserPose end, float weight)
    {
        if (weight <= 0)
            return start;

        if (weight >= 1 || start.Joints == end.Joints)
            return end;

        var joints = new Dictionary<string, Transform3D>(Math.Max(start.Joints.Count, end.Joints.Count), StringComparer.Ordinal);

        foreach ((string id, Transform3D from) in start.Joints)
        {
            Transform3D to = end.Joints.GetValueOrDefault(id, Transform3D.Identity);
            joints.Add(id, from == to ? from : from.InterpolateWith(to, weight));
        }

        foreach ((string id, Transform3D to) in end.Joints)
        {
            if (!start.Joints.ContainsKey(id))
                joints.Add(id, Transform3D.Identity.InterpolateWith(to, weight));
        }

        return end with
        {
            Joints = joints
        };
    }
}