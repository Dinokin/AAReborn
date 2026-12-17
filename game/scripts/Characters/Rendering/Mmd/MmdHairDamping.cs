using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Characters.Rendering.Mmd;

internal sealed class MmdHairDamping
{
    // DEVIATION: original AA2 uses Bullet contacts; MMD reduces Godot's penetration correction so moving arms push pinned hair chains out more gradually.
    internal const float ContactSolverBias = 0.025f;
    private const float SwingWeight = 0.65f;
    private const float ResponseRate = 35f;
    private Action<float, bool>? _applyTorsoContact;

    private Joint[] _joints = [];
    private bool _snap;
    internal bool Active { get; private set; }

    internal static void Attach(CharacterRig rig, BpsModel physics, List<MmdHairDamping> modifiers, Action<float, bool>? applyTorsoContact)
    {
        CharacterSkeleton skeleton = rig.Skeleton;
        var moves = new Dictionary<int, bool>();

        foreach (BpsBody body in physics.Bodies)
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
        var index = 0;

        foreach ((int bone, bool translates) in moves)
            joints[index++] = new Joint(bone, skeleton.GetBonePoseRotation(bone), skeleton.GetBonePosePosition(bone), translates);

        var modifier = new MmdHairDamping { _joints = joints, _applyTorsoContact = applyTorsoContact };
        skeleton.HairDamping = modifier;
        modifiers.Add(modifier);
    }

    internal void ResetForPose()
    {
        _snap = true;
        Active = true;
    }

    internal void Apply(CharacterSkeleton skeleton, double delta)
    {
        // DEVIATION: original AA2 displays the full BPS pose; MMD damps the visible swing to suppress rapid reversals during dances.
        // The rig restores the simulated pose after skinning, so this never feeds back into the joints or their collisions.
        float response = _snap ? 1f : 1f - Mathf.Exp(-ResponseRate * (float)delta);

        foreach (ref Joint joint in _joints.AsSpan())
        {
            Quaternion target = joint.RestRotation.Slerp(skeleton.GetBonePoseRotation(joint.Bone), SwingWeight);
            joint.Rotation = _snap ? target : joint.Rotation.Slerp(target, response);
            skeleton.SetBonePoseRotation(joint.Bone, joint.Rotation);

            if (joint.Moves)
            {
                Vector3 position = joint.RestPosition.Lerp(skeleton.GetBonePosePosition(joint.Bone), SwingWeight);
                joint.Position = _snap ? position : joint.Position.Lerp(position, response);
                skeleton.SetBonePosePosition(joint.Bone, joint.Position);
            }
        }

        _applyTorsoContact?.Invoke((float)delta, _snap);
        _snap = false;
    }

    private struct Joint(int bone, Quaternion rotation, Vector3 position, bool moves)
    {
        internal readonly int Bone = bone;
        internal readonly bool Moves = moves;
        internal readonly Quaternion RestRotation = rotation;
        internal readonly Vector3 RestPosition = position;
        internal Quaternion Rotation = rotation;
        internal Vector3 Position = position;
    }
}