using Godot;

internal static class WardrobePose
{
    internal static Action<bool> Create(Node3D model, Skeleton3D rig, CharacterPhysics physics, Node3D[] headAttachments,
        Transform3D openingNeck, Func<int, Dictionary<string, Transform3D>> readRig, bool male, int openingClip, int editingClip)
    {
        var poses = new Dictionary<int, Dictionary<string, Transform3D>>();
        var openingNeckInverse = openingNeck.AffineInverse();
        int activeClip = openingClip;
        return underwear =>
        {
            if (male && activeClip == 1 || !male && (underwear ? activeClip == 1 : activeClip is >= 4 and <= 8))
                return;

            int nextClip = underwear && !male ? 1 : editingClip;
            if (nextClip == activeClip)
                return;
            if (!poses.TryGetValue(nextClip, out var frames))
                poses.Add(nextClip, frames = readRig(nextClip));
            physics.MoveWithPose(() => Apply(rig, frames, headAttachments, openingNeckInverse));
            activeClip = nextClip;
            model.SetMeta("preview_clip", nextClip);
        };
    }

    private static void Apply(Skeleton3D rig, Dictionary<string, Transform3D> frames, Node3D[] attachments,
        Transform3D openingNeckInverse)
    {
        int boneCount = rig.GetBoneCount();
        for (int bone = 0; bone < boneCount; bone++)
        {
            if (!frames.TryGetValue(rig.GetBoneName(bone), out var target))
                continue;
            int parent = rig.GetBoneParent(bone);
            if (parent >= 0)
            {
                if (!frames.TryGetValue(rig.GetBoneName(parent), out var parentPose))
                    parentPose = rig.GetBoneGlobalPose(parent);
                target = parentPose.AffineInverse() * target;
            }
            rig.SetBonePose(bone, target);
        }

        var headDelta = frames["a01_J_Neck_03"] * openingNeckInverse;
        foreach (var attachment in attachments)
        {
            if (attachment is Skeleton3D hair)
            {
                for (int bone = 0; bone < hair.GetBoneCount(); bone++)
                    if (hair.GetBoneParent(bone) < 0)
                        hair.SetBonePose(bone, headDelta * hair.GetBoneRest(bone));
            }
            else if (attachment is MeshInstance3D { Skin: null })
            {
                attachment.Transform = headDelta;
            }
        }
    }
}
