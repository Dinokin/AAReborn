using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Characters.Rendering.Mmd;

internal sealed partial class MmdHairDamping : SkeletonModifier3D
{
    // DEVIATION: original AA2 uses Bullet contacts; MMD reduces Godot's penetration correction so moving arms push pinned hair chains out more gradually.
    internal const float ContactSolverBias = 0.025f;
    private const float SwingWeight = 0.65f;
    private const float ResponseRate = 35f;

    private struct Joint(int bone, Quaternion rotation, Vector3 position, bool moves)
    {
        internal readonly int Bone = bone;
        internal readonly bool Moves = moves;
        internal readonly Quaternion RestRotation = rotation;
        internal readonly Vector3 RestPosition = position;
        internal Quaternion Rotation = rotation;
        internal Vector3 Position = position;
    }

    private Joint[] _joints = [];
    private bool _snap;
    private Action<float, bool>? _applyTorsoContact;

    internal static void Attach(CharacterRig rig, BpsModel physics, List<MmdHairDamping> modifiers, Action<float, bool>? applyTorsoContact)
    {
        var skeleton = rig.Skeleton;
        var moves = new Dictionary<int, bool>();
        foreach (var body in physics.Bodies)
        {
            if (!body.Writeback || body.Mass <= 0 || body.MotionState == BpsMotionState.Kinematic)
                continue;

            int bone = rig.Find(body.Name);
            if (bone < 0 || skeleton.GetBoneParent(bone) < 0)
                continue;

            if (body.CopyTranslation)
                moves[bone] = true;
            else
                moves.TryAdd(bone, false);
        }
        if (moves.Count == 0 && applyTorsoContact is null)
            return;

        var joints = new Joint[moves.Count];
        int index = 0;
        foreach (var (bone, translates) in moves)
            joints[index++] = new(bone, skeleton.GetBonePoseRotation(bone), skeleton.GetBonePosePosition(bone), translates);

        var modifier = new MmdHairDamping
        {
            Active = false,
            _joints = joints,
            _applyTorsoContact = applyTorsoContact
        };
        skeleton.ModifierCallbackModeProcess = Skeleton3D.ModifierCallbackModeProcessEnum.Physics;
        skeleton.AddChild(modifier);
        modifiers.Add(modifier);
    }

    internal void ResetForPose()
    {
        _snap = true;
        Active = true;
    }

    public override void _ProcessModificationWithDelta(double delta)
    {
        // DEVIATION: original AA2 displays the full BPS pose; MMD damps the visible swing to suppress rapid reversals during dances.
        // Godot restores the simulated pose after skinning, so this never feeds back into the joints or their collisions.
        var skeleton = GetSkeleton();
        float response = _snap ? 1f : 1f - Mathf.Exp(-ResponseRate * (float)delta);
        foreach (ref var joint in _joints.AsSpan())
        {
            var target = joint.RestRotation.Slerp(skeleton.GetBonePoseRotation(joint.Bone), SwingWeight);
            joint.Rotation = _snap ? target : joint.Rotation.Slerp(target, response);
            skeleton.SetBonePoseRotation(joint.Bone, joint.Rotation);
            if (joint.Moves)
            {
                var position = joint.RestPosition.Lerp(skeleton.GetBonePosePosition(joint.Bone), SwingWeight);
                joint.Position = _snap ? position : joint.Position.Lerp(position, response);
                skeleton.SetBonePosePosition(joint.Bone, joint.Position);
            }
        }
        _applyTorsoContact?.Invoke((float)delta, _snap);
        _snap = false;
    }
}
